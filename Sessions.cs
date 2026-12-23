using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Text;
using System.Runtime.InteropServices;
using static Dashboard;

internal sealed partial class Agent {
    string transportError;
    DateTime retry;
    readonly Queue<DateTime> requests=new Queue<DateTime>();
    Identity Named(Identity k){
        var alias=settings.Options.For(k).Alias;
        if(!string.IsNullOrWhiteSpace(alias))return new Identity{Name=alias,File=k.File,Source=k.Source,Blob=k.Blob,Slot=k.Slot,Meta=k.Meta,Touch=k.Touch,Tries=k.Tries,Maximum=k.Maximum,Id=k.Id,Algorithm=k.Algorithm};
        return k;
    }
    internal static bool OutsideList(Policy p,string client)=>!string.IsNullOrEmpty(p.Apps)&&!p.Apps.Split('\n').Contains(client,StringComparer.OrdinalIgnoreCase);
    bool Allowed(Identity k,string client)=>CanOffer(settings.Options,k,client);
    internal static bool CanOffer(Preferences prefs,Identity k,string client){
        var p=prefs.For(k);
        if(client==null)return !p.NoPageant&&string.IsNullOrEmpty(p.Apps);
        return !p.NoPipe&&(!OutsideList(p,client)||(UiV21.SignatureDialog&&p.AskOutsideList&&Path.IsPathRooted(client)));
    }
    bool WithinLimit(){
        var now=DateTime.UtcNow;
        while(requests.Count>0&&now-requests.Peek()>=TimeSpan.FromMinutes(1))requests.Dequeue();
        if(settings.Options.Limit<=0)return true;
        if(requests.Count>=settings.Options.Limit){Notice(Dashboard.Local("Request_limit_reached"));return false;}
        requests.Enqueue(now);return true;
    }
    // Parse only the SSH userauth fields. This is a client claim, never a trusted host.
    static string UserName(byte[] data,byte[] blob){
        try{
            int i=0;Wire.Take(data,ref i);
            if(data[i++]!=50)return null;
            var user=Encoding.UTF8.GetString(Wire.Take(data,ref i));
            if(Encoding.ASCII.GetString(Wire.Take(data,ref i))!="ssh-connection"||
                Encoding.ASCII.GetString(Wire.Take(data,ref i))!="publickey"||data[i++]!=1)return null;
            Wire.Take(data,ref i);
            if(!Wire.Take(data,ref i).SequenceEqual(blob)||i!=data.Length||user.Length>64||user.Any(c=>!char.IsLetterOrDigit(c)&&!"_-@.".Contains(c)))return null;
            return user;
        }catch(Exception){return null;}
    }
    void SystemEvent(int reason){
        if(reason==0)return;
        manager?.Locked(); // Dashboard handles WTS and power events with the event type.
        var p=settings.Options;
        bool global=reason==6||(reason==8?p.LockSleep:reason==4?p.LockRdp:p.LockWindows);
        generation++;if(prompt!=null)prompt.DialogResult=DialogResult.Cancel;
        piv?.Reset();
        ForgetWhere(f=>reason==6||(UiV21.LockOverrides&&(reason==7||reason==8)?(reason==7?EffectiveKeyPolicy.For(f,p).Windows:EffectiveKeyPolicy.For(f,p).Sleep):(global&&f.Until!=Lifetime.Exit)||(reason==8?p.For(f.Identity).OnSleep:p.For(f.Identity).OnLock)));
        Audit.Add("Windows","—",reason==7?"ScreenLock":reason==8?"Sleep":reason==4?"RDP":reason==6?"Logoff":"Disconnect");
    }
    void Revoke(Identity key){
        generation++;
        if(key.File==null)piv?.Reset();else Forget(key.File);
        Audit.Add("Lock",key.Name,"Manual");UpdateList();
    }
    void PauseAgent(){ui.Paused=!ui.Paused;Audit.Add("Agent","—",ui.Paused?"Paused":"Resumed");if(ui.Paused)Lock();UpdateList();ui.ThemeChanged();}
    string KeyState(Identity k){
        var f=k.File;
        if(ui.Paused)return Dashboard.Local("Paused_2");
        if(!UiV21.KeyStates&&(settings.Options.For(k).Confirm||f?.Until==Lifetime.Once))return Dashboard.Local("Confirm_every_signature");
        if(UiV21.KeyStates){
            if(settings.Disabled.Contains(k.SelectionId))return Dashboard.Local("Hidden_from_clients");
            if(!Ready(k))return f==null?Dashboard.Local("PIN_required"):f.Until==Lifetime.Once?Dashboard.Local("Per_signature"):f.Mode==Storage.Hello?"Windows Hello":f.Mode==Storage.Original?Dashboard.Local("Open_file"):Dashboard.Local("Unlock");
            if(f==null)return Dashboard.Local("Until_PIV_logout");
            if(!unlocked.ContainsKey(f))return Dashboard.Local("Available");
            int remaining=unlocked[f].Minutes(f.Until);
            return remaining>0?Dashboard.Local("Until")+DateTime.Now.AddMinutes(remaining).ToString("HH:mm"):
                f.Until==Lifetime.Windows?Dashboard.Local("Until_Windows_locks"):
                f.Until==Lifetime.Removal?Dashboard.Local("Until_removal"):Dashboard.Local("Until_exit");
        }
        if(f==null)return piv!=null&&piv.Unlocked(k)?Dashboard.Local("PIV_session_open"):Dashboard.Local("PIN_required_2");
        Cache c;
        if(!unlocked.TryGetValue(f,out c))return f.Mode==Storage.Dpapi&&!locked.Contains(f)?Dashboard.Local("Automatic_access"):Dashboard.Local("Locked");
        int mins=c.Minutes(f.Until);
        return Dashboard.Local("Unlocked")+(mins>0?"  ·  "+mins+Dashboard.Local("min"):"");
    }
    void HandlePinFailure(Identity key,PinFailure error,PinDialog dialog,bool rejected,PipeClient client){
        piv?.Reset();
        foreach(var card in cards){card.Tries=-1;card.Maximum=-1;}
        Metadata.Read(cards,piv.Devices);
        var actual=cards.FirstOrDefault(k=>k.SelectionId==key.SelectionId);
        int left=actual?.Tries??-1;
        bool blocked=error.Blocked||left==0;
        Audit.Add(rejected?"SSH":"PIN",key.Name,blocked?"Blocked":left<0?"Incorrect":"Incorrect:"+left,
            rejected?(client==null?"Pageant":"OpenSSH"):"",rejected?Audit.ClientName(client):"");
        long epoch=generation;
        ui.BeginInvoke(new Action(()=>{
            if(closing||busy||generation!=epoch||actual==null||!Desktop.IsInteractive()){dialog?.Dispose();return;}
            if(blocked){
                dialog?.Dispose();
                string names=string.Join(", ",cards.Where(k=>k.Slot==key.Slot).Select(k=>Named(k).Name));
                Alert.ShowAlert(ui,Dashboard.Local("YubiKey_PIN_locked"),key.Source+"\n"+
                    Dashboard.Local("Unavailable_keys")+names+"\n"+
                    Dashboard.Local("Unblock_the_PIN_with_your_PUK_in_YubiKey_Manager"));
                return;
            }
            if(dialog==null)return;
            dialog.PrepareRetry(left,actual.Maximum,rejected);
            EnterPin(actual,dialog);
        }));
    }
    void EnterPin(Identity key,PinDialog retryWindow=null){
        if(key==null||busy||ui.Paused||!cards.Any(k=>k.SelectionId==key.SelectionId)||!Desktop.IsInteractive())return;
        busy=true;long epoch=generation;PinDialog dialog=retryWindow;
        try{
            piv.Login(key,login=>{
                dialog=dialog??new PinDialog(key.Name,tries:key.Tries);
                prompt=dialog;try{return dialog.Prompt(login);}finally{prompt=null;}
            },()=>Validate(epoch));
            Validate(epoch);idle.Restart();Audit.Add("PIN",key.Name,"OK");
        }catch(OperationCanceledException){Audit.Add("PIN",key.Name,PinDialog.TimedOut?"Timeout":"Cancelled");piv.Reset();}
        catch(PinFailure ex) when(UiV21.InlinePin){HandlePinFailure(key,ex,dialog,false,null);dialog=null;}
        catch(Exception ex){Audit.Add("PIN",key.Name,Audit.Failure(ex));piv.Reset();foreach(var k in cards)k.Tries=-1;ui.Error(ex);}
        finally{dialog?.Dispose();busy=false;}
    }
    void TrayMenu(ContextMenuStrip menu){
        menu.Items.Clear();

        menu.Items.Add("OpenSSH · "+(pipe==null?Dashboard.Local("off"):Dashboard.Local("listening"))+"    Pageant · "+(pageant==null?Dashboard.Local("off"):Dashboard.Local("listening"))).Enabled=false;
        foreach(var k in All()){
            var entry=menu.Items.Add(k.Name.Replace("&","&&")+"   ·   "+(ui.Paused||!settings.Disabled.Contains(k.SelectionId)?KeyState(k):Dashboard.Local("Hidden_from_clients")));
            entry.Click+=delegate{ui.Navigate(0);Open();};
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Dashboard.Local("Lock_all_keys"),null,delegate{Lock();Audit.Add("Lock","—","Manual");});
        menu.Items.Add(ui.Paused?Dashboard.Local("Resume_agent"):Dashboard.Local("Pause_agent"),null,delegate{PauseAgent();});
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("◈  YubiPivAgent",null,delegate{Open();});
        menu.Items.Add(Dashboard.Local("Settings"),null,delegate{ui.Navigate(1);Open();});
        menu.Items.Add(Dashboard.Local("Activity"),null,delegate{ui.Navigate(5);Open();});
        menu.Items.Add(Dashboard.Local("Exit"),null,delegate{ExitThread();});
    }
    Icon badge;string lastIcon;
    void TickAgent(){
        if(ui.Visible)ui.Pulse();
        if(!busy&&settings.Options.Retry&&DateTime.UtcNow>=retry&&((pipe==null&&settings.Pipe)||(pageant==null&&settings.Pageant))){
            retry=DateTime.UtcNow.AddSeconds(20);ConfigureTransports(false);
        }
        var state=prompt!=null&&prompt.Visible?"attention":transportError!=null||cardError!=null?"error":
            ui.Paused?"pause":All().Any(k=>!settings.Disabled.Contains(k.SelectionId)&&Ready(k))?"ok":"locked";
        var size=AppIcons.TraySize();
        string resource="Tray-"+state+"-"+AppIcons.TaskbarTheme()+".ico";
        var id=resource+size+settings.Options.Language;
        if(lastIcon==id)return;
        var next=AppIcons.Load(resource,size);
        string hint=state switch{
            "attention"=>Dashboard.T("ждёт вашего ответа","waiting for your response"),
            "pause"=>Dashboard.T("на паузе","paused"),
            "locked"=>Dashboard.T("нет разблокированных ключей","no unlocked keys"),
            "error"=>Dashboard.T("ошибка подключения","connection error"),
            _=>Dashboard.T("готов к работе","ready")};
        var previous=badge;tray.Icon=badge=next;tray.Text="YubiPivAgent — "+hint;
        lastIcon=id;previous?.Dispose();
    }
}

internal static class Audit {
    internal static readonly List<string> Rows=new List<string>();
    static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"YubiPivAgent","activity.tsv");
    internal static string PathName=>FileName;
    internal static void Init(){
        try{if(ThemedForm.Pref.Days>0&&File.Exists(FileName))Rows.AddRange(File.ReadLines(FileName).Take(2000));Trim();}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static string Failure(Exception e)=>e is PinFailure pin?(pin.Blocked?"Blocked":"Incorrect"):"Error";
    internal static string ClientName(PipeClient client)=>UiV21.ClientDetails?
        client?.Description()??Dashboard.Local("V21_Unknown_application"):Path.GetFileName(client?.Image)??"";
    internal static int Revision;
    internal static void Add(string kind,string key,string result,string channel="",string app=""){
        string Clean(string value)=>new string((value??"").Where(c=>!char.IsControl(c)).Take(1024).ToArray());
        var stamp=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
        Rows.Insert(0,string.Join("\t",stamp,Clean(kind),Clean(key),Clean(result),Clean(channel),Clean(app),Dashboard.Code(kind,result).ToString()));
        Revision++;Trim();
    }
    internal static void Trim(){
        var days=ThemedForm.Pref.Days;
        if(Rows.Count>2000)Rows.RemoveRange(2000,Rows.Count-2000);
        try{
            if(days<=0)return;
            string cutoff=DateTime.Now.AddDays(-Math.Min(365,days)).ToString("yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
            Rows.RemoveAll(s=>string.CompareOrdinal(s,cutoff)<0);
            Directory.CreateDirectory(Path.GetDirectoryName(FileName));File.WriteAllLines(FileName,Rows);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
