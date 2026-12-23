#if STORAGE_TESTS
using System;
using System.IO;
using System.Linq;
using System.Text;
internal sealed partial class Dashboard {
    static void ModelChecks(Dashboard ui,FileEntry file){
        foreach(var mode in new[]{"ok","attention","error","pause","locked"})
        foreach(var theme in new[]{"light","dark"})
        foreach(var size in new[]{16,20,24,32}){
            using var icon=AppIcons.Load("Tray-"+mode+"-"+theme+".ico",size);
            if(icon.Width!=size||icon.Height!=size)throw new Exception("Tray frame");
        }
        Console.WriteLine("40 tray icon frames OK");
        PinDialog.CheckRetry();
        var signed=Publisher.VerifiedName(Path.Combine(Environment.SystemDirectory,"OpenSSH","ssh.exe"));
        Console.WriteLine("System ssh.exe publisher: "+(signed==null?"unavailable":signed==""?"unsigned":signed));
        Console.WriteLine("Installed SSH publisher: "+Publisher.VerifiedName(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"OpenSSH","ssh.exe")));
        int count=0;
        var settings=new Preferences();
        var key=new KeyDraft(file.Identity,new Policy());
        bool? Pick(int n)=>n%3==0?(bool?)null:n%3==1;
        foreach(Lifetime term in Enum.GetValues(typeof(Lifetime)))
        foreach(Storage mode in Enum.GetValues(typeof(Storage)))
        for(int mask=0;mask<128;mask++)
        for(int n=0;n<27;n++){
            key.Mode=mode;key.Term=term;
            settings.LockWindows=(mask&1)>0;settings.LockSleep=(mask&2)>0;settings.Removal=(mask&4)>0;
            var p=key.Rule;p.WindowsOverride=Pick(n);p.SleepOverride=Pick(n/3);p.RemovalOverride=Pick(n/9);
            p.NoPageant=(mask&8)>0;p.NoPipe=(mask&16)>0;p.Apps=(mask&32)>0?"app":"";p.Confirm=(mask&64)>0;
            var e=EffectiveKeyPolicy.Compute(key,settings,null);
            bool Expected(bool? v,bool g)=>v.HasValue?v.Value:term!=Lifetime.Exit&&g;
            if(e.Windows!=Expected(p.WindowsOverride,settings.LockWindows)||e.Sleep!=Expected(p.SleepOverride,settings.LockSleep)||
                e.Removal!=(term==Lifetime.Removal||(p.RemovalOverride??settings.Removal))||e.Pageant!=((mask&40)==0)||e.Pipe==p.NoPipe||
                e.Confirm!=(p.Confirm||mode!=Storage.Hello&&term==Lifetime.Once))throw new Exception("Policy");
            var piv=EffectiveKeyPolicy.Compute(key,settings,ui.keys[0]);
            if(!piv.Windows||!piv.Sleep||!piv.Removal||piv.Confirm!=p.Confirm)throw new Exception("PIV policy");
            count++;
        }
        var changed=new KeyDraft(file.Identity,new Policy{OnLock=true,OnRemoval=true});
        var initial=new KeyDraft(file.Identity,new Policy{OnLock=true,OnRemoval=true});
        if(changed.Changes(initial)!=0||changed.Rule.WindowsOverride!=true||changed.Rule.RemovalOverride!=true)throw new Exception("Legacy lock policy");
        changed.Rule.WindowsOverride=false;changed.Rule.Alias="renamed";changed.Term=Lifetime.Exit;
        if(changed.Changes(initial)!=3||initial.Rule.Alias=="renamed")throw new Exception("Draft isolation");
        if(PipeClient.IsOutside(Path.Combine(Environment.SystemDirectory,"ssh.exe"))||!PipeClient.IsOutside(Path.Combine(Environment.SystemDirectory+"-other","ssh.exe")))throw new Exception("System folder");
        var prior=Audit.Rows.ToArray();
        var markers=new[]{"demo-pin-marker","demo-pass-marker","demo-payload-marker","demo-signature-marker"};
        foreach(var marker in markers)Audit.Add("SSH","=demo;\"x\"",Audit.Failure(new Exception(marker)),"OpenSSH","demo.exe");
        for(int i=0;i<155;i++)Audit.Add("SSH","demo","Timeout","Pageant");
        ui.group=2;ui.filter="demo";if(ui.Matching().Length!=155)throw new Exception("Log filter");
        ui.group=0;ui.filter="";
        using var buffer=new MemoryStream();WriteCsv(buffer,ui.Headings,ui.Matching());
        var bytes=buffer.ToArray();var text=Encoding.UTF8.GetString(bytes);
        if(!bytes.Take(3).SequenceEqual(new byte[]{239,187,191})||!text.Contains("\"'=demo;\"\"x\"\"\"")||
            !text.Contains(";\"Timeout\"")||markers.Any(x=>text.Contains(x)||Audit.Rows.Any(r=>r.Contains(x))))throw new Exception("CSV");
        var beforeDismiss=ui.Matching().Length;var latest=LatestFailure();var visible=Describe(latest);
        DismissFailure(latest);
        if(LatestFailure()!=null||!visible.SequenceEqual(Describe(Audit.Rows[0]))||ui.Matching().Length!=beforeDismiss)throw new Exception("Dismissal");
        var saved=Audit.Rows.Select(x=>new string(x.ToCharArray())).ToArray();
        Audit.Rows.Clear();Audit.Rows.AddRange(saved);
        if(LatestFailure()!=null)throw new Exception("Restored notification");
        Audit.Rows.Insert(0,latest);
        if(LatestFailure()!=latest)throw new Exception("Next failure");
        Console.WriteLine("Dismiss, reload and identical next failure OK");
        Audit.Rows.Clear();Audit.Rows.AddRange(prior);
        Console.WriteLine(count+" policy cases, PIV, 150+ events, CSV OK");
    }
}
internal sealed partial class PinDialog {
    internal static void PreviewTray(){
        using var menu=new System.Windows.Forms.ContextMenuStrip();
        PrepareMenu(menu);
        menu.Items.Add("OpenSSH · слушает     Pageant · слушает");
        menu.Items.Add("YubiKey 9A   ·   Нужен PIN");
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Заблокировать все ключи");
        menu.Items.Add("Настройки");
        menu.Items.Add("Выход");
        StyleTrayItems(menu);
        menu.Size=menu.GetPreferredSize(System.Drawing.Size.Empty);
        using(var image=new System.Drawing.Bitmap(menu.Width,menu.Height)){
            menu.DrawToBitmap(image,menu.ClientRectangle);
            image.Save("obj/tray-preview.png");
        }
    }
    internal static void CheckFocus(){
        PreviewTray();
        using var other=new System.Windows.Forms.Form{Opacity=0,ShowInTaskbar=false};
        using var form=new PinDialog("Demo"){Opacity=0,ShowInTaskbar=false};
        void Pump(){
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            while(elapsed.ElapsedMilliseconds<250){System.Windows.Forms.Application.DoEvents();System.Threading.Thread.Sleep(10);}
        }
        other.Show();form.Show();Pump();
        Console.WriteLine("Initial foreground="+form.Foreground+" ready="+form.inputReady);
        if(!form.Foreground){form.Activate();Pump();}
        if(!form.inputReady||!form.password.IsKeyboardFocusWithin||!form.Foreground)throw new Exception("No password focus");
        form.password.Password=new string('x',4);
        other.Activate();Pump();
        using var buffer=form.password.SecurePassword;
        if(form.inputReady||form.Foreground||buffer.Length!=0||form.ok.IsEnabled)throw new Exception("Deactivation guard");
        form.Activate();Pump();
        if(!form.Foreground||!form.inputReady||!form.password.IsKeyboardFocusWithin)throw new Exception("No refocus");
        Console.WriteLine("Focus, loss, reactivation OK");
    }
    internal static void CheckRetry(){
        using var form=new PinDialog("Demo");
        int calls=0;
        form.onPin=(ptr,n)=>{calls++;throw new PinFailure(false);};
        form.age.Restart();
        form.password.Password=new string('x',6);
        form.Submit();
        if(calls!=0||form.ok.IsEnabled)throw new Exception("Inactive PIN submitted");
        form.password.Password=new string('x',6);
        form.SubmitFocused();
        if(calls!=1)throw new Exception("Test callback");
        form.PrepareRetry(2,3,true);form.age.Restart();
        form.onPin=(ptr,n)=>calls++;
        form.SubmitFocused();
        using var cleared=form.password.SecurePassword;
        if(calls!=1||form.ok.IsEnabled||cleared.Length!=0)throw new Exception("Unexpected retry");
        Console.WriteLine("PIN retry guard OK");
    }
}
#endif
