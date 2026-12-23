using System;
using System.Collections.Generic;
using System.Linq;

internal enum Availability { Missing,Paused,Hidden,Locked,Ready }
internal sealed partial class Dashboard {
    internal Func<Identity,bool> Ready;
    readonly Dictionary<string,Identity> remembered=new Dictionary<string,Identity>();
    readonly HashSet<Identity> missing=new HashSet<Identity>();
    static Availability Priority(bool absent,bool paused,bool hidden,bool ready)=>
        absent?Availability.Missing:paused?Availability.Paused:hidden?Availability.Hidden:ready?Availability.Ready:Availability.Locked;
    Availability AvailabilityOf(Identity k)=>Priority(missing.Contains(k),Paused,config.Disabled.Contains(k.SelectionId),Ready?.Invoke(k)==true);
    static string Device(Identity k)=>k.Source?.Split('·')[0].Trim()??"YubiKey";
}
internal sealed partial class Agent {
    bool Ready(Identity k){
        var f=k.File;
        if(f==null)return cards.Any(x=>x.SelectionId==k.SelectionId)&&piv!=null&&piv.Unlocked(k);
        return unlocked.ContainsKey(f)||(f.Mode==Storage.Dpapi&&f.Until!=Lifetime.Once&&!locked.Contains(f));
    }
    void UnlockFile(FileEntry f){
        if(!UiV21.KeyStates||busy||ui.Paused||!Desktop.IsInteractive()||f.Until==Lifetime.Once||
           !settings.Files.Contains(f)||settings.Disabled.Contains(f.Identity.SelectionId)||unlocked.ContainsKey(f))return;
        busy=true;long epoch=generation;byte[] seed=null;
        try{
            CheckCard(f.Until);
            seed=f.Mode==Storage.Original?ReadSeed(f,false):LoadVault(f);
            Vault.Verify(f,seed);Validate(epoch);CheckCard(f.Until);
            if(!settings.Files.Contains(f)||ui.Paused||settings.Disabled.Contains(f.Identity.SelectionId))return;
            unlocked.Add(f,new Cache(seed));locked.Remove(f);idle.Restart();
        }catch(OperationCanceledException){}catch(Exception ex){ui.Error(ex);}
        finally{Vault.Clear(seed);busy=false;ui.Pulse();}
    }
}
