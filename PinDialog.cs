using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Threading.Tasks;
using System.Diagnostics;
using W=System.Windows;
using C=System.Windows.Controls;
using M=System.Windows.Media;
using static Dashboard;

internal sealed partial class PinDialog : ThemedForm {
    internal static bool TimedOut;
    internal static PipeClient Details;
    internal static string Client,Account;
    [DllImport("user32")] static extern bool SetWindowDisplayAffinity(IntPtr h,uint flags);
    [DllImport("kernel32")] static extern int WideCharToMultiByte(uint cp,uint flags,IntPtr wide,int chars,IntPtr bytes,int capacity,IntPtr def,IntPtr used);
    readonly C.PasswordBox password=new C.PasswordBox();
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    readonly C.Button activateInput=new C.Button();
    bool retry,inputReady;
    int focusRequest;
    bool Foreground=>Visible&&IsHandleCreated&&GetForegroundWindow()==Handle;
    void SuspendInput(){
        focusRequest++;
        inputReady=false;
        password.Clear();
        ok.IsEnabled=false;
        activateInput.Visibility=W.Visibility.Visible;
    }
    void CheckInputFocus(){
        if(Foreground&&password.IsKeyboardFocusWithin){
            inputReady=true;
            activateInput.Visibility=W.Visibility.Collapsed;
        }else if(!Foreground)SuspendInput();
    }
    void FocusInput(ElementHost host,bool requestActivation){
        if(!Visible||IsDisposed)return;
        // TopMost controls only stacking. Windows may refuse foreground activation.
        if(requestActivation&&!Foreground)SetForegroundWindow(Handle);
        if(!Foreground){SuspendInput();return;}
        host.Focus();
        password.Focus();
        CheckInputFocus();
    }
    void QueueFocus(ElementHost host,bool requestActivation){
        int request=++focusRequest;
        BeginInvoke(new Action(()=>{
            if(request==focusRequest&&!IsDisposed&&Visible)FocusInput(host,requestActivation);
        }));
    }
    void ConfigureInput(ElementHost host,C.Grid row){
        activateInput.Content=T("Окно неактивно. Нажмите здесь для ввода","Window inactive. Click here to type");
        activateInput.Template=Rounded;activateInput.Height=38;
        activateInput.FontSize=14;activateInput.FontWeight=W.FontWeights.SemiBold;
        activateInput.Cursor=W.Input.Cursors.Hand;
        activateInput.SetResourceReference(C.Control.BackgroundProperty,"Warning.Bg");
        activateInput.SetResourceReference(C.Control.ForegroundProperty,"Warning.Fg");
        activateInput.SetResourceReference(C.Control.BorderBrushProperty,"Warning.Fg");
        activateInput.Click+=delegate{FocusInput(host,true);};
        row.Children.Add(password);row.Children.Add(activateInput);
        password.GotKeyboardFocus+=delegate{CheckInputFocus();};
        Activated+=delegate{if(Visible&&!inputReady)QueueFocus(host,false);};
        Deactivate+=delegate{SuspendInput();};
    }
    readonly C.TextBlock warning=new C.TextBlock(),time=new C.TextBlock(),caller=new C.TextBlock();
    readonly C.ProgressBar bar=new C.ProgressBar{Height=4,BorderThickness=new W.Thickness(0)};
    readonly C.StackPanel body=new C.StackPanel{Margin=new W.Thickness(25,18,25,18)};
    readonly C.Button ok=new C.Button(),cancel=new C.Button();
    readonly Timer timer=new Timer{Interval=200};
    readonly Stopwatch age=new Stopwatch();
    readonly bool confirm,isFile;
    readonly int seconds;
    Action<IntPtr,uint> onPin;
    Exception failure;
    string passphrase;
    bool caps;
    static M.Brush Ink=>Dark?M.Brushes.WhiteSmoke:M.Brushes.DarkSlateGray;
    static M.Brush Highlight=>Dark?M.Brushes.Aquamarine:M.Brushes.Teal;
    C.TextBlock Label(string s,int size,bool title=false){
        var b=new C.TextBlock{Text=s,FontSize=size,Foreground=Ink,FontWeight=title?W.FontWeights.SemiBold:W.FontWeights.Normal,
            Margin=new W.Thickness(0,3,0,4),TextTrimming=W.TextTrimming.CharacterEllipsis,ToolTip=s};
        body.Children.Add(b);return b;
    }
    internal PinDialog(string key,bool file=false,FileEntry confirmation=null,Identity hardware=null,int tries=-1){
        TimedOut=false;confirm=confirmation!=null||hardware!=null;isFile=file;
        seconds=Math.Max(5,confirm?Pref.Timeout:Pref.PinTime);
        Text="YubiPivAgent";AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=MinimizeBox=false;StartPosition=FormStartPosition.CenterScreen;TopMost=true;
        ClientSize=LogicalSize(508,confirm?326:318);KeyPreview=true;
        var host=new ElementHost{Dock=DockStyle.Fill,Child=new C.Border{Child=body}};Controls.Add(host);
        if(confirm&&UiV21.SignatureDialog){SignatureView(key,confirmation,hardware);return;}
        Label(confirm?Dashboard.Local("SSH_signature_request"):Dashboard.Local("Unlock_key"),23,true);
        Label(key,17,true);
        if(confirm){
            Label((hardware?.Algorithm??"Ed25519")+"   ·   "+(hardware?.Source??KeyOptions.Modes[(int)confirmation.Mode]),14);
            var fingerprint=Settings.Fingerprint(hardware?.Blob??confirmation.Blob);
            var hash=Label(fingerprint,13);hash.FontFamily=new M.FontFamily("Consolas");hash.Cursor=W.Input.Cursors.Hand;
            hash.MouseLeftButtonUp+=delegate{try{Clipboard.SetText(fingerprint);}catch(ExternalException){}};
        }else{
            Label(file?Dashboard.Local("OpenSSH_passphrase"):Dashboard.Local("Smart_card_PIN"),14);
            if(tries>=0&&tries<=2)warning.Text=Dashboard.Local("PIN_attempts_left")+tries;
            var row=new C.Grid();
            password.MaxLength=file?1024:8;
            password.FontSize=19;password.Height=38;password.Padding=new W.Thickness(8,4,8,4);
            password.PasswordChanged+=delegate{using(var secretValue=password.SecurePassword)ok.IsEnabled=secretValue.Length>0;};
            ok.IsEnabled=false;
            W.Automation.AutomationProperties.SetName(password,file?Dashboard.Local("File_passphrase"):"PIN");
            ConfigureInput(host,row);body.Children.Add(row);
        }
        caller.Margin=new W.Thickness(0,7,0,4);caller.TextTrimming=W.TextTrimming.CharacterEllipsis;caller.FontSize=13;
        string client=Client;
        string app=client==null?"Pageant":client==""?"OpenSSH":System.IO.Path.GetFileName(client);
        if(confirm)app=ChannelLabel(client)+"\n"+ApplicationLabel(client);
        if(!confirm&&Account!=null)app+="   ·   "+Dashboard.Local("Client_claim_unverified")+Account;
        caller.Text=client==null&&!confirm&&Account==null?"":app;caller.ToolTip=client;body.Children.Add(caller);
        Design.Apply(body);Design.Focus(password);Design.Focus(ok);Design.Focus(cancel);
        warning.TextWrapping=W.TextWrapping.Wrap;time.TextWrapping=W.TextWrapping.Wrap;
        warning.FontSize=13;warning.MinHeight=20;body.Children.Add(warning);
        time.FontSize=13;time.Margin=new W.Thickness(0,3,0,6);body.Children.Add(time);bar.Maximum=seconds;body.Children.Add(bar);
        var actions=new C.StackPanel{Orientation=C.Orientation.Horizontal,HorizontalAlignment=W.HorizontalAlignment.Right,Margin=new W.Thickness(0,15,0,0)};
        cancel.Content=Dashboard.Local("Cancel_2");ok.Content=confirm?Dashboard.Local("Sign"):Dashboard.Local("Unlock");
        foreach(var b in new[]{cancel,ok}){
            b.FontSize=14;b.Height=39;b.MinWidth=115;b.Padding=new W.Thickness(16,3,16,3);b.Margin=new W.Thickness(8,0,0,0);
            b.Template=Dashboard.Rounded;actions.Children.Add(b);
        }
        body.Children.Add(actions);
        cancel.Click+=delegate{DialogResult=DialogResult.Cancel;};ok.Click+=delegate{Submit();};
        body.PreviewKeyDown+=(s,e)=>{
            if(e.Key==W.Input.Key.Escape){e.Handled=true;DialogResult=DialogResult.Cancel;}
            if(e.Key==W.Input.Key.Enter){e.Handled=true;if(confirm&&!ok.IsKeyboardFocused)DialogResult=DialogResult.Cancel;else Submit();}
        };

        timer.Tick+=delegate{Tick();};
        VisibleChanged+=async delegate{
            if(!Visible)return;
            if(Pref.Shield&&!SetWindowDisplayAffinity(Handle,17))SetWindowDisplayAffinity(Handle,1);
            Colors();age.Restart();Tick();timer.Start();
            if(confirm){host.Focus();BeginInvoke(new Action(()=>{if(!IsDisposed&&Visible)cancel.Focus();}));}
            else QueueFocus(host,true);
            if(retry)Design.Announce(warning,warning.Text,true);
            if(!retry&&!string.IsNullOrEmpty(client)){
                var valid=await Task.Run(()=>Publisher.Check(client));
                if(!IsDisposed&&!retry)caller.Text=app+"   ·   "+(valid?Dashboard.Local("EXE_signature_verified"):Dashboard.Local("EXE_publisher_unverified"));
            }
        };
    }
    internal void PrepareRetry(int left,int maximum,bool rejected){
        timer.Stop();age.Reset();password.Clear();ok.IsEnabled=false;failure=null;onPin=null;retry=true;TimedOut=false;
        ClientSize=LogicalSize(508,416);
        caller.TextWrapping=W.TextWrapping.Wrap;caller.ToolTip=null;
        caller.Text=rejected?Dashboard.Local("SSH_request_denied_No_signature_created_Reconnec"):"";
        password.BorderThickness=new W.Thickness(2);
        password.SetResourceReference(C.Control.BorderBrushProperty,"Error.Fg");
        string count=left<0?Dashboard.Local("Attempt_count_unavailable"):
            Dashboard.Local("Attempts_remaining")+left+(maximum>0?Dashboard.Local("of")+maximum:"")+".";
        warning.Text="⚠ "+Dashboard.Local("Incorrect_PIN_2")+count+" "+
            Dashboard.Local("No_automatic_retry_Enter_the_PIN_again")+
            (left==1?"\n"+Dashboard.Local("Last_attempt_Another_failure_locks_the_PIN_and_r"):"");
    }
    bool dark;
    void Colors(){
        dark=Dark;
        Design.Apply(body);
        foreach(W.UIElement item in body.Children)if(item is C.TextBlock t)t.Foreground=Design.Get("Text.Primary");
        ((C.Border)body.Parent).Background=body.Background=Design.Get("Bg.Card");
        warning.Foreground=Design.Get("Error.Fg");
        bar.Foreground=Design.Get("Accent");bar.Background=Design.Get("Border.Card");
        ok.Background=Design.Get("Accent");ok.Foreground=Design.Get("OnAccent");
        cancel.Background=body.Background;cancel.Foreground=Design.Get("Text.Primary");
        password.Background=Design.Get("Bg.Window");password.Foreground=password.CaretBrush=Design.Get("Text.Primary");
    }
    void Tick(){
        if(confirm&&UiV21.SignatureDialog){SignatureTick();return;}
        if(dark!=Dark)Colors();
        double left=seconds-age.Elapsed.TotalSeconds;
        if(left<=0){TimedOut=true;DialogResult=DialogResult.Cancel;return;}
        bar.Value=left;time.Text=Dashboard.Local("Auto_decline_in")+Math.Ceiling(left)+Dashboard.Local("s");
        if(!confirm&&inputReady&&!Foreground)SuspendInput();
        bool active=Control.IsKeyLocked(Keys.CapsLock);
        if(!confirm&&caps!=active&&(warning.Text==""||warning.Text=="Caps Lock")){warning.Text=active?"Caps Lock":"";caps=active;}
    }

    void Submit(){
        if(!confirm&&(!inputReady||!Foreground)){SuspendInput();return;}
        SubmitFocused();
    }
    void SubmitFocused(){
        if(!age.IsRunning||age.Elapsed.TotalSeconds>=seconds){TimedOut=true;DialogResult=DialogResult.Cancel;return;}
        if(!ok.IsEnabled)return;
        try{
            if(isFile)passphrase=password.Password;
            else if(!confirm)ReadPin();
            DialogResult=DialogResult.OK;
        }catch(ArgumentException ex){password.Clear();Design.Announce(warning,ex.Message,true);password.Focus();}
        catch(Exception ex){failure=ex;DialogResult=DialogResult.Cancel;}
    }
    internal string FilePassword(){
        if(ShowDialog()!=DialogResult.OK)throw new OperationCanceledException();
        password.Clear();return passphrase;
    }
    internal bool Prompt(Action<IntPtr,uint> login){
        onPin=login;TimedOut=false;var result=ShowDialog();timer.Stop();onPin=null;if(failure!=null)throw failure;return result==DialogResult.OK;
    }
    void ReadPin(){
        using(var pin=password.SecurePassword){
            password.Clear();
            var ptr=Marshal.SecureStringToGlobalAllocUnicode(pin);
            var bytes=Marshal.AllocHGlobal(32);
            try{
                int count=WideCharToMultiByte(65001,0,ptr,pin.Length,bytes,32,IntPtr.Zero,IntPtr.Zero);
                if(count<6||count>8)throw new ArgumentException(Dashboard.Local("PIN_must_contain_6_8_bytes"));
                onPin(bytes,(uint)count);
            }finally{
                Marshal.ZeroFreeGlobalAllocUnicode(ptr);
                for(int i=0;i<32;i++)Marshal.WriteByte(bytes,i,0);
                Marshal.FreeHGlobal(bytes);
            }
        }
    }
    protected override void Dispose(bool disposing){
        if(disposing){timer.Dispose();password.Clear();passphrase=null;}
        base.Dispose(disposing);
    }
}
internal static partial class Publisher {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct FileInfo {public int Size;[MarshalAs(UnmanagedType.LPWStr)]public string Path;public IntPtr Handle,Subject;}
    [StructLayout(LayoutKind.Sequential)]
    struct Data {public int Size;public IntPtr Policy,Sip;public int UI,Revocation,Choice;public IntPtr File;public int Action;public IntPtr State,Url;public int Flags,Context;public IntPtr Signature;}
    [DllImport("wintrust.dll",ExactSpelling=true)] static extern int WinVerifyTrust(IntPtr hwnd,ref Guid action,ref Data data);
    internal static bool Check(string path)=>!string.IsNullOrEmpty(VerifiedName(path));
    internal static string VerifiedName(string path){
        try{
            using(var handle=System.IO.File.Open(path,System.IO.FileMode.Open,System.IO.FileAccess.Read,System.IO.FileShare.Read)){
                var file=new FileInfo{Size=Marshal.SizeOf(typeof(FileInfo)),Path=path};
                var result=Trust(file,1,out var company);
                if(result==0)return company;
                if(result==unchecked((int)0x800B0100))return CatalogPublisher(path,handle);
                return result==unchecked((int)0x80096010)?"":null;
            }
        }catch(Exception){return null;}
    }
}
