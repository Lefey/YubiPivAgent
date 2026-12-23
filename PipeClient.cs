using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
internal sealed class PipeClient {
    internal readonly int Pid;
    internal readonly string Image;
    internal readonly string Company;
    internal bool Outside=>IsOutside(Image);
    internal static bool IsOutside(string image){
        if(string.IsNullOrEmpty(image))return false;
        var windows=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach(var folder in new[]{"System32","SysWOW64","WinSxS"})
            if(image.StartsWith(Path.Combine(windows,folder)+"\\",StringComparison.OrdinalIgnoreCase))return false;
        return true;
    }
    internal PipeClient(int pid,string image,string company=null){Pid=pid;Image=image??"";Company=company;}
    [DllImport("kernel32.dll")] static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int id);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(SafeProcessHandle process,uint flags,StringBuilder name,ref int length);
    internal static PipeClient Read(int pid){
        try{
            using var process=OpenProcess(0x1000,false,pid);
            int length=32768;var text=new StringBuilder(length);
            if(!process.IsInvalid&&QueryFullProcessImageName(process,0,text,ref length))return new PipeClient(pid,text.ToString());
        }catch(Exception){}
        return new PipeClient(pid,"");
    }
    internal PipeClient Inspect()=>string.IsNullOrEmpty(Image)?this:new PipeClient(Pid,Image,Publisher.VerifiedName(Image));
    internal string Description(){
        string pid=Pid>0?"PID "+Pid:"PID ?";
        if(Image.Length==0)return pid+" · "+Dashboard.Local("V21_unavailable_2");
        return pid+" · "+Image+" · "+(Company==null?Dashboard.Local("V21_unverified"):Company.Length==0?Dashboard.Local("V21_no_valid_signature"):Company+Dashboard.Local("V21_signature_verified"))+
            (Outside?Dashboard.Local("V21_outside_system_folders"):"");
    }
}
