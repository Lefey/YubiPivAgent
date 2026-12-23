using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using W=System.Windows;
using C=System.Windows.Controls;
using static Dashboard;

// Провайдер владеет операцией до возврата. После отмены результат никогда не выдаётся.
internal sealed class ProviderWait : ThemedForm {
    readonly Stopwatch clock=new Stopwatch();
    readonly int seconds=Math.Max(10,Pref.PinTime);
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=150};
    readonly C.TextBlock remaining=new C.TextBlock{FontSize=14,TextWrapping=W.TextWrapping.Wrap};
    readonly C.Button cancel=new C.Button{Template=Rounded,MinWidth=110,Height=36,HorizontalAlignment=W.HorizontalAlignment.Right};
    bool finished,cancelled,timeout;
    internal ProviderWait(string name,bool touch){
        Text="YubiPivAgent";FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;AutoScaleMode=AutoScaleMode.None;ControlBox=false;
        var stack=new C.StackPanel();var root=new C.Border{Padding=new W.Thickness(24),Child=stack};
        Design.Apply(root);root.SetResourceReference(C.Border.BackgroundProperty,"Bg.Card");
        var heading=touch?Dashboard.Local("Touch_your_YubiKey"):Dashboard.Local("Confirm_in_Windows_Hello");
        stack.Children.Add(new C.TextBlock{Text=heading,FontSize=20,FontWeight=W.FontWeights.SemiBold,TextWrapping=W.TextWrapping.Wrap});
        var info=touch?Dashboard.Local("Touch_the_gold_contact_on")+name:
            Dashboard.Local("For_key")+name+Dashboard.Local("If_the_window_is_hidden_check_the_taskbar");
        stack.Children.Add(new C.TextBlock{Text=info,FontSize=14,TextWrapping=W.TextWrapping.Wrap,Margin=new W.Thickness(0,14,0,8)});
        remaining.Margin=new W.Thickness(0,0,0,14);stack.Children.Add(remaining);
        cancel.Content=Dashboard.Local("Cancel_2");cancel.SetResourceReference(C.Control.BackgroundProperty,"Bg.Card");
        cancel.SetResourceReference(C.Control.ForegroundProperty,"Text.Primary");Design.Focus(cancel);
        cancel.Visibility=UiV21.WaitCancel?W.Visibility.Visible:W.Visibility.Collapsed;
        stack.Children.Add(cancel);cancel.Click+=delegate{Reject(false);};
        root.PreviewKeyDown+=(s,e)=>{if(e.Key==W.Input.Key.Escape)Reject(false);};
        var host=new ElementHost{Dock=DockStyle.Fill,Child=root};Controls.Add(host);
        void SizeFromContent(){
            root.Measure(new W.Size(460,double.PositiveInfinity));
            ClientSize=LogicalSize(460,(int)Math.Ceiling(root.DesiredSize.Height));
        }
        void Update(){
            if(!cancelled&&UiV21.WaitCancel){
                int n=seconds-(int)clock.Elapsed.TotalSeconds;
                if(n<=0)Reject(true);else remaining.Text=Dashboard.Local("Remaining")+n+Dashboard.Local("s_2");
            }
        }
        Update();SizeFromContent();
        timer.Tick+=delegate{Update();if(cancelled)SizeFromContent();};
        Shown+=delegate{clock.Start();timer.Start();host.Focus();cancel.Focus();};
        FormClosing+=(s,e)=>{if(!finished&&e.CloseReason==CloseReason.UserClosing){Reject(false);e.Cancel=true;}};
    }
    void Reject(bool expired){
        if(!UiV21.WaitCancel||cancelled)return;
        cancelled=true;timeout=expired;cancel.IsEnabled=false;
        remaining.Text=Dashboard.Local("Request_denied_Waiting_for_the_provider_to_finis");
    }
    void Finish(){
        if(clock.Elapsed.TotalSeconds>=seconds)Reject(true);
        finished=true;timer.Stop();DialogResult=DialogResult.OK;
    }
    internal static byte[] Hello(string name,Func<byte[]> work){
        using(var view=new ProviderWait(name,false)){
            Task<byte[]> pending=null;
            view.Shown+=async delegate{
                pending=Task.Run(work);
                try{await pending;}catch(Exception){/* Результат обрабатывается ниже. */}
                if(!view.IsDisposed)view.Finish();
            };
            view.ShowDialog();
            if(pending==null)throw new OperationCanceledException();
            if(view.cancelled||!view.finished){
                PinDialog.TimedOut=view.timeout;
                try{Vault.Clear(pending.GetAwaiter().GetResult());}catch(Exception){}
                throw new OperationCanceledException();
            }
            return pending.GetAwaiter().GetResult();
        }
    }
    // C_Sign выполняется на исходном потоке. Отдельный STA обслуживает только окно ожидания.
    internal static uint Touch(string name,Func<uint> sign){
        using(var ready=new ManualResetEventSlim())using(var done=new ManualResetEventSlim()){
            bool reject=true,expired=false,started=false;
            var thread=new Thread(()=>{
                try{
                    using(var view=new ProviderWait(name,true)){
                        view.Shown+=delegate{started=true;ready.Set();};
                        view.timer.Tick+=delegate{if(done.IsSet)view.Finish();};
                        view.ShowDialog();reject=view.cancelled||!view.finished;expired=view.timeout;
                    }
                }catch(Exception){reject=true;}finally{ready.Set();}
            }){IsBackground=true};
            thread.SetApartmentState(ApartmentState.STA);thread.Start();ready.Wait();
            if(!started)throw new OperationCanceledException();
            uint result;
            try{result=sign();}finally{done.Set();thread.Join();}
            if(reject){PinDialog.TimedOut=expired;throw new OperationCanceledException();}
            return result;
        }
    }
    protected override void Dispose(bool disposing){if(disposing)timer.Dispose();base.Dispose(disposing);}
}
