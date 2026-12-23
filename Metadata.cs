using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// Read only before opening a PKCS#11 login session. Never verify a PIN to count retries.
internal static class Metadata {
    const string Lib="libykpiv.dll";
    [DllImport(Lib)] static extern int ykpiv_init(out IntPtr state,int verbose);
    [DllImport(Lib)] static extern int ykpiv_done(IntPtr state);
    [DllImport(Lib)] static extern int ykpiv_list_readers(IntPtr state,[Out]byte[] readers,ref UIntPtr len);
    [DllImport(Lib)] static extern int ykpiv_connect(IntPtr state,string reader);
    [DllImport(Lib)] static extern int ykpiv_get_serial(IntPtr state,out uint serial);
    [DllImport(Lib)] static extern int ykpiv_get_version(IntPtr state,StringBuilder text,UIntPtr length);
    [DllImport(Lib)] static extern int ykpiv_get_metadata(IntPtr state,byte slot,[Out]byte[] data,ref UIntPtr len);
    static byte[] Field(IntPtr state,byte slot,byte tag){
        var b=new byte[4096];var size=(UIntPtr)b.Length;
        if(ykpiv_get_metadata(state,slot,b,ref size)!=0||size.ToUInt64()>(ulong)b.Length)return null;
        int n=(int)size.ToUInt64();
        for(int p=0;p+2<=n;){
            byte t=b[p++];int len=b[p++];
            if(len>=128||p+len>n)return null;
            if(t==tag&&len==2)return new[]{b[p],b[p+1]};
            p+=len;
        }
        return null;
    }
    internal static void Read(List<Identity> keys,List<string> devices){
        try{
            IntPtr context;if(ykpiv_init(out context,0)!=0)return;
            var readers=new byte[8192];var len=(UIntPtr)readers.Length;
            try{if(ykpiv_list_readers(context,readers,ref len)!=0)return;}finally{ykpiv_done(context);}
            foreach(var reader in Encoding.UTF8.GetString(readers).Split('\0').Where(r=>r.IndexOf("Yubico",StringComparison.OrdinalIgnoreCase)>=0)){
                if(ykpiv_init(out context,0)!=0)return;
                try{
                    uint serial;
                    if(ykpiv_connect(context,reader)!=0||ykpiv_get_serial(context,out serial)!=0)continue;
                    var version=new StringBuilder(64);
                    int idx=devices.FindIndex(x=>x.Contains("·   "+serial+"   ·"));
                    if(idx>=0&&ykpiv_get_version(context,version,(UIntPtr)64)==0)
                        devices[idx]=reader+"   ·   "+serial+"   ·   FW "+version.ToString();
                    var tries=Field(context,0x80,6);
                    foreach(var k in keys.Where(x=>x.Source.StartsWith("YubiKey "+serial+" ",StringComparison.Ordinal))){
                        k.Tries=tries==null?-1:tries[1];k.Maximum=tries==null?-1:tries[0];
                        byte id=k.Id[0];byte slot=id<=4?new byte[]{0x9a,0x9c,0x9d,0x9e}[id-1]:(byte)(0x82+id-5);
                        var policies=Field(context,slot,2);
                        if(policies==null)continue;
                        k.Touch=policies[1];
                        k.Meta="PIN "+new[]{"Default","Never","Once","Always","Match once","Match always"}.ElementAtOrDefault(policies[0])+
                            "   ·   Touch "+new[]{"Default","Never","Always","Cached"}.ElementAtOrDefault(policies[1]);
                    }
                }finally{ykpiv_done(context);}
            }
        }catch(DllNotFoundException){}catch(EntryPointNotFoundException){}
    }
}
