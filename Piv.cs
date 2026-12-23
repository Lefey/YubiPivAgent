using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

internal sealed class PinFailure : InvalidOperationException {
    internal readonly bool Blocked;
    internal PinFailure(bool blocked):base(blocked?
        Dashboard.T("PIN-код PIV заблокирован. Для разблокировки потребуется PUK.","PIV PIN is locked. Use the PUK to unblock it."):
        Dashboard.T("Агент не будет повторять попытку автоматически. Проверьте PIN-код перед следующим вводом.","The agent will not retry automatically. Check the PIN before trying again.")){Blocked=blocked;}
}
internal sealed class Identity {
    internal string Meta;
    internal int Tries=-1,Maximum=-1,Touch;
    internal uint Slot;
    internal byte[] Id, Blob;
    internal string Name, Source, Algorithm="ssh-ed25519";
    internal FileEntry File;
    internal string SelectionId { get { return (File==null?Source:"file")+"|"+Settings.Fingerprint(Blob); } }
}
internal sealed class Piv : IDisposable {
    const string Dll = "libykcs11.dll";
    [StructLayout(LayoutKind.Sequential, Pack=1)]
    struct Attr { public uint Type; public IntPtr Data; public uint Length; }
    [StructLayout(LayoutKind.Sequential, Pack=1)]
    struct Mechanism { public uint Type; public IntPtr Parameter; public uint Length; }
    [DllImport("kernel32", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);
    [DllImport("kernel32")] static extern bool SetDefaultDllDirectories(uint flags);
    [DllImport(Dll)] static extern uint C_Initialize(IntPtr args);
    [DllImport(Dll)] static extern uint C_Finalize(IntPtr args);
    [DllImport(Dll)] static extern uint C_GetSlotList(byte present, [Out] uint[] slots, ref uint count);
    [DllImport(Dll)] static extern uint C_GetTokenInfo(uint slot,[Out] byte[] info);
    [DllImport(Dll)] static extern uint C_OpenSession(uint slot,uint flags,IntPtr app,IntPtr notify,out uint session);
    [DllImport(Dll)] static extern uint C_CloseSession(uint session);
    [DllImport(Dll)] static extern uint C_Login(uint session,uint user,IntPtr pin,uint size);
    [DllImport(Dll)] static extern uint C_Logout(uint session);
    [DllImport(Dll)] static extern uint C_FindObjectsInit(uint session,ref Attr attr,uint count);
    [DllImport(Dll)] static extern uint C_FindObjects(uint session,[Out] uint[] objects,uint max,out uint count);
    [DllImport(Dll)] static extern uint C_FindObjectsFinal(uint session);
    [DllImport(Dll)] static extern uint C_GetAttributeValue(uint session,uint obj,ref Attr attr,uint count);
    [DllImport(Dll)] static extern uint C_SignInit(uint session,ref Mechanism mechanism,uint key);
    [DllImport(Dll)] static extern uint C_Sign(uint session,byte[] data,uint size,[Out] byte[] signature,ref uint length);
    readonly Dictionary<uint,uint> sessions = new Dictionary<uint,uint>();
    readonly HashSet<uint> authenticated = new HashSet<uint>();
    bool initialized;
    internal bool Unlocked(Identity k){uint s;return sessions.TryGetValue(k.Slot,out s)&&authenticated.Contains(s);}
    internal static readonly string DefaultDll=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"Yubico","Yubico PIV Tool","bin",Dll);
    internal Piv(string path=null) {
        if(string.IsNullOrEmpty(path))path=DefaultDll;
        if(!Path.IsPathRooted(path)||!String.Equals(Path.GetFileName(path),Dll,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("libykcs11.dll");
        if (!SetDefaultDllDirectories(0x800) || LoadLibraryEx(path,IntPtr.Zero,0x100 | 0x800)==IntPtr.Zero)
            throw new InvalidOperationException("Cannot load x64 Yubico PIV Tool: " + Marshal.GetLastWin32Error());
    }
    static void Check(uint rv, [System.Runtime.CompilerServices.CallerMemberName] string operation = "") {
        if(rv==0xa0||rv==0xa4)throw new PinFailure(rv==0xa4);
        if(rv!=0) throw new InvalidOperationException("YKCS11 ("+operation+"): 0x"+rv.ToString("X"));
    }
    uint Session(uint slot) {
        uint s;
        if(!sessions.TryGetValue(slot,out s)) {
            Check(C_OpenSession(slot,4,IntPtr.Zero,IntPtr.Zero,out s)); sessions.Add(slot,s);
        }
        return s;
    }
    static List<uint> Objects(uint s,uint kind) {
        var data=Marshal.AllocHGlobal(4);
        try {
            Marshal.WriteInt32(data,(int)kind);
            var a=new Attr{Type=0,Data=data,Length=4};
            Check(C_FindObjectsInit(s,ref a,1));
            try {
                var result=new List<uint>(); var page=new uint[32]; uint count;
                do { Check(C_FindObjects(s,page,32,out count)); result.AddRange(page.Take((int)count)); } while(count==32);
                return result;
            } finally { C_FindObjectsFinal(s); }
        } finally { Marshal.FreeHGlobal(data); }
    }
    static byte[] Attribute(uint s,uint obj,uint type) {
        var a=new Attr{Type=type};
        Check(C_GetAttributeValue(s,obj,ref a,1));
        if(a.Length>65536) throw new InvalidDataException("Invalid attribute size");
        var bytes=new byte[a.Length]; a.Data=Marshal.AllocHGlobal(bytes.Length);
        try {Check(C_GetAttributeValue(s,obj,ref a,1)); Marshal.Copy(a.Data,bytes,0,bytes.Length); return bytes;}
        finally {Marshal.FreeHGlobal(a.Data);}
    }
    static byte[] MpInt(byte[] magnitude) {
        byte[] bytes=magnitude.SkipWhile(b=>b==0).ToArray();
        if(bytes.Length>0&&(bytes[0]&128)!=0)bytes=Wire.Join(new byte[]{0},bytes);
        return Wire.Field(bytes);
    }
    static byte[] PublicBlob(X509Certificate2 cert,out string algorithm) {
        switch(cert.PublicKey.Oid.Value){
            case "1.3.101.112":
                algorithm="ssh-ed25519";
                var ed=cert.GetPublicKey();
                return ed.Length==32?Wire.Join(Wire.Field(algorithm),Wire.Field(ed)):null;
            case "1.2.840.113549.1.1.1":
                algorithm="ssh-rsa";
                using(var rsa=cert.GetRSAPublicKey()){
                    var p=rsa.ExportParameters(false);
                    return Wire.Join(Wire.Field(algorithm),MpInt(p.Exponent),MpInt(p.Modulus));
                }
            case "1.2.840.10045.2.1":
                var oid=BitConverter.ToString(cert.PublicKey.EncodedParameters.RawData);
                var curve=oid=="06-08-2A-86-48-CE-3D-03-01-07"?"nistp256":oid=="06-05-2B-81-04-00-22"?"nistp384":null;
                algorithm="ecdsa-sha2-"+curve;
                return curve==null?null:Wire.Join(Wire.Field(algorithm),Wire.Field(curve),Wire.Field(cert.GetPublicKey()));
            default: algorithm=null;return null;
        }
    }
    internal readonly List<string> Devices=new List<string>();
    internal void Login(Identity key,Func<Action<IntPtr,uint>,bool> prompt,Action verify){
        if(!initialized){string wanted=key.SelectionId;key=List().FirstOrDefault(k=>k.SelectionId==wanted);if(key==null)throw new OperationCanceledException();}
        var session=Session(key.Slot);
        if(!authenticated.Contains(session)&&!prompt((pin,n)=>{verify();Check(C_Login(session,1,pin,n));authenticated.Add(session);}))
            throw new OperationCanceledException();
    }
    internal List<Identity> List() {
        if(!initialized){Check(C_Initialize(IntPtr.Zero)); initialized=true;}
        Devices.Clear();uint n=0; Check(C_GetSlotList(1,null,ref n));
        var result=new List<Identity>(); if(n==0)return result;
        var slots=new uint[n]; Check(C_GetSlotList(1,slots,ref n));
        foreach(var slot in slots.Take((int)n)) {
            // CK_TOKEN_INFO starts with fixed-width label, manufacturer, model and serial fields.
            var token=new byte[256];Check(C_GetTokenInfo(slot,token));
            string serial=System.Text.Encoding.ASCII.GetString(token,80,16).Trim(' ','\0');
            var model=System.Text.Encoding.ASCII.GetString(token,64,16).Trim(' ','\0');
            Devices.Add(model+"   ·   "+serial+"   ·   FW "+token[142]+"."+token[143]);
            uint s=Session(slot);
            foreach(uint obj in Objects(s,1)) {
                string objectLabel=System.Text.Encoding.UTF8.GetString(Attribute(s,obj,3));
                if(objectLabel.IndexOf("Attestation",StringComparison.OrdinalIgnoreCase)>=0)continue;
                byte[] id=Attribute(s,obj,0x102);
                if(id.Length!=1 || id[0]<1 || id[0]>24) continue;
                using(var cert=new X509Certificate2(Attribute(s,obj,0x11))) {
                    string algorithm;
                    var blob=PublicBlob(cert,out algorithm);if(blob==null)continue;
                    string label=cert.GetNameInfo(X509NameType.SimpleName,false);
                    string slotName=id[0]<=4 ? new[]{"9A","9C","9D","9E"}[id[0]-1] : (0x82+id[0]-5).ToString("X2");
                    result.Add(new Identity{Slot=slot,Id=id,Source="YubiKey "+serial+" · "+slotName,Blob=blob,Algorithm=algorithm,
                        Name=String.IsNullOrWhiteSpace(label) ? "YubiKey PIV "+slotName : new string(label.Where(c=>!Char.IsControl(c)).Take(160).ToArray())});
                }
            }
        }
        return result;
    }

    internal byte[] Sign(Identity key,byte[] message,uint flags,Func<Action<IntPtr,uint>,bool> prompt,Action verifySession) {
        // A lock releases the provider. A slot number is only valid for its original initialization.
        if(!initialized || !sessions.ContainsKey(key.Slot)) {
            int touchPolicy=key.Touch;string requested=key.SelectionId;
            key=List().FirstOrDefault(candidate=>candidate.SelectionId==requested);
            if(key!=null)key.Touch=touchPolicy;
            if(key==null)throw new InvalidOperationException("Ключ PIV недоступен. Проверьте подключение YubiKey.");
        }
        uint s=Session(key.Slot);
        if(!authenticated.Contains(s)) {
            if(!prompt(delegate(IntPtr pin,uint length) {
                verifySession(); Check(C_Login(s,1,pin,length)); authenticated.Add(s);
            }))throw new OperationCanceledException();
        }
        verifySession();
        uint handle=Objects(s,3).First(o=>Attribute(s,o,0x102).SequenceEqual(key.Id));
        bool ec=key.Algorithm.StartsWith("ecdsa-",StringComparison.Ordinal);
        var mech=new Mechanism{Type=0x1057}; // CKM_EDDSA: pure Ed25519
        string algorithm=key.Algorithm;
        if(algorithm=="ssh-rsa"){
            if(flags!=2&&flags!=4)throw new InvalidDataException("Для RSA требуется подпись SHA-256 или SHA-512.");
            mech.Type=flags==2?0x40u:0x42u;
            algorithm=flags==2?"rsa-sha2-256":"rsa-sha2-512";
        }else if(ec){
            mech.Type=0x1041; // CKM_ECDSA accepts a digest and returns fixed-width r || s.
            using(HashAlgorithm hash=algorithm.EndsWith("256")?(HashAlgorithm)SHA256.Create():SHA384.Create())message=hash.ComputeHash(message);
        }
        bool alwaysAuthenticate=Attribute(s,handle,0x202).FirstOrDefault()!=0;
        Check(C_SignInit(s,ref mech,handle),"C_SignInit");
        if(alwaysAuthenticate){
            if(!prompt((pin,len)=>{verifySession();Check(C_Login(s,2,pin,len));}))throw new OperationCanceledException();
        }
        var sig=new byte[1024]; uint size=(uint)sig.Length;
        bool touch=key.Touch==2||key.Touch==3;
        uint Perform()=>C_Sign(s,message,(uint)message.Length,sig,ref size);
        try{Check(touch?ProviderWait.Touch(key.Source,Perform):Perform(),"C_Sign");}
        catch{Array.Clear(sig,0,sig.Length);throw;}
        if(size==0||size>sig.Length||(algorithm=="ssh-ed25519"&&size!=64)||(ec&&size!=(algorithm.EndsWith("256")?64:96)))
            throw new InvalidDataException("Некорректная длина подписи токена.");
        Array.Resize(ref sig,(int)size);
        if(ec)sig=Wire.Join(MpInt(sig.Take(sig.Length/2).ToArray()),MpInt(sig.Skip(sig.Length/2).ToArray()));
        verifySession(); return Wire.Join(Wire.Field(algorithm),Wire.Field(sig));
    }
    internal void Reset() {
        foreach(uint s in sessions.Values){if(authenticated.Contains(s))C_Logout(s); C_CloseSession(s);}
        sessions.Clear();authenticated.Clear();
        if(initialized){C_Finalize(IntPtr.Zero);initialized=false;}
    }
    public void Dispose(){Reset();}
}
