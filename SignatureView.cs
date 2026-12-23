using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using W=System.Windows;
using C=System.Windows.Controls;
using A=System.Windows.Automation.AutomationProperties;
using static Dashboard;

internal sealed partial class PinDialog {
    internal static bool HasList,Unlisted;
    static string ChannelLabel(string path)=>T("Канал подключения · ","Connection channel · ")+(path==null?"Pageant":"Windows OpenSSH");
    static string ApplicationLabel(string path)=>T("Приложение · ","Application · ")+(string.IsNullOrEmpty(path)?T("неизвестно","unknown"):Path.GetFileName(path));
#if STORAGE_TESTS
    internal double SignatureOverflow=>((C.ScrollViewer)((C.DockPanel)shell.Child).Children[1]).ScrollableHeight;
#endif
    int spoken=-1;
    C.Border shell;
    void SignatureTick(){
        if(dark!=Dark){dark=Dark;Design.Apply(shell);}
        var remaining=(int)Math.Ceiling(seconds-age.Elapsed.TotalSeconds);
        if(remaining<=0){TimedOut=true;DialogResult=DialogResult.Cancel;return;}
        bar.Value=remaining;
        string text=string.Format(Dashboard.Local("If_unanswered_this_request_will_be_denied_in_0_s"),remaining);
        if(remaining!=spoken&&(remaining==seconds||remaining%10==0)){spoken=remaining;Design.Announce(time,text);}
        else time.Text=text;
    }
    void SignatureView(string name,FileEntry file,Identity token){
        dark=Dark;
        var details=Details;var path=Client;var pageant=path==null;
        var panel=new C.DockPanel{Margin=new W.Thickness(24,18,24,18)};
        shell=new C.Border{Child=panel};Design.Apply(shell);
        shell.SetResourceReference(C.Border.BackgroundProperty,"Bg.Card");
        var host=(ElementHost)Controls[0];host.Child=shell;
        var flow=new C.StackPanel{Margin=new W.Thickness(0,0,8,0)};
        C.TextBlock TextLine(string value,int size=14,bool title=false){
            var row=new C.TextBlock{FontSize=size,Text=value,FontWeight=title?W.FontWeights.SemiBold:W.FontWeights.Normal,
                TextWrapping=W.TextWrapping.Wrap,Margin=new W.Thickness(0,title?10:2,0,2)};
            row.SetResourceReference(C.TextBlock.ForegroundProperty,title?"Text.Primary":"Text.Secondary");
            A.SetName(row,value);flow.Children.Add(row);return row;
        }
        void Style(C.Button b,string label,int index){
            b.Content=label;b.Template=Rounded;b.Height=36;b.Padding=new W.Thickness(14,0,14,0);b.FontSize=14;b.TabIndex=index;
            b.Margin=new W.Thickness(8,0,0,0);Design.Focus(b);A.SetName(b,label);
        }
        void Emphasis(C.Button b,bool primary){
            b.SetResourceReference(C.Control.BackgroundProperty,primary?"Accent":"Bg.Card");
            b.SetResourceReference(C.Control.ForegroundProperty,primary?"OnAccent":"Text.Primary");
            b.SetResourceReference(C.Control.BorderBrushProperty,primary?"Accent":"Border.Control");
        }
        var footer=new C.StackPanel();
        time.FontSize=13;time.TextWrapping=W.TextWrapping.Wrap;time.SetResourceReference(C.TextBlock.ForegroundProperty,"Text.Secondary");
        time.Margin=new W.Thickness(0,10,0,6);footer.Children.Add(time);
        bar.Maximum=seconds;bar.Margin=new W.Thickness(0,0,0,14);bar.SetResourceReference(C.Control.ForegroundProperty,"Accent");
        bar.SetResourceReference(C.Control.BackgroundProperty,"Border.Card");footer.Children.Add(bar);
        var actions=new C.StackPanel{Orientation=C.Orientation.Horizontal,HorizontalAlignment=W.HorizontalAlignment.Right};
        Style(cancel,Dashboard.Local("Decline"),1);Style(ok,Dashboard.Local("Sign"),2);
        Emphasis(cancel,true);Emphasis(ok,false);
        actions.Children.Add(cancel);actions.Children.Add(ok);footer.Children.Add(actions);
        C.DockPanel.SetDock(footer,C.Dock.Bottom);panel.Children.Add(footer);
        var scroll=new C.ScrollViewer{Template=(C.ControlTemplate)shell.Resources["Scroll"],Content=flow,Focusable=false,
            VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=C.ScrollBarVisibility.Disabled};
        panel.Children.Add(scroll);
        TextLine(Dashboard.Local("Sign_SSH_login"),20,true);
        TextLine(name,16,true);
        TextLine((token?.Source??KeyOptions.Modes[(int)file.Mode])+"  ·  "+(token?.Algorithm??"Ed25519"));
        var hash=Settings.Fingerprint(token?.Blob??file.Blob);
        var fp=new C.TextBox{Text=hash,IsReadOnly=true,IsTabStop=false,BorderThickness=new W.Thickness(0),Background=System.Windows.Media.Brushes.Transparent,
            TextWrapping=W.TextWrapping.Wrap,FontSize=12.5,FontFamily=Design.Mono,VerticalContentAlignment=W.VerticalAlignment.Center};
        fp.SetResourceReference(C.Control.ForegroundProperty,"Text.Primary");
        flow.Children.Add(fp);
        TextLine(T("Источник запроса","Request source"),15,true);
        TextLine(ChannelLabel(path));
        TextLine(ApplicationLabel(path)+(details?.Pid>0&&!pageant?" · PID "+details.Pid:""));
        if(!string.IsNullOrEmpty(path))TextLine(path);
        var warning=new C.TextBlock{TextWrapping=W.TextWrapping.Wrap,FontSize=14};
        var strip=new C.Border{Child=warning,Padding=new W.Thickness(12,8,12,8),CornerRadius=new W.CornerRadius(4),Margin=new W.Thickness(0,4,0,4)};
        strip.SetResourceReference(C.Border.BackgroundProperty,"Warning.Bg");warning.SetResourceReference(C.TextBlock.ForegroundProperty,"Warning.Fg");flow.Children.Add(strip);
        void Warn(string message){warning.Text="⚠  "+message;A.SetName(warning,message);strip.Visibility=W.Visibility.Visible;}
        if(pageant)Warn(T("Через Pageant нельзя надёжно определить приложение. Подписывайте запрос, только если сами начали подключение.","Pageant cannot reliably identify the application. Sign only if you initiated the connection."));
        else if(Unlisted)Warn(T("Приложение вне списка разрешённых.","Application not on the allowlist."));
        else Warn(Dashboard.Local("EXE_publisher_has_not_been_verified"));

        var publisher=TextLine("");publisher.Visibility=pageant?W.Visibility.Collapsed:W.Visibility.Visible;
        cancel.Click+=delegate{DialogResult=DialogResult.Cancel;};
        ok.Click+=delegate{Submit();};
        shell.PreviewKeyDown+=(s,e)=>{
            if(e.Key==W.Input.Key.Escape){e.Handled=true;DialogResult=DialogResult.Cancel;}
            if(e.Key==W.Input.Key.Enter){e.Handled=true;if(cancel.IsKeyboardFocused)DialogResult=DialogResult.Cancel;}
        };
        timer.Tick+=delegate{SignatureTick();};
        bool resizePending=false;
        void ConstrainToScreen(){
            var area=Screen.FromControl(this).WorkingArea;
            Height=Math.Min(Height,area.Height-20);
            Top=Math.Max(area.Top+10,Math.Min(Top,area.Bottom-Height-10));
        }
        // ElementHost rounds WPF layout to device pixels. Check the final viewport
        // after wrapping and after the publisher check changes the warning.
        scroll.ScrollChanged+=delegate{
            if(resizePending||!Visible||scroll.ScrollableHeight<=0)return;
            resizePending=true;
            BeginInvoke(new Action(()=>{
                resizePending=false;
                if(IsDisposed||!Visible||scroll.ScrollableHeight<=0)return;
                int limit=Screen.FromControl(this).WorkingArea.Height-20;
                if(Height>=limit)return;
                int extra=LogicalSize(0,(int)Math.Ceiling(scroll.ScrollableHeight)+6).Height;
                Height=Math.Min(limit,Height+extra);
                ConstrainToScreen();
            }));
        };
        void Fit(){
            var width=panel.ActualWidth>0?panel.ActualWidth:518;
            flow.Measure(new W.Size(width,double.PositiveInfinity));
            footer.Measure(new W.Size(width,double.PositiveInfinity));
            int h=(int)Math.Ceiling(flow.DesiredSize.Height+footer.DesiredSize.Height)+52;
            ClientSize=LogicalSize(566,Math.Max(340,h));
            if(Visible)ConstrainToScreen();
        }
        Fit();
        Shown+=async delegate{
            if(Pref.Shield&&!SetWindowDisplayAffinity(Handle,17))SetWindowDisplayAffinity(Handle,1);
            ConstrainToScreen();
            age.Restart();SignatureTick();timer.Start();host.Focus();cancel.Focus();
            if(pageant){Fit();return;}
            #if STORAGE_TESTS
            await Task.Yield();
            var company=path==@"C:\Windows\System32\OpenSSH\ssh.exe"?"Microsoft Windows":"";
#else
            var company=details!=null?details.Company:string.IsNullOrEmpty(path)?null:await Task.Run(()=>Publisher.VerifiedName(path));
#endif
            if(IsDisposed||!Visible)return;
            bool outside=!HasList&&PipeClient.IsOutside(path);
            publisher.Text=company==null?Dashboard.Local("Cannot_verify_EXE_publisher"):
                company==""?Dashboard.Local("No_valid_EXE_signature"):
                company+Dashboard.Local("EXE_signature_verified_2");
            A.SetName(publisher,publisher.Text);
            if(Unlisted){
                Warn(T("Приложение вне списка разрешённых. Подписать только этот запрос?","This app is not on the allowlist. Sign this request only?"));
            }else if(outside||string.IsNullOrEmpty(company)){
                Warn((outside?Dashboard.Local("File_outside_the_Windows_folder"):"")+
                    Dashboard.Local("Check_the_source_before_signing"));
            }else{strip.Visibility=W.Visibility.Collapsed;Emphasis(ok,true);Emphasis(cancel,false);}
            Fit();
        };
    }
}
