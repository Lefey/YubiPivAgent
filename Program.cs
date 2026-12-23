using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Security;

internal sealed partial class Agent : ApplicationContext {
    readonly Hardware hardware=new Hardware();
    readonly Settings settings=Settings.Load();
    readonly Dashboard ui;
    readonly NotifyIcon tray;
    readonly Timer monitor=new Timer{Interval=500};
    readonly Stopwatch idle=Stopwatch.StartNew();
    Piv piv;
    Pageant pageant;
    OpenSshPipe pipe;
    PinDialog prompt;
    List<Identity> cards=new List<Identity>();
    string snapshot,cardError;
    DateTime nextCardRetry;
    long generation;
    bool busy,closing;

    internal Agent(){
        ui=new Dashboard(settings);Audit.Init();
        var window=ui.Handle;
        var menu=new ContextMenuStrip();
        menu.Items.Add("Открыть YubiPivAgent",null,delegate{Open();});
        menu.Items.Add("Заблокировать",null,delegate{Lock();});
        menu.Items.Add("Выход",null,delegate{ExitThread();});
        tray=new NotifyIcon{Text="YubiPivAgent",Icon=AppIcons.Main,ContextMenuStrip=menu,Visible=true};
        tray.DoubleClick+=delegate{Open();};
        ui.SystemLock+=SystemEvent;ui.ManualLock+=()=>{Lock();Audit.Add("Lock","—","Manual");ui.Status(Dashboard.Local("V21_Keys_locked"));};
        ui.State=KeyState;ui.Ready=Ready;ui.Revoke+=Revoke;ui.Login+=()=>{if(ui.Selected?.File==null)EnterPin(ui.Selected);else UnlockFile(ui.Selected.File);};
        ui.Pause+=PauseAgent;ui.Quit+=()=>{if(!busy)ExitThread();};
        menu.Opening+=delegate{TrayMenu(menu);};ThemedForm.PrepareMenu(menu);
        ui.ShowKeys+=delegate{RefreshCards(true);};
        ui.KeyToggled+=ToggleKey;
        ui.ManagePiv+=OpenPiv;
        ui.ChangeStorage=(f,d)=>ConfigureFile(f,d);ui.Import+=()=>ConfigureFile(null);ui.Edit+=()=>ConfigureFile(ui.Selected?.File);ui.Remove+=RemoveFile;
        ui.TransportsChanged+=delegate{ConfigureTransports(true);};
        ui.PreferencesChanged+=delegate{Save();UpdateList();Audit.Trim();};
        ConfigureTransports(false);
        RefreshCards(true);
        monitor.Tick+=delegate{
            if(!adminRunning)RefreshCards(false);
            Expire();TickAgent();
            if(settings.IdleMinutes>0&&!busy&&(unlocked.Count>0||cards.Any(k=>piv.Unlocked(k)))&&idle.Elapsed.TotalMinutes>=settings.IdleMinutes){Lock();Audit.Add("Lock","—","Idle");}
        };
        TickAgent();monitor.Start();Audit.Add("Agent","—","Started");
        if(!settings.StartHidden)Open();
    }
    void Open(){ui.Show();if(ui.WindowState==FormWindowState.Minimized)ui.WindowState=FormWindowState.Normal;ui.Activate();}
    void Notice(string message){if(settings.Options.Notify)tray.ShowBalloonTip(4000,"YubiPivAgent",message,ToolTipIcon.Warning);}
    void Save(){try{settings.Save();}catch(Exception ex){ui.Error("Не удалось сохранить настройки. "+ex.Message);}}
    void UpdateStatus(){
        ui.PageantActive=pageant!=null;ui.PipeActive=pipe!=null;ui.Fault=cardError??transportError;ui.Pulse();
    }
    void ConfigureTransports(bool save){
        transportError=null;retry=DateTime.UtcNow.AddSeconds(20);
        if(pipe!=null&&pipe.Address!=@"\\.\pipe\"+(settings.Options.PipeName??"openssh-ssh-agent")){pipe.Dispose();pipe=null;}
        if(!settings.Pageant&&pageant!=null){pageant.Dispose();pageant=null;Lock();}
        if(!settings.Pipe&&pipe!=null){pipe.Dispose();pipe=null;Lock();}
        if(settings.Pageant&&pageant==null){
            try{pageant=new Pageant(req=>Respond(req,null),()=>{generation++;if(prompt!=null)prompt.DialogResult=DialogResult.Cancel;});}
            catch(Exception ex){transportError=ex.Message;if(save)ui.Error(ex);else if(!monitor.Enabled)Notice(ex.Message);}
        }
        if(settings.Pipe&&pipe==null){
            try{pipe=new OpenSshPipe(PipeRequest,PipeFailure,settings.Options.PipeName);}
            catch(Exception ex){
                transportError=ex.Message;
                string message="Канал "+OpenSshPipe.Path+" недоступен. Его могла занять служба Windows ssh-agent. Освободите канал и включите переключатель ещё раз.\n\n"+ex.Message;
                if(save)ui.Error(message);else if(!monitor.Enabled)Notice(message);
            }
        }
        if(save)Save();
        UpdateStatus();
    }
    Task<byte[]> PipeRequest(OpenSshPipe source,byte[] request,PipeClient client){
        var done=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        try{ui.BeginInvoke(new Action(()=>{try{done.SetResult(!closing&&source==pipe?Respond(request,client):new byte[]{5});}catch(Exception ex){done.SetException(ex);}}));}
        catch(InvalidOperationException){done.SetResult(new byte[]{5});}
        return done.Task;
    }
    void PipeFailure(OpenSshPipe source,string message){
        try{ui.BeginInvoke(new Action(()=>{if(source!=pipe)return;pipe.Dispose();pipe=null;transportError=message;UpdateStatus();Notice(message);}));}
        catch(InvalidOperationException){}
    }
    void Lock(){Lock(false);}
    void Lock(bool system){
        generation++;
        if(prompt!=null)prompt.DialogResult=DialogResult.Cancel;
        if(piv!=null)piv.Reset();
        ForgetWhere(f=>!system||f.Until!=Lifetime.Exit);idle.Restart();
    }
    sealed class CardScan {
        internal string Snapshot,Error;
        internal Piv Provider;
        internal List<Identity> Keys=new List<Identity>();
    }
    static CardScan ReadCards(Piv provider,string dll,string next,bool detect){
        var scan=new CardScan{Provider=provider,Snapshot=next};
        try{
            if(!string.IsNullOrEmpty(next)&&detect){
                var reader=scan.Provider??(scan.Provider=new Piv(dll));
                scan.Keys=reader.List();
                if(!scan.Keys.Any(reader.Unlocked))Metadata.Read(scan.Keys,reader.Devices);
            }
        }catch(Exception ex){scan.Provider?.Reset();scan.Error="PIV: "+ex.Message;}
        return scan;
    }
    void RefreshCards(bool force,CardScan prepared=null){
        if(adminRunning&&prepared==null)return;
        string next=prepared==null?hardware.Snapshot():prepared.Snapshot;
        if(snapshot==next&&!force&&(cardError==null||DateTime.UtcNow<nextCardRetry))return;
        bool previous=ui.Devices.Length>0;
        bool firstScan=snapshot==null;
        bool changed=snapshot!=next;
        if(changed){
            if(piv!=null)piv.Devices.Clear();
            if(snapshot!=null){

                if(UiV21.LockOverrides)ForgetWhere(f=>EffectiveKeyPolicy.For(f,settings.Options).Removal);
                else if(settings.Options.Removal)Lock();
                else ForgetWhere(f=>settings.Options.For(f.Identity).OnRemoval);
            }
            snapshot=next;generation++;ForgetWhere(f=>f.Until==Lifetime.Removal);if(prompt!=null)prompt.DialogResult=DialogResult.Cancel;piv?.Reset();}
        var scan=prepared??ReadCards(piv,settings.Options.Dll,next,force||settings.Options.Detect||!changed);
        piv=scan.Provider;cards=scan.Keys;cardError=scan.Error;
        if(cardError!=null)nextCardRetry=DateTime.UtcNow.AddSeconds(5);
        ui.Devices=String.IsNullOrEmpty(next)||piv==null||cardError!=null?new string[0]:piv.Devices.ToArray();
        if(changed&&!firstScan)Audit.Add("PIV","—",previous&&ui.Devices.Length==0?"Detached":!previous&&ui.Devices.Length>0?"Attached":"Device change");
        UpdateList();
        if(changed&&settings.Options.AutoLogin&&cards.Count>0&&!busy){
            var card=cards.FirstOrDefault(x=>!settings.Disabled.Contains(x.SelectionId));
            if(card!=null)ui.BeginInvoke(new Action(()=>EnterPin(card)));
        }
    }
    IEnumerable<Identity> All(){return cards.Concat(settings.Files.Concat(temporary).Select(f=>f.Identity)).Select(Named);}
    IEnumerable<Identity> Offered(string client){return All().Where(k=>Allowed(k,client)&&!settings.Disabled.Contains(k.SelectionId)).GroupBy(k=>Convert.ToBase64String(k.Blob)).Select(g=>g.First());}
    void UpdateList(){ui.Populate(All(),settings);UpdateStatus();}
    void ToggleKey(Identity key,bool enabled){
        settings.Disabled.Remove(key.SelectionId);
        if(!enabled){
            if(key.File?.Mode==Storage.Session){BeginSessionRemoval(key.File);return;}
            settings.Disabled.Add(key.SelectionId);
            if(key.File!=null)Forget(key.File);else{generation++;piv?.Reset();}
        }
        Audit.Add("Key",key.Name,enabled?"Enabled":"Disabled");
        Save();
    }
    bool passwordEntered;
    PrivateKeyFile ReadFile(string path){
        if(new FileInfo(path).Length>4*1024*1024)throw new InvalidDataException("Файл SSH-ключа слишком большой.");
        try{return new PrivateKeyFile(path);}
        catch(SshPassPhraseNullOrEmptyException){
            using(var box=new PinDialog(Path.GetFileName(path),true)){
                prompt=box;
                try{passwordEntered=true;return new PrivateKeyFile(path,box.FilePassword());}
                finally{prompt=null;}
            }
        }
    }
    static HostAlgorithm Algorithm(PrivateKeyFile key){
        var alg=key.HostKeyAlgorithms.FirstOrDefault(x=>x.Name=="ssh-ed25519");
        if(alg==null)throw new InvalidDataException("Выберите закрытый ключ Ed25519 в формате OpenSSH.");
        return alg;
    }
    void Validate(long epoch){
        RefreshCards(false);
        if(epoch!=generation||!Desktop.IsInteractive())throw new OperationCanceledException();
    }
    byte[] Respond(byte[] request,PipeClient details){
        string client=details?.Image;
        if(busy||closing||ui.Paused||request.Length==0)return new byte[]{5};
        busy=true;string attempted=null;Identity hardwareKey=null;PinDialog pinWindow=null;PinDialog.TimedOut=false;
        long start=generation;
        void Record(string result)=>Audit.Add("SSH",attempted??"—",result,client==null?"Pageant":"OpenSSH",
            Audit.ClientName(details));
        try{
            RefreshCards(false);
            if(!Desktop.IsInteractive()){Lock(true);return new byte[]{5};}
            Expire();
            if(request[0]==11&&request.Length==1){
                var keys=Offered(client).ToList();
                return Wire.Join(new byte[]{12},Wire.Number(keys.Count),keys.SelectMany(k=>Wire.Join(Wire.Field(k.Blob),Wire.Field(k.Name))).ToArray());
            }
            if(request[0]!=13)return new byte[]{5};
            long epoch=generation;int pos=1;
            byte[] blob=Wire.Take(request,ref pos),data=Wire.Take(request,ref pos);
            if(pos!=request.Length-4)return new byte[]{5};
            uint flags=(uint)Wire.ReadNumber(request,pos);
            var key=Offered(client).FirstOrDefault(k=>k.Blob.SequenceEqual(blob));
            start=epoch;
            if(key==null){
                var missing=All().FirstOrDefault(k=>k.Blob.SequenceEqual(blob));
                attempted=missing?.Name;
                Record(missing==null?"Missing":settings.Disabled.Contains(missing.SelectionId)?"Disabled":"Restricted");
                return new byte[]{5};
            }
            if(key.Algorithm!="ssh-rsa"&&flags!=0){attempted=key.Name;Record("Unsupported");return new byte[]{5};}
            attempted=key.Name;
            if(!WithinLimit()){Record("Limit");return new byte[]{5};}
            PinDialog.Details=UiV21.ClientDetails?details:null;PinDialog.Client=client;PinDialog.Account=UserName(data,blob);
            var rule=settings.Options.For(key);
            PinDialog.HasList=!string.IsNullOrEmpty(rule.Apps);
            PinDialog.Unlisted=OutsideList(rule,client);
            byte[] signature;
            if(key.File==null&&(rule.Confirm||PinDialog.Unlisted)){
                using(var box=new PinDialog(key.Name,hardware:key)){
                    prompt=box;
                    try{if(box.ShowDialog()!=DialogResult.OK)throw new OperationCanceledException();}finally{prompt=null;}
                }
                Validate(epoch);
            }
            if(key.File!=null){
                passwordEntered=false;signature=SignFile(key.File,data,epoch);
            }else{
                hardwareKey=key;
                signature=piv.Sign(key,data,flags,login=>{
                    pinWindow?.Dispose();pinWindow=new PinDialog(key.Name,tries:key.Tries);prompt=pinWindow;try{return pinWindow.Prompt(login);}finally{prompt=null;}
                },()=>Validate(epoch));
            }
            Validate(epoch);idle.Restart();Record("OK");return Wire.Join(new byte[]{14},Wire.Field(signature));
        }catch(OperationCanceledException){
            if(attempted!=null)Record(PinDialog.TimedOut?"Timeout":start!=generation?"SessionChanged":"Cancelled");
            if(request[0]==13)ui.Status(Dashboard.Local("V21_Signature_cancelled_or_card_session_changed"));
            return new byte[]{5};
        }
        catch(PinFailure pin) when(hardwareKey!=null&&UiV21.InlinePin){
            HandlePinFailure(hardwareKey,pin,pinWindow,true,details);pinWindow=null;
            return new byte[]{5};
        }
        catch(Exception ex){
            if(attempted!=null)Record(Audit.Failure(ex));
            foreach(var k in cards)k.Tries=-1;
            Lock();
            ui.Status(ex is PinFailure?Dashboard.Local("V21_PIV_PIN_error"):"Ошибка подписи: "+ex.Message);
            if(ex is PinFailure)ui.BeginInvoke(new Action(()=>ui.Error(ex)));else Notice(ex.Message);
            return new byte[]{5};
        }
        finally{pinWindow?.Dispose();busy=false;PinDialog.Unlisted=PinDialog.HasList=false;PinDialog.Details=null;PinDialog.Client=PinDialog.Account=null;}
    }
    protected override void Dispose(bool disposing){
        if(disposing){
            closing=true;monitor.Stop();monitor.Dispose();pipe?.Dispose();pageant?.Dispose();Lock();piv?.Dispose();hardware.Dispose();
            tray.Visible=false;tray.Dispose();badge?.Dispose();ui.AllowExit();ui.Close();ui.Dispose();
        }base.Dispose(disposing);
    }
}
internal static class Program {
    [STAThread] static int Main(string[] args){
#if STORAGE_TESTS
        try{if(args[0]=="tray"){PinDialog.PreviewTray();return 0;}
        if(args[0]=="focus"){PinDialog.CheckFocus();return 0;}
        if(args[0]=="cards"){
            var response=CardWindow.Call(new {op="scan"},new[]{new byte[0],new byte[0],new byte[0]});
            Console.WriteLine(response.result+" "+response.cards.Length+" failed="+response.failed);
            using(var form=new CardWindow())form.CheckViews();
            return response.failed?1:0;
        }
        if(args[0]=="views"){Dashboard.TestViews();return 0;}Agent.TestStorage(args[0],args.Length>1);return 0;}catch(Exception ex){Console.WriteLine(ex);return 1;}
#else
        if(args.Length==2&&args[0]=="--inspect"){
            try{using(var h=new Hardware())using(var p=new Piv())File.WriteAllLines(args[1],new[]{"PCSC "+h.Snapshot()}.Concat(p.List().Select(k=>k.Name+" "+Convert.ToBase64String(k.Blob))));return 0;}
            catch(Exception ex){File.WriteAllText(args[1],ex.ToString());return 1;}
        }
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using(var mutex=new System.Threading.Mutex(true,@"Local\YubiPivAgent.GUI",out first)){
            if(!first){Alert.ShowAlert(null,"YubiPivAgent","Приложение уже работает. Откройте его двойным щелчком по значку в трее.");return 0;}
            try{using(var agent=new Agent())Application.Run(agent);return 0;}
            catch(Exception ex){Alert.ShowAlert(null,"YubiPivAgent",ex.Message);return 1;}
        }
#endif
    }
}
