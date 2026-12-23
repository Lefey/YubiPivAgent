using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;
internal static partial class Publisher {
    const string Library="wintrust.dll";
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct CatalogInfo {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Path;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Catalog {
        public int Size,Version;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path,Tag,Member;
        public IntPtr Handle,Hash;
        public int Length;
        public IntPtr Context,Admin;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Signer {public uint Size,Low,High,Count;public IntPtr Certificates;}
    [StructLayout(LayoutKind.Sequential)]
    struct ProviderCert {public uint Size;public IntPtr Cert;}
    [DllImport(Library,ExactSpelling=true,CharSet=CharSet.Unicode)] static extern bool CryptCATAdminAcquireContext2(out IntPtr admin,IntPtr subsystem,string algorithm,IntPtr policy,int flags);
    [DllImport(Library)] static extern bool CryptCATAdminCalcHashFromFileHandle2(IntPtr admin,SafeFileHandle file,ref int length,[Out] byte[] hash,int flags);
    [DllImport(Library)] static extern IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr admin,byte[] hash,int length,int flags,IntPtr previous);
    [DllImport(Library)] static extern bool CryptCATCatalogInfoFromContext(IntPtr context,ref CatalogInfo info,int flags);
    [DllImport(Library)] static extern bool CryptCATAdminReleaseCatalogContext(IntPtr admin,IntPtr context,int flags);
    [DllImport(Library)] static extern bool CryptCATAdminReleaseContext(IntPtr admin,int flags);
    [DllImport(Library)] static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport(Library)] static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data,int index,bool counter,int counterIndex);
    static string CatalogPublisher(string path,FileStream stream){
        if(!CryptCATAdminAcquireContext2(out var admin,IntPtr.Zero,"SHA256",IntPtr.Zero,0))return null;
        IntPtr context=IntPtr.Zero;
        try{
            int length=32;var hash=new byte[length];
            if(!CryptCATAdminCalcHashFromFileHandle2(admin,stream.SafeFileHandle,ref length,hash,0)||length!=hash.Length)return null;
            context=CryptCATAdminEnumCatalogFromHash(admin,hash,length,0,IntPtr.Zero);
            if(context==IntPtr.Zero)return "";
            var info=new CatalogInfo{Size=Marshal.SizeOf<CatalogInfo>()};
            if(!CryptCATCatalogInfoFromContext(context,ref info,0))return null;
            var catalog=new Catalog{Size=Marshal.SizeOf<Catalog>(),Path=info.Path,Member=path,Admin=admin,
                Tag=BitConverter.ToString(hash).Replace("-",""),Handle=stream.SafeFileHandle.DangerousGetHandle()};
            return Trust(catalog,2,out string company)==0?company:null;
        }finally{
            if(context!=IntPtr.Zero)CryptCATAdminReleaseCatalogContext(admin,context,0);
            CryptCATAdminReleaseContext(admin,0);
        }
    }
    static int Trust<T>(T subject,int choice,out string company) where T:struct {
        company=null;
        var ptr=Marshal.AllocHGlobal(Marshal.SizeOf<T>());
        Marshal.StructureToPtr(subject,ptr,false);
        var data=new Data{Size=Marshal.SizeOf<Data>(),UI=2,Choice=choice,File=ptr,Flags=0x1000,Action=1};
        var action=new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        try{
            int status=WinVerifyTrust(new IntPtr(-1),ref action,ref data);
            if(status!=0||data.State==IntPtr.Zero)return status;
            var provider=WTHelperProvDataFromStateData(data.State);
            if(provider==IntPtr.Zero)return status;
            var entry=WTHelperGetProvSignerFromChain(provider,0,false,0);
            if(entry==IntPtr.Zero)return status;
            var signer=Marshal.PtrToStructure<Signer>(entry);
            if(signer.Count==0||signer.Certificates==IntPtr.Zero)return status;
            var cert=Marshal.PtrToStructure<ProviderCert>(signer.Certificates);
            using(var certificate=new X509Certificate2(cert.Cert))
                company=certificate.GetNameInfo(X509NameType.SimpleName,false);
            return status;
        }finally{
            if(data.State!=IntPtr.Zero){data.Action=2;WinVerifyTrust(new IntPtr(-1),ref action,ref data);}
            Marshal.DestroyStructure<T>(ptr);Marshal.FreeHGlobal(ptr);
        }
    }
}
