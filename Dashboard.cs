using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Runtime.InteropServices;

internal static class Palette {
    internal static readonly Color Navy=Color.FromArgb(26,48,54), Ink=Color.FromArgb(30,49,54),
        Teal=Color.FromArgb(0,104,92), Muted=Color.FromArgb(76,98,101), Paper=Color.FromArgb(245,248,247);
    internal static Label Label(string text,int x,int y,int w,int h,float size,Color color){
        return new Label{Tag=color,Text=text,Left=x,Top=y,Width=w,Height=h,ForeColor=color,
            UseMnemonic=false,Font=new Font("Segoe UI",size,size>=15?FontStyle.Bold:FontStyle.Regular)};
    }
    internal static Button Button(string text,bool primary){
        var button=new ThemeButton{Tag=primary,Text=text,FlatStyle=FlatStyle.Flat,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowOnly,
            Height=36,Padding=new Padding(10,4,10,4),Cursor=Cursors.Hand,
            BackColor=primary?Teal:Color.White,ForeColor=primary?Color.White:Ink};
        button.FlatAppearance.BorderColor=primary?Teal:Color.FromArgb(195,208,206);
        return button;
    }
}
internal sealed partial class Dashboard : ThemedForm {
    [DllImport("wtsapi32")] static extern bool WTSRegisterSessionNotification(IntPtr h,int flags);
    [DllImport("wtsapi32")] static extern bool WTSUnRegisterSessionNotification(IntPtr h);
    internal event Action ShowKeys,Import,Edit,Remove,ManualLock,PreferencesChanged,TransportsChanged,Pause,Quit,Login;
    internal event Action<int> SystemLock;
    internal event Action<Identity,bool> KeyToggled;
    internal event Action<Identity> Revoke;
    internal Func<FileEntry,KeyDraft,bool> ChangeStorage;
    internal Identity Selected;
    internal bool PageantActive,PipeActive,Paused;
    internal string[] Devices=new string[0];
    internal Func<Identity,string> State;
    internal string Fault;
    readonly Settings config;
    readonly System.Windows.Forms.Integration.ElementHost host=new System.Windows.Forms.Integration.ElementHost{Dock=DockStyle.Fill};
    List<Identity> keys=new List<Identity>();
    bool exit;
    internal Dashboard(Settings settings){
        config=settings;Pref=settings.Options;
        Text="YubiPivAgent";AutoScaleMode=AutoScaleMode.None;ClientSize=LogicalSize(956,648);
        MinimumSize=LogicalSize(800,560);StartPosition=FormStartPosition.CenterScreen;
        DpiChanged+=delegate{BeginInvoke(new Action(()=>{MinimumSize=LogicalSize(800,560);if(editing==null)Build();}));};
        Controls.Add(host);Build();Shown+=delegate{Build();};ResizeEnd+=delegate{if(editing==null)Build();};
    }
    internal void Populate(IEnumerable<Identity> values,Settings settings,string selected=null){
        keys=values.ToList();
        if(UiV21.KeyStates){
            foreach(var k in keys.Where(x=>x.File==null))
                remembered[k.SelectionId]=new Identity{Name=k.Name,Source=k.Source,Blob=k.Blob.ToArray(),Algorithm=k.Algorithm};
            missing.Clear();
            // A successful scan includes the serial even when the last slot is empty.
            var present=new HashSet<string>(Devices.Select(d=>d.Split('·')).Where(parts=>parts.Length>1)
                .Select(parts=>"YubiKey "+parts[1].Trim()));
            foreach(var pair in remembered.ToArray()){
                if(keys.Any(x=>x.SelectionId==pair.Key))continue;
                if(present.Contains(Device(pair.Value)))remembered.Remove(pair.Key);
                else missing.Add(pair.Value);
            }
        }
        if(editing==null&&(page==0||page==4))Build();
    }
    internal void ThemeChanged(){if(config!=null)Build();}
    internal void Error(string message){Alert.ShowAlert(this,Dashboard.Local("V21_Error_2"),message);}
    internal void Error(Exception ex){Alert.ShowAlert(this,ex is PinFailure pin&&!pin.Blocked?Dashboard.Local("V21_Incorrect_YubiKey_PIN"):Dashboard.Local("V21_Error_2"),ex.Message);}
    internal void AllowExit(){exit=true;}
    protected override void OnFormClosing(FormClosingEventArgs e){
        if(!exit&&e.CloseReason==CloseReason.UserClosing){e.Cancel=true;if(!ResolveChanges())return;editing=null;Build();if(Pref.ExitOnClose)BeginInvoke(new Action(()=>Quit?.Invoke()));else Hide();}
        base.OnFormClosing(e);
    }
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);
        if(!WTSRegisterSessionNotification(Handle,0))throw new InvalidOperationException("WTS registration failed");
    }
    protected override void OnHandleDestroyed(EventArgs e){WTSUnRegisterSessionNotification(Handle);base.OnHandleDestroyed(e);}
    protected override void WndProc(ref Message m){
        long r=m.WParam.ToInt64();
        if(m.Msg==0x2b1&&(r==7||r==2||r==4||r==6))SystemLock?.Invoke((int)r);
        if(m.Msg==0x218&&r==4)SystemLock?.Invoke(8);
        if(m.Msg==0x16)SystemLock?.Invoke(6);
        base.WndProc(ref m);
    }
}
