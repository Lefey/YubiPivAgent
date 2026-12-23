using System;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Windows;
using System.Windows.Controls;
internal sealed partial class Dashboard {
    Action refreshChannels;
    void Connections(){
        string address=@"\\.\pipe\"+SavedPipe;
        var pg=Txt("",13,muted,true);var ssh=Txt("",13,muted,true);
        void Channel(System.Windows.Controls.TextBlock text,bool enabled,bool live){
            text.Text=live?Dashboard.Local("V21_Listening"):enabled?Dashboard.Local("V21_Error"):Dashboard.Local("V21_Off");
            text.Foreground=Design.Get(live?"Success.Fg":enabled?"Error.Fg":"Text.Secondary");
        }

        var name=Input(pipeDraft??SavedPipe);
        var apply=Button(Local("V21_Apply"),()=>{if(CommitDraft()){pipeDraft=null;Changed();}},true);
        void UpdateDraft(){apply.IsEnabled=PipeDirty;}
        UpdateDraft();
        name.TextChanged+=delegate{pipeDraft=name.Text;UpdateDraft();};
        name.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){name.Text=SavedPipe;e.Handled=true;}};
        var copy=Button(Dashboard.Local("V21_Copy_SSH_AUTH_SOCK"),()=>{
            Clipboard.SetText("$env:SSH_AUTH_SOCK='"+address.Replace("'","''")+"'");Status(Dashboard.Local("V21_Copied"));
        });
        var endpoint=new DockPanel();
        ssh.Margin=new Thickness(0,2,10,2);
        endpoint.Children.Add(ssh);
        endpoint.Children.Add(Txt(address,13,muted));
        Add(Stack(Row(Txt("Windows OpenSSH",15,fg,true),Switch(config.Pipe,v=>{config.Pipe=v;TransportsChanged?.Invoke();Changed();},"Windows OpenSSH")),
            endpoint,
            Txt(Local("V21_Pipe_name"),13,muted),Row(name,Line(apply,copy)),
            Txt(Dashboard.Local("V21_The_agent_sees_the_pipe_client_The_remote_server"),13,muted)));
        apply.Height=copy.Height=34;apply.Padding=new Thickness(10,0,10,0);copy.Padding=new Thickness(10,0,10,0);
        Add(Stack(Row(Txt("Pageant · PuTTY / MobaXterm",15,fg,true),Switch(config.Pageant,v=>{config.Pageant=v;TransportsChanged?.Invoke();Changed();},"Pageant")),pg,
            Txt(Dashboard.Local("V21_Pageant_does_not_identify_the_calling_applicatio"),13,muted)));
        var state=Txt("",13,muted,true);
        var hint=Txt("",13,muted);
        var warning=Card(Txt("",13,Design.Get("Warning.Fg")),10);
        warning.Background=Design.Get("Warning.Bg");
        int processId=0;
        var stop=Button(Local("V21_Stop_service"),()=>{
            int expected=processId;
            if(!Alert.ShowAlert(this,Local("V21_Stop_ssh_agent_service"),Local("V21_Other_clients_will_lose_access_to_the_system_age"),Local("V21_Stop")))return;
            using var svc=new ServiceController("ssh-agent");
            if(svc.Status!=ServiceControllerStatus.Running||expected!=ServiceProbe.ProcessId(svc)){Build();return;}
            try{
                using var process=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"sc.exe"),"stop ssh-agent"){Verb="runas",UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden});
                if(!process.WaitForExit(5000)||process.ExitCode!=0)throw new InvalidOperationException(Local("V21_Stop_not_confirmed"));
                svc.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(5));
                TransportsChanged?.Invoke();Build();
            }catch(System.ComponentModel.Win32Exception e) when(e.NativeErrorCode==1223){Build();}
        });
        stop.VerticalAlignment=VerticalAlignment.Center;
        Add(Row(Stack(Txt(Local("V21_Windows_service_ssh_agent"),15,fg,true),state,hint),stop));
        content.Children.Add(warning);
        DateTime next=DateTime.MinValue;bool last=false;
        refreshChannels=()=>{
            Channel(pg,config.Pageant,PageantActive);Channel(ssh,config.Pipe,PipeActive);
            if(last==PipeActive&&DateTime.UtcNow<next)return;
            last=PipeActive;next=DateTime.UtcNow.AddSeconds(3);
            bool running=false;processId=0;bool blocked=config.Pipe&&!PipeActive;
            state.Text=Local("V21_Unavailable");hint.Text=Local("ServiceHelp");
            try{
                using var svc=new ServiceController("ssh-agent");
                var status=svc.Status;running=status==ServiceControllerStatus.Running;
                if(running){
                    state.Text=Local("V21_Running");
                    processId=ServiceProbe.ProcessId(svc);
                    if(processId>0)state.Text+=" · PID "+processId;
                    if(PipeActive)hint.Text=Local("AgentListening");
                }else state.Text=status==ServiceControllerStatus.Stopped?Local("V21_Stopped_no_conflict"):status.ToString();
            }catch(Exception){}
            stop.Visibility=running?Visibility.Visible:Visibility.Collapsed;
            warning.Visibility=blocked?Visibility.Visible:Visibility.Collapsed;
            if(blocked){
                bool conflict=running&&processId>0&&ServiceProbe.PipeOwner(address)==processId;
                ((System.Windows.Controls.TextBlock)warning.Child).Text="⚠ "+(conflict?
                    string.Format(Local("V21_The_ssh_agent_service_PID_1_owns_0_OpenSSH_reque"),address,processId):
                    Local("V21_Pipe_unavailable_Owner_not_verified"));
            }
        };
        refreshChannels();
        Toggle(Dashboard.Local("V21_Automatic_recovery"),Pref.Retry,v=>Pref.Retry=v,Dashboard.Local("V21_Retry_unavailable_endpoints_every_20_seconds"));
    }
}
