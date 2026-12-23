#if STORAGE_TESTS
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Windows.Security.Credentials;
using Renci.SshNet;
using Renci.SshNet.Security;
using Org.BouncyCastle.Math.EC.Rfc8032;

internal sealed partial class Agent {
    static void Check(bool value){if(!value)throw new Exception("Test failed");}
    internal static void TestStorage(string path,bool hello){
        using(var file=new PrivateKeyFile(path)){
            var f=new FileEntry{Mode=Storage.Dpapi,Blob=Algorithm(file).Data};
            var seed=Seed((ED25519Key)file.Key);
            Vault.Verify(f,seed);
            if(hello){
                f.Mode=Storage.Hello;
                try{
                    Vault.Store(f,seed);
                    var opened=Vault.Load(f);
                    try{Vault.Verify(f,opened);Console.WriteLine("Hello + TPM verified");}
                    finally{Vault.Clear(opened);}
                }finally{Vault.Delete(f);}
                return;
            }
            Vault.Store(f,seed);
            using(var c=new Cache(seed)){
                Check(c.Open().SequenceEqual(seed));
                Check(c.Open().SequenceEqual(seed));
            }
            var serializer=new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(Settings));
            using(var buffer=new MemoryStream()){
                var settings=new Settings();settings.Files.Add(f);
                serializer.WriteObject(buffer,settings);buffer.Position=0;
                f=((Settings)serializer.ReadObject(buffer)).Files.Single();
            }
            var restored=Vault.Load(f);
            Vault.Verify(f,restored);
            var msg=new byte[]{1,3,7};
            var signature=Vault.Sign(restored,msg);
            Check(Ed25519.Verify(signature,signature.Length-64,f.Blob,f.Blob.Length-32,msg,0,msg.Length));
            f.ProtectedSeed[f.ProtectedSeed.Length-1]^=1;
            try{Vault.Load(f);throw new Exception("tamper");}catch(CryptographicException){}
            Console.WriteLine("Ed25519, cache, DPAPI, signature, tamper OK");
        }
        foreach(var n in new[]{5,15,30,60}){
            Lifetime t=n==5?Lifetime.Five:n==15?Lifetime.Fifteen:n==30?Lifetime.Thirty:Lifetime.Hour;
            Check(!Cache.IsExpired(t,n-0.01)&&Cache.IsExpired(t,n));
        }
        foreach(Storage mode in Enum.GetValues(typeof(Storage)))
        foreach(Lifetime term in Enum.GetValues(typeof(Lifetime)))
            using(var dialog=new KeyOptions("test",new FileEntry{Mode=mode,Until=term}))
                Check(dialog.Mode==mode&&dialog.Until==term);
        Console.WriteLine("Serialization, 4 timers and 32 UI combinations OK");
        Console.WriteLine("Existing settings readable: "+Settings.Load().Files.Count);
        using(var provider=new Piv()){
            var cards=provider.List();
            Metadata.Read(cards,provider.Devices);
            Console.WriteLine("PIV cards="+provider.Devices.Count+", identities="+cards.Count+", metadata="+cards.Count(k=>k.Meta!=null));
        }
        try{Console.WriteLine("Hello available: "+Vault.Probe());}catch(Exception ex){Console.WriteLine(ex);}
        try{
            using(var key=CngKey.Create(CngAlgorithm.Rsa,"YubiPivAgent.Test."+Guid.NewGuid().ToString("N"),
                new CngKeyCreationParameters{Provider=new CngProvider("Microsoft Platform Crypto Provider")})){
                try{using(var rsa=new RSACng(key)){
                    var block=new byte[32];Check(rsa.Decrypt(rsa.Encrypt(block,RSAEncryptionPadding.OaepSHA256),RSAEncryptionPadding.OaepSHA256).SequenceEqual(block));
                    Console.WriteLine("TPM roundtrip OK");
                }}finally{key.Delete();}
            }
        }catch(Exception ex){Console.WriteLine(ex);}
    }
}
#endif
