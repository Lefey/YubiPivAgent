using System;
using System.Linq;
internal sealed class KeyDraft {
    internal readonly Policy Rule;
    internal Action Stage;
    internal Storage Mode;
    internal Lifetime Term;
    internal KeyDraft(Identity k,Policy p){
        Rule=p.Clone();Rule.OnLock=Rule.OnSleep=Rule.OnRemoval=false;if(p.OnLock)Rule.WindowsOverride=true;if(p.OnSleep)Rule.SleepOverride=true;if(p.OnRemoval)Rule.RemovalOverride=true;Rule.Alias=p.Alias??k.Name;
        if(k.File!=null){Mode=k.File.Mode;Term=k.File.Until;}
    }
    internal int Changes(KeyDraft b){
        var a=Rule;var r=b.Rule;
        return new[]{a.Alias!=r.Alias,(a.Apps??"")!=(r.Apps??""),a.NoPipe!=r.NoPipe,a.NoPageant!=r.NoPageant,
          a.AskOutsideList!=r.AskOutsideList,a.Confirm!=r.Confirm,a.WindowsOverride!=r.WindowsOverride,a.SleepOverride!=r.SleepOverride,
          a.RemovalOverride!=r.RemovalOverride,Mode!=b.Mode,Term!=b.Term}.Count(x=>x);
    }
}
internal sealed class EffectiveKeyPolicy {
    internal bool Windows,Sleep,Removal,Pageant,Pipe,Confirm;
    internal string Token;
    internal static EffectiveKeyPolicy Compute(KeyDraft d,Preferences global,Identity token){
        var p=d.Rule;bool hardware=token!=null,normal=d.Term!=Lifetime.Exit;
        return new EffectiveKeyPolicy{
            Windows=hardware||(p.WindowsOverride??(p.OnLock||normal&&global.LockWindows)),
            Sleep=hardware||(p.SleepOverride??(p.OnSleep||normal&&global.LockSleep)),
            Removal=hardware||d.Term==Lifetime.Removal||(p.RemovalOverride??(p.OnRemoval||global.Removal)),
            Pageant=!p.NoPageant&&string.IsNullOrEmpty(p.Apps),Pipe=!p.NoPipe,
            Confirm=p.Confirm||!hardware&&d.Term==Lifetime.Once&&d.Mode!=Storage.Hello,Token = hardware ? token.Meta : null
        };
    }
    internal static EffectiveKeyPolicy For(FileEntry file,Preferences global){
        var k=file.Identity;return Compute(new KeyDraft(k,global.For(k)),global,null);
    }
}
