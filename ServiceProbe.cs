using System;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32.SafeHandles;
internal static class ServiceProbe {
    [DllImport("advapi32.dll")] static extern bool QueryServiceStatusEx(IntPtr service,int level,[Out,MarshalAs(UnmanagedType.LPArray,SizeConst=9)] int[] data,int size,out int count);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
    [DllImport("kernel32.dll")] static extern bool GetNamedPipeServerProcessId(SafeFileHandle pipe,out int pid);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] static extern IntPtr OpenSCManager(string machine,string database,uint access);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)] static extern IntPtr OpenService(IntPtr manager,string name,uint access);
    [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr handle);
    internal static int ProcessId(ServiceController svc){
        var info=new int[9];
        var manager=OpenSCManager(null,null,1);
        if(manager==IntPtr.Zero)return 0;
        try{
            var service=OpenService(manager,svc.ServiceName,4);
            if(service==IntPtr.Zero)return 0;
            try{if(!QueryServiceStatusEx(service,0,info,36,out _)||info[7]<=0)return 0;}
            finally{CloseServiceHandle(service);}
        }finally{CloseServiceHandle(manager);}
        return info[7];
    }
    internal static int PipeOwner(string address){
        using var pipe=CreateFile(address,0,3,IntPtr.Zero,3,0x100000,IntPtr.Zero);
        return !pipe.IsInvalid&&GetNamedPipeServerProcessId(pipe,out int pid)?pid:0;
    }
}
