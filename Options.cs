using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

internal sealed partial class Dashboard {
    void Add(UIElement row)=>content.Children.Add(Card(row,13));
    void Section(string text){var title=Txt(text,16,fg,true);title.Margin=new Thickness(0,8,0,9);content.Children.Add(title);}
    void Changed(){PreferencesChanged?.Invoke();Build();if(UiV21.ApplySettings)Status(Dashboard.Local("V21_Applied"));}
    void Toggle(string name,bool value,Action<bool> set,string help){
        Add(Row(Explain(name,help),Switch(value,v=>{set(v);Changed();},name)));
    }
    StackPanel Explain(string name,string help){
        var description=Txt(help,13,muted);description.Margin=new Thickness(0,3,14,1);
        return Stack(Txt(name,14,fg,true),description);
    }
    void Choice(string label,string[] names,int index,Action<int> set,string help){
        var b=new ComboBox{ItemsSource=names,SelectedIndex=index,MinWidth=166,Padding=new Thickness(7,5,7,5),FontSize=14};
        b.SelectionChanged+=delegate{if(b.SelectedIndex>=0){set(b.SelectedIndex);Changed();}};
        Add(Row(Explain(label,help),b));
    }
    TextBox Input(string value){
        var field=new TextBox{Text=value??"",Background=bg,Foreground=fg,CaretBrush=fg,BorderBrush=edge,Padding=new Thickness(9,7,9,7),
            FontSize=14,Margin=new Thickness(0,5,0,4)};
        field.BorderThickness=new Thickness(0);field.GotKeyboardFocus+=delegate{field.BorderBrush=accent;field.BorderThickness=new Thickness(0,0,0,2);};field.LostKeyboardFocus+=delegate{field.BorderThickness=new Thickness(0);};return field;
    }
    void Number(string label,int current,int min,int max,Action<int> set,string help=null){
        var input=Input(current.ToString());input.Width=70;input.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){input.Text=current.ToString();e.Handled=true;}};
        Add(Row(Explain(label,help??Dashboard.Local("V21_Press_to_apply_Range")+min+"–"+max),Line(input,Button(UiV21.ApplySettings?Dashboard.Local("V21_Apply"):"✓",()=>{
            int v;if(!int.TryParse(input.Text,out v)||v<min||v>max)throw new ArgumentException(min+" … "+max);
            set(v);Changed();
        }))));
    }
    void Access(Identity k){
        var rule=Pref.For(k);
        var source=Txt(k.Source,13,muted);
        Add(Stack(Row(Stack(Txt(k.Name,17,fg,true),source),Button(Dashboard.Local("V21_Lock"),()=>{
            Revoke?.Invoke(k);
            if(k.File?.Mode==Storage.Session)Navigate(0);
            else Status(Dashboard.Local("V21_Key_locked"));
        },false,"LockClosed")),Txt(Settings.Fingerprint(k.Blob),13,muted)));
        if(k.File!=null){
            var duration=Txt(KeyOptions.Terms[(int)k.File.Until],13,muted);
            Add(Row(Stack(Txt(Dashboard.Local("V21_Storage_and_duration_2"),14,fg,true),duration),
                Button(Dashboard.Local("V21_Change"),()=>{
                    Selected=k;Edit?.Invoke();
                    var updated=keys.FirstOrDefault(x=>x.SelectionId==k.SelectionId);
                    if(updated==null){Navigate(0);return;}
                    editing=k=updated;source.Text=k.Source;duration.Text=KeyOptions.Terms[(int)k.File.Until];
                })));
        }
        var alias=Input(rule.Alias??k.Name);alias.MaxLength=100;
        var apps=Input(rule.Apps);apps.AcceptsReturn=true;apps.MinHeight=56;apps.TextWrapping=TextWrapping.Wrap;
        var pg=new CheckBox{FontSize=14,Content="Pageant",IsChecked=!rule.NoPageant,Foreground=fg,Margin=new Thickness(0,6,25,6)};
        var pipe=new CheckBox{FontSize=14,Content="Windows OpenSSH",IsChecked=!rule.NoPipe,Foreground=fg,Margin=new Thickness(0,6,0,6)};
        Func<string,bool,CheckBox> check=(name,value)=>new CheckBox{FontSize=14,Content=name,IsChecked=value,Foreground=fg,Margin=new Thickness(0,5,0,5)};
        var ask=check(Dashboard.Local("V21_Confirm_every_signature"),rule.Confirm);
        var remove=check(Dashboard.Local("V21_Lock_on_card_change"),rule.OnRemoval);
        var windows=check(Dashboard.Local("V21_Lock_with_Windows"),rule.OnLock);
        var sleep=check(Dashboard.Local("V21_Lock_on_sleep"),rule.OnSleep);
        Add(Stack(Txt(Dashboard.Local("V21_Display_name")),alias,Line(pg,pipe),ask,windows,sleep,remove));
        Add(Stack(Txt(Dashboard.Local("V21_Allowed_applications"),15,fg,true),
            Txt(Dashboard.Local("V21_One_absolute_EXE_path_per_line_Empty_allows_all_"),13,muted),apps));
        PinActions(Button(Dashboard.Local("V21_Cancel"),()=>Navigate(0)),Button(Dashboard.Local("V21_Save"),()=>{
            var paths=apps.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.Length>0).ToArray();
            if(paths.Any(x=>!System.Text.RegularExpressions.Regex.IsMatch(x,@"^[A-Za-z]:\\")||!x.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!File.Exists(x)))throw new ArgumentException(Dashboard.Local("V21_Check_EXE_paths"));
            var name=alias.Text.Trim();if(name.Any(char.IsControl))throw new ArgumentException("Invalid name");
            var updated=new Policy{Alias=name,Apps=string.Join("\n",paths.Select(Path.GetFullPath)),NoPageant=pg.IsChecked!=true,NoPipe=pipe.IsChecked!=true,
                Confirm=ask.IsChecked==true,OnRemoval=remove.IsChecked==true,OnLock=windows.IsChecked==true,OnSleep=sleep.IsChecked==true};
            Pref.Rules[k.SelectionId]=updated;
            try{config.Save();}catch{Pref.Rules[k.SelectionId]=rule;throw;}
            Audit.Add("Key",k.Name,"Updated");
            editing=null;PreferencesChanged?.Invoke();Navigate(0);
        },true));
    }
    const string Startup=@"Software\Microsoft\Windows\CurrentVersion\Run";
    void Options(){
        if(page==1){
            Choice(Dashboard.Local("V21_Theme"),new[]{Dashboard.Local("V21_System"),Dashboard.Local("V21_Light"),Dashboard.Local("V21_Dark")},Pref.Theme,i=>{Pref.Theme=i;ApplyTheme(Dark);},Dashboard.Local("V21_System_follows_the_Windows_app_theme"));
            Choice(Dashboard.Local("V21_Interface_language"),new[]{"Русский","English"},Pref.Language,i=>Pref.Language=i,Dashboard.Local("V21_Language_for_agent_menus_and_prompts"));
            int[] scales={85,90,100,110,125};
            Choice(Dashboard.Local("V21_Scale"),scales.Select(v=>v+"%").ToArray(),Array.IndexOf(scales,Pref.Scale),i=>Pref.Scale=scales[i],Dashboard.Local("V21_Adjusts_text_and_controls_in_the_main_window"));
            Toggle(Dashboard.Local("V21_Start_with_Windows"),Registry.GetValue(@"HKEY_CURRENT_USER\"+Startup,"YubiPivAgent",null)!=null,v=>{
                using(var reg=Registry.CurrentUser.CreateSubKey(Startup)){
                    if(v)reg.SetValue("YubiPivAgent","\""+System.Windows.Forms.Application.ExecutablePath+"\"");else reg.DeleteValue("YubiPivAgent",false);
                }
            },Dashboard.Local("V21_Starts_the_agent_when_you_sign_in"));
            Toggle(Dashboard.Local("V21_Start_minimized"),config.StartHidden,v=>config.StartHidden=v,Dashboard.Local("V21_Start_with_just_the_tray_icon"));
            Toggle(Dashboard.Local("V21_Close_to_tray"),!Pref.ExitOnClose,v=>Pref.ExitOnClose=!v,Dashboard.Local("V21_Keep_serving_SSH_clients_when_the_window_closes"));
            Toggle(Dashboard.Local("V21_Windows_notifications"),Pref.Notify,v=>Pref.Notify=v,Dashboard.Local("V21_Show_connection_and_signing_error_notifications"));
        }else if(page==2){
            Toggle(Dashboard.Local("V21_Windows_lock"),Pref.LockWindows,v=>Pref.LockWindows=v,Dashboard.Local("V21_Clear_cached_files_on_screen_lock_except_those_s"));
            Toggle(Dashboard.Local("V21_Sleep_2"),Pref.LockSleep,v=>Pref.LockSleep=v,Dashboard.Local("V21_Clear_cached_keys_before_sleep_except_those_set_"));
            Toggle(Dashboard.Local("V21_RDP_disconnect"),Pref.LockRdp,v=>Pref.LockRdp=v,Dashboard.Local("V21_Clear_cached_files_on_remote_desktop_disconnect_"));
            Toggle(Dashboard.Local("V21_Lock_all_on_card_changes"),Pref.Removal,v=>Pref.Removal=v,Dashboard.Local("V21_Lock_all_keys_when_a_card_is_inserted_or_removed"));
            Toggle(Dashboard.Local("V21_Screen_capture_protection_for_prompts"),Pref.Shield,v=>Pref.Shield=v,Dashboard.Local("V21_Ask_Windows_to_exclude_prompts_from_screen_captu"));
            Number(Dashboard.Local("V21_Idle_minutes_0_disables"),config.IdleMinutes,0,1440,v=>config.IdleMinutes=v,Dashboard.Local("V21_Lock_all_keys_after_this_period_without_signing"));
            Number(Dashboard.Local("V21_Confirmation_seconds"),Pref.Timeout,5,600,v=>Pref.Timeout=v,Dashboard.Local("V21_Decline_unanswered_signature_requests_after_this"));
            Number(Dashboard.Local("V21_PIN_and_password_seconds"),Pref.PinTime,10,600,v=>Pref.PinTime=v,Dashboard.Local("V21_Close_unanswered_PIN_and_password_prompts"));
            Number(Dashboard.Local("V21_Requests_per_minute_0_unlimited"),Pref.Limit,0,1000,v=>Pref.Limit=v,Dashboard.Local("V21_Limit_signing_requests_across_all_clients"));
            Add(Txt(Dashboard.Local("V21_Concurrent_signing_requests_are_rejected"),13,muted));
        }else if(page==3&&UiV21.Connections){Connections();}else if(page==3){
            Toggle("Pageant   ·   PuTTY / MobaXterm",config.Pageant,v=>{config.Pageant=v;TransportsChanged?.Invoke();},
                Dashboard.Local("V21_For_clients_configured_to_use_external_Pageant"));
            var name=Input(Pref.PipeName??"openssh-ssh-agent");
            var channel=Row(Explain("Windows OpenSSH",Dashboard.Local("V21_ssh_and_ssh_add_use_this_pipe_to_reach_YubiPivAg")),
                Switch(config.Pipe,v=>{config.Pipe=v;TransportsChanged?.Invoke();Changed();},"Windows OpenSSH"));
            Add(Stack(channel,Txt(Dashboard.Local("V21_Pipe_name"),13,muted),name,
                Txt(Dashboard.Local("V21_The_default_is_openssh_ssh_agent_For_custom_name"),13,muted)));
            PinActions(Button(Dashboard.Local("V21_Copy_SSH_AUTH_SOCK"),()=>{
                Clipboard.SetText(@"$env:SSH_AUTH_SOCK='\\.\pipe\"+(Pref.PipeName??"openssh-ssh-agent")+"'");
                Status(Dashboard.Local("V21_Saved_pipe_command_copied"));
            }),Button(Dashboard.Local("V21_Save_pipe"),()=>{
                if(!System.Text.RegularExpressions.Regex.IsMatch(name.Text,@"\A[\w.-]{1,90}\z"))throw new ArgumentException(Dashboard.Local("V21_Use_a_pipe_name_without_spaces_or_a_prefix"));
                Pref.PipeName=name.Text;TransportsChanged?.Invoke();Changed();
            },true));
            string svc;try{using(var service=new System.ServiceProcess.ServiceController("ssh-agent")){
                var state=service.Status;
                svc=state==System.ServiceProcess.ServiceControllerStatus.Running?Dashboard.Local("V21_Running_2"):
                    state==System.ServiceProcess.ServiceControllerStatus.Stopped?Dashboard.Local("V21_Stopped"):state.ToString();
            }}catch{svc=Dashboard.Local("V21_Unavailable");}
            Add(Row(Explain(Dashboard.Local("V21_Windows_system_service_ssh_agent"),
                Dashboard.Local("V21_This_separate_OpenSSH_service_may_occupy_the_def")),Txt(svc,14,accent,true)));
            Toggle(Dashboard.Local("V21_Automatically_restore_endpoints"),Pref.Retry,v=>Pref.Retry=v,
                Dashboard.Local("V21_Retry_unavailable_endpoints_every_20_seconds_2"));
        }else if(page==4){
            Toggle(Dashboard.Local("V21_Detect_insertion"),Pref.Detect,v=>Pref.Detect=v,Dashboard.Local("V21_Discover_PIV_keys_when_a_card_is_inserted"));
            Toggle(Dashboard.Local("V21_Ask_for_PIN_on_insertion"),Pref.AutoLogin,v=>Pref.AutoLogin=v,Dashboard.Local("V21_Open_a_PIV_session_on_insertion_before_the_first"));
            string Serial(string device)=>device.Split('·').ElementAtOrDefault(1)?.Trim();
            var available=Devices.Concat(keys.Where(k=>k.File==null&&Device(k).StartsWith("YubiKey ")).Select(k=>"YubiKey · "+Device(k).Substring(8))).GroupBy(Serial).Select(g=>g.First()).ToArray();
            var device=available.FirstOrDefault(x=>Serial(x)==SelectedSerial)??available.FirstOrDefault();
            SelectedSerial=device==null?null:Serial(device);
            var chooser=new ComboBox{ItemsSource=available,SelectedItem=device,MinHeight=36,FontSize=14,Margin=new Thickness(0,0,8,0)};
            chooser.SelectionChanged+=delegate{if(chooser.SelectedItem is string item){SelectedSerial=Serial(item);Build();}};
            Add(Row(device==null?(UIElement)Txt(Local("V21_No_devices")):chooser,Line(
                Button(Local("V21_Refresh"),()=>ShowKeys?.Invoke()),Button(T("Управление PIV","Manage PIV"),()=>ManagePiv?.Invoke(),true))));
            var current=keys.Where(x=>x.File==null&&Device(x)=="YubiKey "+SelectedSerial).ToArray();
            if(device!=null&&current.Length==0)Add(Txt(Local("No_PIV_certificates_available_for_SSH")));
            foreach(var k in current)Add(Row(Stack(Txt(k.Name,15,fg,true),Txt(k.Source+"   ·   "+k.Algorithm+"\n"+Local("SlotPolicy")+(string.IsNullOrWhiteSpace(k.Meta)?Local("PolicyMissing"):k.Meta),13,muted)),Button("PIN",()=>{Selected=k;Login?.Invoke();})));
            var dll=Input(Pref.Dll??Piv.DefaultDll);dll.IsReadOnly=true;dll.ToolTip=dll.Text;
            var browse=Button(Local("BrowseDll"),()=>{
                using var dialog=new System.Windows.Forms.OpenFileDialog{
                    Title=Local("BrowseDll"),Filter="Yubico PKCS#11 (libykcs11.dll)|libykcs11.dll",
                    FileName="libykcs11.dll",InitialDirectory=Path.GetDirectoryName(dll.Text),
                    CheckFileExists=true,CheckPathExists=true,Multiselect=false,RestoreDirectory=true};
                if(dialog.ShowDialog(this)!=System.Windows.Forms.DialogResult.OK)return;
                dll.Text=Path.GetFullPath(dialog.FileName);dll.ToolTip=dll.Text;dll.ScrollToEnd();
            },false,"FolderOpen");
            dll.TextChanged+=delegate{dll.ToolTip=dll.Text;};
            const string releases="https://developers.yubico.com/yubico-piv-tool/Releases/";
            var download=new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run(
                T("Скачать Yubico PIV Tool","Download Yubico PIV Tool"))){Foreground=accent,ToolTip=releases};
            download.Click+=delegate{
                try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(releases){UseShellExecute=true});}
                catch(Exception ex){Error(ex.Message);}
            };
            var link=new TextBlock(download){FontSize=13,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(10,2,0,0)};
            Add(Stack(Row(Explain("Yubico PKCS#11 · x64",Dashboard.Local("V21_Path_to_libykcs11_dll_Changes_take_effect_after_")),link),Row(dll,Line(browse,Button(Dashboard.Local("V21_Apply"),()=>{
                var path=Path.GetFullPath(dll.Text);
                if(!string.Equals(Path.GetFileName(path),"libykcs11.dll",StringComparison.OrdinalIgnoreCase)||!File.Exists(path)||!path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)+"\\",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Program Files · libykcs11.dll");
                Pref.Dll=path;Changed();Status(Dashboard.Local("V21_Path_verified_Restart_the_agent"));
            },true)))));
            dll.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape){dll.Text=Pref.Dll??Piv.DefaultDll;e.Handled=true;}};
        }else LogView();
    }
}
