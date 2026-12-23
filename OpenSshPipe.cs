using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

internal sealed class OpenSshPipe : IDisposable {
    internal const string Path = @"\\.\pipe\openssh-ssh-agent";
    [StructLayout(LayoutKind.Sequential)]
    struct Attributes { public int Size; public IntPtr Descriptor; public int Inherit; }
    [DllImport("advapi32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl,uint revision,out IntPtr descriptor,IntPtr size);
    [DllImport("kernel32")] static extern IntPtr LocalFree(IntPtr memory);
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafePipeHandle CreateNamedPipe(string name,uint access,uint mode,uint max,uint output,uint input,uint timeout,ref Attributes attributes);
    [DllImport("kernel32",SetLastError=true)]
    static extern bool GetNamedPipeClientSessionId(SafePipeHandle handle,out uint session);

    [DllImport("kernel32")] static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle,out int pid);
    internal readonly string Address;
    static PipeClient Client(NamedPipeServerStream stream){
        try{
            int pid;
            if(GetNamedPipeClientProcessId(stream.SafePipeHandle,out pid))
                if(UiV21.ClientDetails)return PipeClient.Read(pid);
                else using(var p=Process.GetProcessById(pid))return new PipeClient(0,p.MainModule.FileName);
        }catch(Exception){}
        return new PipeClient(0,"");
    }
    readonly object gate=new object();
    readonly HashSet<NamedPipeServerStream> streams=new HashSet<NamedPipeServerStream>();
    readonly Func<OpenSshPipe,byte[],PipeClient,Task<byte[]>> respond;
    readonly Action<OpenSshPipe,string> failure;
    readonly uint session=(uint)Process.GetCurrentProcess().SessionId;
    bool stopped;

    internal OpenSshPipe(Func<OpenSshPipe,byte[],PipeClient,Task<byte[]>> respond,Action<OpenSshPipe,string> failure,string name){
        Address=String.IsNullOrEmpty(name)?Path:@"\\.\pipe\"+name;
        this.respond=respond;this.failure=failure;
        var first=Create(true); // Claim the name exclusively before reporting success to the UI.
        streams.Add(first);
        Task.Run(()=>Accept(first));
    }
    NamedPipeServerStream Create(bool first){
        string sid=WindowsIdentity.GetCurrent().User.Value;
        IntPtr sd;
        if(!ConvertStringSecurityDescriptorToSecurityDescriptor("D:P(A;;GA;;;"+sid+")",1,out sd,IntPtr.Zero))
            throw new Win32Exception();
        try{
            var attr=new Attributes{Size=Marshal.SizeOf(typeof(Attributes)),Descriptor=sd};
            // DUPLEX, OVERLAPPED, FIRST_PIPE_INSTANCE; reject remote SMB connections.
            var h=CreateNamedPipe(Address,3u|0x40000000u|(first?0x80000u:0u),8,255,8192,8192,0,ref attr);
            if(h.IsInvalid){int err=Marshal.GetLastWin32Error();h.Dispose();throw new Win32Exception(err);}
            return new NamedPipeServerStream(PipeDirection.InOut,true,false,h);
        }finally{LocalFree(sd);}
    }
    async Task Accept(NamedPipeServerStream listener){
        try{
            while(true){
                await listener.WaitForConnectionAsync().ConfigureAwait(false);
                NamedPipeServerStream next;
                lock(gate){
                    if(stopped)return;
                    next=Create(false);streams.Add(next);
                }
                _=Serve(listener); listener=next;
            }
        }catch(Exception ex){
            lock(gate){if(stopped)return;}
            failure(this,ex.Message);
        }
    }
    static async Task<bool> Read(Stream stream,byte[] buf){
        int position=0;
        while(position<buf.Length){
            int read=await stream.ReadAsync(buf,position,buf.Length-position).ConfigureAwait(false);
            if(read==0)return false;
            position+=read;
        }
        return true;
    }
    async Task Serve(NamedPipeServerStream stream){
        try{
            uint clientSession;
            if(!GetNamedPipeClientSessionId(stream.SafePipeHandle,out clientSession)||clientSession!=session)return;
            var client=Client(stream);
            var header=new byte[4];
            while(await Read(stream,header).ConfigureAwait(false)){
                int n=Wire.ReadNumber(header,0);
                if(n<1||n>262144)break;
                var request=new byte[n];
                if(!await Read(stream,request).ConfigureAwait(false))break;
                byte[] reply=null,response=null;
                try{
                    var details=request[0]==13&&UiV21.ClientDetails?client.Inspect():client;
                    reply=await respond(this,request,details).ConfigureAwait(false);
                    response=Wire.Field(reply);
                    await stream.WriteAsync(response,0,response.Length).ConfigureAwait(false);
                }finally{Array.Clear(request,0,request.Length);Vault.Clear(reply);Vault.Clear(response);}
            }
        }catch(IOException){}catch(ObjectDisposedException){}catch(OperationCanceledException){}
        finally{lock(gate){streams.Remove(stream);}stream.Dispose();}
    }
    public void Dispose(){
        lock(gate){if(stopped)return;stopped=true;foreach(var stream in streams)stream.Dispose();streams.Clear();}
    }
}
