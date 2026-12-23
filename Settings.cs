using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;

internal enum Storage { Original, Session, Dpapi, Hello }
internal enum Lifetime { Windows, Exit, Removal, Five, Fifteen, Thirty, Hour, Once }
[DataContract]
internal sealed class FileEntry {
    [DataMember] public string Path;
    [DataMember(EmitDefaultValue=false)] public string BackupPath;
    [DataMember] public string Name;
    [DataMember] public byte[] Blob;
    [DataMember] public Storage Mode;
    [DataMember] public Lifetime Until;
    [DataMember] public byte[] ProtectedSeed, Wrapped, Challenge;
    [DataMember] public string Container;
    internal Identity Identity { get { return new Identity {Name=Name, Blob=Blob, Source=Mode==Storage.Original?Path:KeyOptions.Modes[(int)Mode], File=this}; } }
}
[DataContract]
internal sealed class Policy {
    [DataMember] public bool? WindowsOverride,SleepOverride,RemovalOverride;
    internal Policy Clone()=>(Policy)MemberwiseClone();
    [DataMember] public string Alias,Apps;
    [DataMember] public bool AskOutsideList,NoPageant,NoPipe,Confirm,OnRemoval,OnLock,OnSleep;
}
[DataContract]
internal sealed class Preferences {
    [DataMember] public int Theme,Scale=100,Timeout=30,PinTime=60,Limit=30,Days,Language;
    [DataMember] public bool Notify=true,Shield=true,LockWindows=true,LockRdp=true,LockSleep=true,Removal,ExitOnClose,AutoLogin,Retry=true,Detect=true;
    [DataMember] public string PipeName,Dll;
    [DataMember] public Dictionary<string,Policy> Rules=new Dictionary<string,Policy>();
    internal Policy For(Identity k){
        Policy rule;
        return Rules.TryGetValue(k.SelectionId,out rule)?rule:new Policy();
    }
}
[DataContract]
internal sealed class Settings {
    [DataMember] public Preferences Options=new Preferences();
    [DataMember] public bool Pageant=true;
    [DataMember] public bool Pipe;
    [DataMember] public bool StartHidden;
    [DataMember] public int IdleMinutes;
    [DataMember] public List<string> Disabled=new List<string>();
    [DataMember] public List<FileEntry> Files=new List<FileEntry>();
    static readonly string DirectoryPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"YubiPivAgent");
    static readonly string FilePath=Path.Combine(DirectoryPath,"settings.json");
    static readonly DataContractJsonSerializer Serializer=new DataContractJsonSerializer(typeof(Settings));
    public static Settings Load(){
        if(!File.Exists(FilePath))return new Settings();
        using(var stream=File.OpenRead(FilePath)){
            var result=(Settings)Serializer.ReadObject(stream);
            if(result.Files==null||result.Disabled==null)throw new InvalidDataException("Повреждён список ключей в "+FilePath);
            if(result.Options==null)result.Options=new Preferences();
            if(result.Options.Rules==null)result.Options.Rules=new Dictionary<string,Policy>();
            return result;
        }
    }
    public void Save(){
        if(Files.Exists(f=>f.Mode==Storage.Session))throw new InvalidOperationException("Сеансовый ключ нельзя сохранить.");
        Directory.CreateDirectory(DirectoryPath);
        string temp=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=File.Create(temp)){Serializer.WriteObject(stream,this);stream.Flush(true);}
            if(File.Exists(FilePath))File.Replace(temp,FilePath,null);else File.Move(temp,FilePath);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    internal static string Fingerprint(byte[] blob){
        using(var sha=SHA256.Create())return "SHA256:"+Convert.ToBase64String(sha.ComputeHash(blob)).TrimEnd('=');
    }
}
