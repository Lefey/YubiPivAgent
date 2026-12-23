using System;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

internal static class Wire {
    internal static byte[] Number(int n){return new[]{(byte)(n>>24),(byte)(n>>16),(byte)(n>>8),(byte)n};}
    internal static int ReadNumber(byte[] b,int p){
        if(p<0||p>b.Length-4)throw new InvalidDataException();
        return (b[p]<<24)|(b[p+1]<<16)|(b[p+2]<<8)|b[p+3];
    }
    internal static byte[] Join(params byte[][] parts){return parts.SelectMany(x=>x).ToArray();}
    internal static byte[] Field(string s){return Field(Encoding.UTF8.GetBytes(s));}
    internal static byte[] Field(byte[] b){return Join(Number(b.Length),b);}
    internal static byte[] Take(byte[] b,ref int pos){
        int n=ReadNumber(b,pos);pos+=4;
        if(n<0||n>b.Length-pos)throw new InvalidDataException();
        var value=new byte[n];Buffer.BlockCopy(b,pos,value,0,n);pos+=n;return value;
    }
}

// Classic PuTTY Pageant discovery and same-user shared-memory transport.
internal sealed class Pageant : IDisposable {
    delegate IntPtr WindowProc(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Class { public uint style;public WindowProc proc;public int classExtra,winExtra;
        public IntPtr instance,icon,cursor,background;public string menu,name; }
    [StructLayout(LayoutKind.Sequential)]
    struct CopyData {public IntPtr Tag;public int Size;public IntPtr Data;}
    [DllImport("kernel32",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern ushort RegisterClass(ref Class wc);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern IntPtr CreateWindowEx(uint ex,string cls,string title,uint style,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern IntPtr DefWindowProc(IntPtr h,uint msg,IntPtr w,IntPtr l);
    [DllImport("user32")]static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32",CharSet=CharSet.Unicode)]static extern bool UnregisterClass(string name,IntPtr instance);
    [DllImport("wtsapi32")]static extern bool WTSRegisterSessionNotification(IntPtr h,int flags);
    [DllImport("wtsapi32")]static extern bool WTSUnRegisterSessionNotification(IntPtr h);
    readonly WindowProc callback;
    readonly Func<byte[],byte[]> process;
    readonly Action invalidate;
    readonly SecurityIdentifier owner=WindowsIdentity.GetCurrent().User;
    IntPtr window;
    bool busy;
    internal Pageant(Func<byte[],byte[]> process,Action invalidate) {
        this.process=process;this.invalidate=invalidate;
        if(FindWindow("Pageant","Pageant")!=IntPtr.Zero)throw new InvalidOperationException("Другой Pageant уже запущен. Завершите его перед запуском этого агента.");
        callback=Dispatch;
        var wc=new Class{name="Pageant",proc=callback,instance=GetModuleHandle(null)};
        if(RegisterClass(ref wc)==0)throw new InvalidOperationException("Cannot register Pageant class");
        window=CreateWindowEx(0,"Pageant","Pageant",0,0,0,0,0,IntPtr.Zero,IntPtr.Zero,wc.instance,IntPtr.Zero);
        if(window==IntPtr.Zero||!WTSRegisterSessionNotification(window,0)){Dispose();throw new InvalidOperationException("Cannot register Pageant session window");}
    }
    IntPtr Dispatch(IntPtr h,uint msg,IntPtr w,IntPtr l){
        if(msg==0x4a && l!=IntPtr.Zero){
            if(busy)return IntPtr.Zero;
            busy=true;
            try{return Handle((CopyData)Marshal.PtrToStructure(l,typeof(CopyData))) ? new IntPtr(1):IntPtr.Zero;}
            catch{return IntPtr.Zero;}
            finally{busy=false;}
        }
        if((msg==0x2b1 && (w.ToInt32()==7||w.ToInt32()==2||w.ToInt32()==4||w.ToInt32()==6)) ||
           (msg==0x218 && w.ToInt32()==4) || msg==0x16)invalidate();
        return DefWindowProc(h,msg,w,l);
    }
    bool Handle(CopyData cd){
        if(cd.Tag.ToInt64()!=0x804e50baL || cd.Size<2||cd.Size>260||cd.Data==IntPtr.Zero)return false;
        byte[] raw=new byte[cd.Size];Marshal.Copy(cd.Data,raw,0,raw.Length);
        if(raw[raw.Length-1]!=0||Array.IndexOf(raw,(byte)0)!=raw.Length-1)return false;
        string name=Encoding.ASCII.GetString(raw,0,raw.Length-1);
        if(name.IndexOf('\\')>=0)return false;
        using(var map=MemoryMappedFile.OpenExisting(name,MemoryMappedFileRights.ReadWrite|MemoryMappedFileRights.ReadPermissions)){
            if(!owner.Equals(map.GetAccessControl().GetOwner(typeof(SecurityIdentifier))))return false;
            using(var view=map.CreateViewAccessor(0,0,MemoryMappedFileAccess.ReadWrite)){
                byte[] header=new byte[4];if(view.ReadArray(0,header,0,4)!=4)return false;
                int n=Wire.ReadNumber(header,0);
                if(n<1||n>262144||(long)n+4>view.Capacity)return false;
                var request=new byte[n];if(view.ReadArray(4,request,0,n)!=n)return false;
                byte[] reply=process(request);
                if(reply.Length+4>view.Capacity)reply=new byte[]{5};
                var packet=Wire.Field(reply);view.WriteArray(0,packet,0,packet.Length);return true;
            }
        }
    }
    public void Dispose(){if(window!=IntPtr.Zero){WTSUnRegisterSessionNotification(window);DestroyWindow(window);window=IntPtr.Zero;} UnregisterClass("Pageant",GetModuleHandle(null));}
}
