using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Drawing;
using System.IO;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows.Forms;
using Renci.SshNet.Security;

internal sealed partial class Agent {
    sealed class Cache : IDisposable {
        readonly byte[] encrypted;
        readonly Stopwatch age=Stopwatch.StartNew();
        internal Cache(byte[] seed){
            encrypted=(byte[])seed.Clone();
            try{ProtectedMemory.Protect(encrypted,MemoryProtectionScope.SameProcess);}
            catch{Dispose();throw;}
        }
        internal byte[] Open(){
            var copy=(byte[])encrypted.Clone();
            try{ProtectedMemory.Unprotect(copy,MemoryProtectionScope.SameProcess);return copy;}
            catch{Vault.Clear(copy);throw;}
        }
        internal int Minutes(Lifetime t){
            int n=t==Lifetime.Five?5:t==Lifetime.Fifteen?15:t==Lifetime.Thirty?30:t==Lifetime.Hour?60:0;
            return Math.Max(0,n-(int)age.Elapsed.TotalMinutes);
        }
        internal bool Expired(Lifetime term){
            return IsExpired(term,age.Elapsed.TotalMinutes);
        }
        internal static bool IsExpired(Lifetime term,double elapsed){
            int minutes=term==Lifetime.Five?5:term==Lifetime.Fifteen?15:term==Lifetime.Thirty?30:term==Lifetime.Hour?60:0;
            return minutes!=0&&elapsed>=minutes;
        }
        public void Dispose(){Vault.Clear(encrypted);}
    }
    readonly List<FileEntry> temporary=new List<FileEntry>();
    readonly Dictionary<FileEntry,Cache> unlocked=new Dictionary<FileEntry,Cache>();
    readonly HashSet<FileEntry> locked=new HashSet<FileEntry>();
    void Forget(FileEntry f){
        Cache c;
        if(unlocked.TryGetValue(f,out c)){c.Dispose();unlocked.Remove(f);}
        if(temporary.Remove(f)){generation++;settings.Disabled.Remove(f.Identity.SelectionId);locked.Remove(f);}
        else locked.Add(f);
    }
    void ForgetWhere(Func<FileEntry,bool> predicate){
        int count=temporary.Count;
        foreach(var f in settings.Files.Concat(temporary).Where(predicate).ToArray())Forget(f);
        if(!closing&&count!=temporary.Count)UpdateList();
    }
    void Expire(){
        foreach(var pair in unlocked.ToArray())if(pair.Value.Expired(pair.Key.Until)){
            Forget(pair.Key);if(pair.Key.Mode==Storage.Session)UpdateList();
        }
    }
    void BeginSessionRemoval(FileEntry f){
        Forget(f);ui.BeginInvoke(new Action(UpdateList));
    }
    static string ChooseFile(Form parent){
        using(var pick=new OpenFileDialog{Title="Добавить закрытый ключ Ed25519",Filter="Файлы ключей|*.*",CheckFileExists=true}){
            if(pick.ShowDialog(parent)!=DialogResult.OK)throw new OperationCanceledException();
            return pick.FileName;
        }
    }
    internal static byte[] Seed(ED25519Key key){
        var raw=key.PrivateKey;
        if(raw.Length!=32&&raw.Length!=64)throw new InvalidDataException("Неизвестный формат Ed25519.");
        return raw.Take(32).ToArray();
    }
    byte[] ReadSeed(FileEntry f,bool importing){
        using(var key=ReadFile(f.Path)){
            var alg=Algorithm(key);
            if(importing){
                f.Blob=alg.Data;
                f.Name=String.IsNullOrWhiteSpace(key.Key.Comment)?Path.GetFileName(f.Path):key.Key.Comment;
            }
            return Seed((ED25519Key)key.Key);
        }
    }
    void CheckCard(Lifetime until){
        if(until==Lifetime.Removal&&cards.Count==0)
            throw new InvalidOperationException("Подключите YubiKey с доступным ключом PIV.");
    }
    static byte[] LoadVault(FileEntry f){
        return f.Mode==Storage.Hello?ProviderWait.Hello(f.Name,()=>Vault.Load(f)):Vault.Load(f);
    }
    void CleanContainer(FileEntry f){
        if(f==null)return;
        try{Vault.Delete(f);}catch(Exception ex){Notice("Не удалось удалить контейнер Windows Hello или TPM. "+ex.Message);}
    }
    void ReplaceEntry(FileEntry old,FileEntry next){
        var previous=settings.Files.ToList();
        var disabled=settings.Disabled.ToList();
        if(old!=null)settings.Files.Remove(old);
        if(next!=null&&next.Mode!=Storage.Session)settings.Files.Add(next);
        if(old!=null&&(next==null||next.Mode==Storage.Session))settings.Disabled.Remove(old.Identity.SelectionId);
        try{settings.Save();}
        catch{settings.Files=previous;settings.Disabled=disabled;throw;}
        if(old!=null){Forget(old);locked.Remove(old);}
        if(next!=null&&next.Mode==Storage.Session)temporary.Add(next);
    }
    static byte[] StoreDpapi(FileEntry next,byte[] seed){
        Vault.Store(next,seed);return Vault.Load(next);
    }
    bool ConfigureFile(FileEntry old,KeyDraft draft=null){
        if(busy)return false;
        busy=true;
        byte[] seed=null;Cache cache=null;FileEntry next=null;
        bool committed=false;
        try{
            string path=old==null?ChooseFile(ui):old.Path;
            using(var options=new KeyOptions(old?.Name??Path.GetFileName(path),old)){
                if(draft==null&&options.ShowDialog(ui)!=DialogResult.OK)return false;
                var term=draft?.Term??options.Until;var mode=draft?.Mode??options.Mode;
                RefreshCards(false);long epoch=generation;
                CheckCard(term);
                if(old!=null&&!temporary.Contains(old)&&!settings.Files.Contains(old))throw new OperationCanceledException();
                if(old!=null&&old.Mode==mode){
                    if(old.Until==term)return true;
                    var before=old.Until;old.Until=term;
                    try{draft?.Stage();settings.Save();}catch{old.Until=before;throw;}
                    if(old.Mode!=Storage.Session)Forget(old);
                    else{
                        seed=unlocked[old].Open();
                        cache=new Cache(seed);unlocked[old].Dispose();unlocked[old]=cache;cache=null;
                    }
                    UpdateList();return true;
                }
                next=new FileEntry{Mode=mode,Until=term,Path=path,Name=old?.Name,Blob=old?.Blob};
                if(old==null||next.Mode==Storage.Original||old.Mode==Storage.Original){
                    if(String.IsNullOrEmpty(next.Path))next.Path=ChooseFile(ui);
                    seed=ReadSeed(next,old==null);
                }else if(old.Mode==Storage.Session)seed=unlocked[old].Open();
                else seed=LoadVault(old);
                Vault.Verify(next,seed);
                if(All().Any(x=>x.File!=null&&x.File!=old&&x.Blob.SequenceEqual(next.Blob)))
                    throw new InvalidOperationException("Этот ключ уже добавлен. Выберите его и нажмите «Доступ…».");
                if(next.Mode!=Storage.Original){
                    next.BackupPath=next.Path??old?.BackupPath;
                    next.Path=null;
                }
                if(next.Mode==Storage.Dpapi||next.Mode==Storage.Hello){
                    Validate(epoch);
                    var check=next.Mode==Storage.Hello?
                        ProviderWait.Hello(next.Name,()=>{Vault.Store(next,seed);return Vault.Load(next);}):StoreDpapi(next,seed);
                    try{Vault.Verify(next,check);}finally{Vault.Clear(check);}
                }
                Validate(epoch);CheckCard(next.Until);
                if(next.Mode==Storage.Session||next.Until!=Lifetime.Once)cache=new Cache(seed);
                draft?.Stage();ReplaceEntry(old,next);committed=true;Audit.Add("Key",next.Name,old==null?"Imported":"Updated");
                if(cache!=null){unlocked[next]=cache;cache=null;}
                CleanContainer(old);idle.Restart();
                ui.Populate(All(),settings,next.Identity.SelectionId);UpdateStatus();return true;
            }
        }catch(OperationCanceledException){}
        catch(Exception ex){ui.Error("Настройка ключа не завершена. "+ex.Message);}
        finally{
            Vault.Clear(seed);cache?.Dispose();
            if(!committed)CleanContainer(next);
            busy=false;
        }
        return committed;
    }
    FileStream ConfirmBackup(FileEntry f,string path){
        FileStream held=null;
        if(!UiV21.DeleteGuard||string.IsNullOrEmpty(path)||!Path.IsPathRooted(path)||path.StartsWith(@"\\")||!File.Exists(path))return null;
        byte[] seed=null;
        try{
            held=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
            seed=ReadSeed(new FileEntry{Path=path},false);
            Vault.Verify(f,seed);
            return held;
        }catch(OperationCanceledException){held?.Dispose();throw;}
        catch(Exception){held?.Dispose();return null;}
        finally{Vault.Clear(seed);}
    }
    void RemoveFile(){
        var f=ui.Selected?.File;if(f==null||busy)return;
        busy=true;
        try{
            long epoch=generation;
            var name=Named(f.Identity).Name;
            string path=f.Path??f.BackupPath;
            while(true){
                using var backup=ConfirmBackup(f,path);
                bool found=backup!=null;
                string desc=f.Mode==Storage.Original?Dashboard.Local("Only_the_agent_entry_will_be_removed"):
                    f.Mode==Storage.Session?Dashboard.Local("This_key_will_be_removed_from_memory"):
                    Dashboard.Local("The_protected_copy_will_be_deleted")+KeyOptions.Modes[(int)f.Mode];
                desc+="\n"+Settings.Fingerprint(f.Blob)+"\n\n"+(found?
                    Dashboard.Local("Backup_verified_You_can_import_the_key_again")+path:
                    Dashboard.Local("No_verified_backup_Without_one_you_cannot_restor")+name);
                using(var dialog=new Alert(Dashboard.Local("Delete")+name+Dashboard.Local("Symbol"),desc,
                    Dashboard.Local("Delete_key"),found?null:name,found||!UiV21.DeleteGuard?null:Dashboard.Local("Locate_backup"))){
                    var result=dialog.ShowDialog(ui);
                    if(result==DialogResult.Retry){path=ChooseFile(ui);continue;}
                    if(result!=DialogResult.OK)return;
                }
                Validate(epoch);
                if(found&&!File.Exists(path))continue;
                ReplaceEntry(f,null);Audit.Add("Key",name,"Deleted");CleanContainer(f);UpdateList();return;
            }
        }catch(OperationCanceledException){}catch(Exception ex){ui.Error(ex.Message);}
        finally{busy=false;}
    }
    byte[] SignFile(FileEntry f,byte[] data,long epoch){
        CheckCard(f.Until);
        bool once=f.Until==Lifetime.Once;
        byte[] seed=null;
        try{
            Cache c;
            if(unlocked.TryGetValue(f,out c))seed=c.Open();
            else if(f.Mode==Storage.Original)seed=ReadSeed(f,false);
            else seed=LoadVault(f);
            Vault.Verify(f,seed);
            if(PinDialog.Unlisted||settings.Options.For(f.Identity).Confirm||(f.Mode!=Storage.Hello&&(once||locked.Contains(f))&&!passwordEntered)){
                using(var dialog=new PinDialog(Named(f.Identity).Name,confirmation:f)){
                    prompt=dialog;
                    try{if(dialog.ShowDialog()!=DialogResult.OK)throw new OperationCanceledException();}
                    finally{prompt=null;}
                }
            }
            Validate(epoch);CheckCard(f.Until);
            if(c!=null&&!unlocked.ContainsKey(f))throw new OperationCanceledException();
            if(c==null&&!once)unlocked.Add(f,new Cache(seed));
            locked.Remove(f);
            return Vault.Sign(seed,data);
        }finally{Vault.Clear(seed);}
    }
}
