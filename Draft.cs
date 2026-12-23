using System;
using System.IO;
using System.Linq;
using Forms=System.Windows.Forms;
internal sealed partial class Dashboard {
    KeyDraft draft,original;
    string pipeDraft;
    string SavedPipe=>Pref.PipeName??"openssh-ssh-agent";
    bool PipeDirty=>pipeDraft!=null&&pipeDraft!=SavedPipe;
    string ChangeCount()=>Dashboard.Local("V21_Unsaved_changes")+draft.Changes(original);
    void Discard(){draft=original=null;pipeDraft=null;}
    bool ResolveChanges(){
        if((draft?.Changes(original)??0)>0||PipeDirty){
            using var confirm=new Alert(Dashboard.Local("V21_Save_changes"),PipeDirty?Dashboard.Local("V21_OpenSSH_pipe_name_changed"):ChangeCount(),Dashboard.Local("V21_Save"),null,Dashboard.Local("V21_Discard"),Dashboard.Local("V21_Stay"));
            var result=confirm.ShowDialog(this);
            if(result==Forms.DialogResult.OK){if(!CommitDraft())return false;}
            else if(result!=Forms.DialogResult.Retry)return false;
        }
        Discard();return true;
    }
    bool CommitDraft(){
        try{
            if(PipeDirty){
                if(!System.Text.RegularExpressions.Regex.IsMatch(pipeDraft,@"\A[\w.-]{1,90}\z"))throw new ArgumentException(Dashboard.Local("V21_Invalid_pipe_name"));
                var before=Pref.PipeName;Pref.PipeName=pipeDraft;
                try{config.Save();}catch{Pref.PipeName=before;throw;}
                TransportsChanged?.Invoke();return true;
            }
            if(draft==null||draft.Changes(original)==0)return true;
            var k=editing;var p=draft.Rule.Clone();p.Alias=p.Alias.Trim();
            if(p.Alias.Length==0||p.Alias.Any(char.IsControl))throw new ArgumentException(Dashboard.Local("V21_Check_the_key_name"));
            if((p.Apps??"").Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries).Any(x=>!Path.IsPathRooted(x)||!x.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!File.Exists(x)))throw new ArgumentException(Dashboard.Local("V21_Check_EXE_paths"));
            p.OnLock=p.WindowsOverride==true;p.OnSleep=p.SleepOverride==true;p.OnRemoval=p.RemovalOverride==true;
            bool exists=Pref.Rules.TryGetValue(k.SelectionId,out var previous);
            draft.Stage=()=>Pref.Rules[k.SelectionId]=p;
            bool saved=false;
            try{
                if(k.File!=null&&(draft.Mode!=original.Mode||draft.Term!=original.Term)){
                    if(ChangeStorage?.Invoke(k.File,draft)!=true)return false;
                }else {draft.Stage();config.Save();}
                saved=true;
            }finally{if(!saved){if(exists)Pref.Rules[k.SelectionId]=previous;else Pref.Rules.Remove(k.SelectionId);}}
            Audit.Add("Key",k.Name,"Updated");PreferencesChanged?.Invoke();return true;
        }catch(Exception e){Error(e);return false;}
    }
}
