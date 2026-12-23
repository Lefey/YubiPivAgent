using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Security.Cryptography;
using Windows.Security.Credentials;
using Org.BouncyCastle.Math.EC.Rfc8032;

internal static class Vault {
    static readonly CngProvider Platform=new CngProvider("Microsoft Platform Crypto Provider");
    const string Prefix="YubiPivAgent.";
    internal static void Clear(byte[] data){if(data!=null)Array.Clear(data,0,data.Length);}
    static byte[] RandomBytes(){
        var bytes=new byte[32];
        using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
        return bytes;
    }
    internal static void Verify(FileEntry entry,byte[] seed){
        if(seed==null||seed.Length!=32)throw new CryptographicException("Недопустимый размер ключа.");
        byte[] pub=new byte[32];
        Ed25519.GeneratePublicKey(seed,0,pub,0);
        if(!Wire.Join(Wire.Field("ssh-ed25519"),Wire.Field(pub)).SequenceEqual(entry.Blob))
            throw new CryptographicException("Открытый ключ не совпадает.");
    }
    internal static byte[] Sign(byte[] seed,byte[] data){
        byte[] sig=new byte[64];
        Ed25519.Sign(seed,0,data,0,data.Length,sig,0);
        return Wire.Join(Wire.Field("ssh-ed25519"),Wire.Field(sig));
    }
    internal static void Store(FileEntry e,byte[] seed){
        Verify(e,seed);
        if(e.Mode==Storage.Dpapi)e.ProtectedSeed=ProtectedData.Protect(seed,e.Blob,DataProtectionScope.CurrentUser);
        else if(e.Mode==Storage.Hello)Task.Run(()=>Hello(e,seed)).GetAwaiter().GetResult();
        else throw new InvalidOperationException();
    }
    internal static byte[] Load(FileEntry e){
        if(e.Mode==Storage.Dpapi)return ProtectedData.Unprotect(e.ProtectedSeed,e.Blob,DataProtectionScope.CurrentUser);
        if(e.Mode==Storage.Hello)return Task.Run(()=>Hello(e,null)).GetAwaiter().GetResult();
        throw new InvalidOperationException();
    }
    static void Check(KeyCredentialStatus status){
        if(status==KeyCredentialStatus.UserCanceled)throw new OperationCanceledException();
        if(status!=KeyCredentialStatus.Success)throw new CryptographicException("Windows Hello: "+status);
    }
    static void CheckName(string name){
        Guid id;
        if(name==null||!name.StartsWith(Prefix,StringComparison.Ordinal)||!Guid.TryParseExact(name.Substring(Prefix.Length),"N",out id))
            throw new CryptographicException("Неверное имя контейнера.");
    }
    // DPAPI needs both a TPM-unwrapped secret and a reproducible Hello signature.
#if STORAGE_TESTS
    internal static bool Probe()=>Task.Run(()=>WaitFor(KeyCredentialManager.IsSupportedAsync())).GetAwaiter().GetResult();
#endif
    static T WaitFor<T>(IAsyncOperation<T> operation){
        using(var done=new System.Threading.ManualResetEventSlim()){
            operation.Completed=(op,status)=>done.Set();
            done.Wait();
            return operation.GetResults();
        }
    }
    static byte[] Hello(FileEntry e,byte[] seed){
        if(!WaitFor(KeyCredentialManager.IsSupportedAsync()))throw new InvalidOperationException("Windows Hello недоступна. Проверьте настройку PIN и поддержку приложения.");
        bool create=seed!=null;
        if(create){
            string name=Prefix+Guid.NewGuid().ToString("N");
            var options=new CngKeyCreationParameters{Provider=Platform,KeyUsage=CngKeyUsages.Decryption,ExportPolicy=CngExportPolicies.None};
            options.Parameters.Add(new CngProperty("Length",BitConverter.GetBytes(2048),CngPropertyOptions.None));
            using(var tpm=CngKey.Create(CngAlgorithm.Rsa,name,options)){
                e.Container=name;
                byte[] secret = RandomBytes();
                try{using(var rsa=new RSACng(tpm))e.Wrapped=rsa.Encrypt(secret,RSAEncryptionPadding.OaepSHA256);}
                finally{Clear(secret);}
            }
            e.Challenge=RandomBytes();
        }
        CheckName(e.Container);
        var result=create?WaitFor(KeyCredentialManager.RequestCreateAsync(e.Container,KeyCredentialCreationOption.FailIfExists))
                         :WaitFor(KeyCredentialManager.OpenAsync(e.Container));
        Check(result.Status);
        var signed=WaitFor(result.Credential.RequestSignAsync(CryptographicBuffer.CreateFromByteArray(e.Challenge)));
        Check(signed.Status);
        byte[] signature,secretKey=null,entropy=null;
        CryptographicBuffer.CopyToByteArray(signed.Result,out signature);
        try{
            using(var tpm=CngKey.Open(e.Container,Platform))
            using(var rsa=new RSACng(tpm))secretKey=rsa.Decrypt(e.Wrapped,RSAEncryptionPadding.OaepSHA256);
            using(var mac=new HMACSHA256(secretKey))entropy=mac.ComputeHash(signature);
            if(!create)return ProtectedData.Unprotect(e.ProtectedSeed,entropy,DataProtectionScope.CurrentUser);
            e.ProtectedSeed=ProtectedData.Protect(seed,entropy,DataProtectionScope.CurrentUser);
            return null;
        }finally{Clear(signature);Clear(secretKey);Clear(entropy);}
    }
    internal static void Delete(FileEntry e){
        if(e.Mode!=Storage.Hello||e.Container==null)return;
        CheckName(e.Container);
        try{using(var key=CngKey.Open(e.Container,Platform))key.Delete();}
        finally{Task.Run(()=>{
            var op=KeyCredentialManager.DeleteAsync(e.Container);
            using(var done=new System.Threading.ManualResetEventSlim()){
                op.Completed=(a,status)=>done.Set();done.Wait();op.GetResults();
            }
        }).GetAwaiter().GetResult();}
    }
}
