using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

internal sealed partial class Dashboard {
    string filter="";
    int lastAudit;
    StackPanel logTop;
    string[] Headings=>new[]{Dashboard.Local("LogTime"),Dashboard.Local("Event"),Dashboard.Local("Key"),Dashboard.Local("LogClient"),Dashboard.Local("Result")};
    static string[] Describe(string line){
        string[] fields=line.Split('\t');
        string Part(int i)=>i<fields.Length&&fields[i].Length>0?fields[i]:"—";
        string kind=Part(1),result=Part(3);
        string what=kind switch{
            "SSH"=>Dashboard.Local("SSH_signature"),"PIN"=>Dashboard.Local("PIN_entry"),
            "Agent"=>Dashboard.Local("Agent"),"PIV"=>Dashboard.Local("Smart_card"),
            "Lock"=>Dashboard.Local("Lock"),"Key"=>Dashboard.Local("Key_access"),_=>kind};
        string why=result switch{
            "OK"=>kind=="PIN"?Dashboard.Local("PIN_accepted"):Dashboard.Local("Signature_created"),
            "Cancelled"=>Dashboard.Local("Cancelled"),"Error"=>Dashboard.Local("Operation_failed"),
            "Incorrect"=>Dashboard.Local("Incorrect_PIN"),"Blocked"=>Dashboard.Local("PIN_locked"),
            "Timeout"=>Dashboard.Local("Timed_out"),"SessionChanged"=>Dashboard.Local("Session_changed"),
            "Limit"=>Dashboard.Local("Request_limit_exceeded"),
            "Missing"=>Dashboard.Local("Key_unavailable"),"Unsupported"=>Dashboard.Local("Invalid_signature_flags"),
            "Restricted"=>Dashboard.Local("Channel_or_app_denied"),
            "Disabled"=>Dashboard.Local("Key_disabled"),"Enabled"=>Dashboard.Local("Key_enabled"),
            "Device change"=>Dashboard.Local("Card_configuration_changed"),
            "Session"=>Dashboard.Local("Session_changed_2"),"ScreenLock"=>Dashboard.Local("Screen_locked"),
            "Sleep"=>Dashboard.Local("Entering_sleep"),"RDP"=>Dashboard.Local("RDP_disconnected"),
            "Disconnect"=>Dashboard.Local("Disconnected"),"Logoff"=>Dashboard.Local("Signed_out"),
            "Manual"=>Dashboard.Local("User_request"),"Idle"=>Dashboard.Local("Idle_timeout"),
            "Paused"=>Dashboard.Local("Paused"),"Resumed"=>Dashboard.Local("Resumed"),
            "Started"=>Dashboard.Local("Started"),"Attached"=>Dashboard.Local("Card_connected"),
            "Detached"=>Dashboard.Local("Card_removed"),"Deleted"=>Dashboard.Local("Deleted_from_agent"),
            "Updated"=>Dashboard.Local("Settings_saved"),"Imported"=>Dashboard.Local("Key_imported"),_=>result};
        if(result.StartsWith("Incorrect:",StringComparison.Ordinal)&&int.TryParse(result.Substring(10),out int left))
            why=Dashboard.Local("Incorrect_PIN_remaining")+left;
        return new[]{Part(0),what,Part(2),Part(4)+(Part(5)=="—"?"":"\n"+Part(5)),why};
    }
    static string ClientLabel(string value,out string detail){
        var parts=value.Split('\n');detail="";
        if(parts.Length==1)return value=="Pageant"?"Pageant · "+Local("V21_Unknown_application"):value;
        if(parts[0]=="Pageant")return "Pageant · "+Local("V21_Unknown_application");
        var segments=parts[1].Split(new[]{" · "},StringSplitOptions.None);
        string path=segments[0].StartsWith("PID ")&&segments.Length>1?segments[1]:segments[0];
        int cut=path.LastIndexOf('\\');
        if(cut<=0)return path+" · "+parts[0];
        detail=path.Substring(path.LastIndexOf('\\',cut-1)+1);
        return path.Substring(cut+1)+" · "+parts[0];
    }
    UIElement EventLine(string[] cells,EventCode? code=null){
        bool header=!code.HasValue;
        var grid=new Grid();
        double[] widths={1.28,.92,.99,1.47,1.55};
        for(int i=0;i<5;i++){
            grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(widths[i],GridUnitType.Star)});
            string value=cells[i];
            var color=header||i==0?muted:fg;
            FrameworkElement cell;
            if(!header&&i==4){
                var tone=code switch{
                    EventCode.Signed or EventCode.Unlocked=>"Success.Fg",
                    EventCode.WrongPin or EventCode.PinBlocked or EventCode.Error=>"Error.Fg",
                    EventCode.Timeout or EventCode.Restricted=>"Warning.Fg",_=>"Text.Secondary"};
                var symbol=code switch{
                    EventCode.Timeout=>"Clock",EventCode.Denied or EventCode.Restricted=>"Prohibited",
                    EventCode.Error or EventCode.WrongPin or EventCode.PinBlocked=>"Dismiss",
                    EventCode.Locked=>"LockClosed",EventCode.Paused=>"Pause",_=>"Checkmark"};
                var brush=Design.Get(tone);var icon=Glyph(symbol,brush,15);icon.Width=15;icon.Margin=new Thickness(0,0,5,0);
                var result=new DockPanel();result.Children.Add(icon);result.Children.Add(Txt(value,13,brush,true));cell=result;
            }else if(!header&&i==3){
                string title=ClientLabel(value,out var path);
                var label=Txt(title,13);label.MaxHeight=40;label.TextTrimming=TextTrimming.CharacterEllipsis;
                var sub=Txt(path,12,muted);sub.TextWrapping=TextWrapping.NoWrap;sub.TextTrimming=TextTrimming.CharacterEllipsis;
                cell=Stack(label,path.Length==0?null:sub);cell.ToolTip=value;
                System.Windows.Automation.AutomationProperties.SetName(cell,value);
            }else{
                var label=Txt(value,header||i==0?12:13,color,header);
                if(!header&&i==2){label.MaxHeight=42;label.TextTrimming=TextTrimming.CharacterEllipsis;label.ToolTip=value;}
                cell=label;
            }
            cell.VerticalAlignment=VerticalAlignment.Center;cell.Margin=new Thickness(header&&i==4?27:7,4,6,4);
            Grid.SetColumn(cell,i);grid.Children.Add(cell);
        }
        return new Border{Child=grid,Background=header?Design.Get("Disabled.Bg"):paper,BorderBrush=edge,
            MinHeight=header?35:44,BorderThickness=new Thickness(1,header?1:0,1,1),
            CornerRadius=header?new CornerRadius(8,8,0,0):new CornerRadius(0)};
    }
    WrapPanel filters;
    StackPanel lastFailure,logActions;
    Border logHeader;
    int period,group,limit=150;
    string focusEvent;
    System.Windows.Controls.TextBlock total;
    string[] categories=>new[]{Dashboard.Local("V21_All"),Dashboard.Local("V21_Errors"),Dashboard.Local("V21_Timeout"),Dashboard.Local("V21_Wrong_PIN"),Dashboard.Local("V21_Denied"),Dashboard.Local("V21_Restricted")};
    string[] Scope(){
        string cutoff=period==0?"":(period==1?DateTime.Today:DateTime.Now.AddDays(-new[]{0,1,7,30,90,1}[period])).ToString("yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture);
        return Audit.Rows.Where(r=>string.CompareOrdinal(r,cutoff)>=0&&(focusEvent==null||ReferenceEquals(focusEvent,r))&&
            (filter==""||string.Join(" ",Describe(r)).IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0)).ToArray();
    }
    string[] Matching()=>Scope().Where(r=>group==0||Group(Code(r))==group).ToArray();
    void ResetLog(){period=group=0;limit=150;filter="";focusEvent=null;Build();}
    void RefreshEvents(){
        lastAudit=Audit.Revision;content.Children.Clear();
        var scope=Scope();var rows=scope.Where(r=>group==0||Group(Code(r))==group).ToArray();
        if(filters.Children.Count>1)filters.Children.RemoveRange(1,filters.Children.Count-1);
        var names=categories;
        for(int i=0;i<names.Length&&UiV21.ActivityFilters;i++){
            int index=i;
            int n=i==0?scope.Length:scope.Count(r=>Group(Code(r))==index);
            var chip=Button(names[i]+(i>0&&n>0?" · "+n:""),()=>{group=index;limit=150;RefreshEvents();lastScroll?.ScrollToTop();},group==i);
            chip.SetResourceReference(System.Windows.Controls.Control.TemplateProperty,"LogChip");
            if(group!=i){chip.Background=bg;chip.BorderBrush=Design.Get("Border.Control");}
            chip.Padding=new Thickness(11,1,11,1);chip.Margin=new Thickness(0,2,7,5);chip.MinHeight=30;
            chip.Content=Txt((string)System.Windows.Automation.AutomationProperties.GetName(chip),13,group==i?Design.Get("OnAccent"):fg,group==i);
            filters.Children.Add(chip);
        }
        lastFailure.Children.Clear();
        var failed=LatestFailure();
        if(focusEvent!=null)lastFailure.Children.Add(Button(Local("V21_Reset_filters"),ResetLog));
        else if(failed!=null){
            var v=Describe(failed);var ink=Design.Get("Warning.Fg");
            var show=Button(Local("V21_Show"),()=>{period=group=0;filter="";focusEvent=failed;Build();lastScroll?.ScrollToTop();});
            show.Background=System.Windows.Media.Brushes.Transparent;show.BorderBrush=ink;show.Content=Txt(Local("V21_Show"),13,ink,true);
            var close=Button(Local("DismissFailure"),()=>{DismissFailure(failed);RefreshEvents();});
            close.Content=Glyph("Dismiss",ink,17);((System.Windows.Controls.TextBlock)close.Content).Margin=new Thickness(0);
            close.Width=32;close.Padding=new Thickness(0);close.ToolTip=Local("DismissFailure");
            close.Background=close.BorderBrush=System.Windows.Media.Brushes.Transparent;
            var text=Txt("",13,ink);text.MaxHeight=56;text.TextTrimming=TextTrimming.CharacterEllipsis;
            string time=v[0].StartsWith(DateTime.Today.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture))?v[0].Substring(10).Trim():v[0];
            text.Inlines.Add(new System.Windows.Documents.Run(Local("V21_Last_failed_connection")+time+". "){FontWeight=FontWeights.SemiBold});
            text.Inlines.Add(new System.Windows.Documents.Run(v[2]+" · "+ClientLabel(v[3],out _)+" — "+v[4]));
            text.ToolTip=string.Join("\n",v);
            var message=new DockPanel();message.Children.Add(Glyph("Prohibited",ink,18));message.Children.Add(text);
            var banner=Card(Row(message,Line(show,close)),9);banner.Background=Design.Get("Warning.Bg");banner.BorderThickness=new Thickness(0);
            lastFailure.Children.Add(banner);
        }
        foreach(var raw in rows.Take(limit))content.Children.Add(EventLine(Describe(raw),Code(raw)));
        if(rows.Length==0)Add(Row(Txt(Dashboard.Local("V21_No_matches")),Button(Dashboard.Local("V21_Reset_filters"),ResetLog)));
        if(rows.Length>limit)content.Children.Add(Button(Dashboard.Local("V21_Show_more"),()=>{limit+=150;RefreshEvents();}));
        total.Text=string.Format(Local("V21_Showing_0_of_1"),Math.Min(limit,rows.Length),Audit.Rows.Count);
    }
    void LogView(){
        var query=Input(filter);query.Width=162;query.ToolTip=Dashboard.Local("V21_Key_client_text");
        System.Windows.Automation.AutomationProperties.SetName(query,(string)query.ToolTip);
        query.TextChanged+=delegate{filter=query.Text;limit=150;RefreshEvents();lastScroll?.ScrollToTop();};
        var when=new ComboBox{ItemsSource=new[]{Dashboard.Local("V21_All_time"),Dashboard.Local("LogToday"),Dashboard.Local("V21_7_days"),Dashboard.Local("V21_30_days"),Dashboard.Local("V21_90_days"),Local("V21_24_hours")},SelectedIndex=period,MinWidth=125,Margin=new Thickness(6,0,0,0)};
        when.SelectionChanged+=delegate{period=when.SelectedIndex;limit=150;RefreshEvents();lastScroll?.ScrollToTop();};
        bool Export(bool all){
            var rows=all?Audit.Rows.ToArray():Matching();
            using var pick=new System.Windows.Forms.SaveFileDialog{Filter=UiV21.Csv?"CSV|*.csv":"Text|*.txt",FileName=UiV21.Csv?"YubiPivAgent.csv":"YubiPivAgent.txt"};
            if(pick.ShowDialog(this)!=System.Windows.Forms.DialogResult.OK)return false;
            if(UiV21.Csv){using var stream=File.Create(pick.FileName);WriteCsv(stream,Headings,rows);}
            else File.WriteAllLines(pick.FileName,new[]{Headings}.Concat(rows.Select(Describe)).Select(row=>string.Join("\t",row).Replace('\n',' ')),Encoding.UTF8);
            return true;
        }
        void Clear(){
            while(true){
                var revision=Audit.Revision;
                using var dialog=new Alert(string.Format(Local("Delete_0_log_entries"),Audit.Rows.Count),
                    Local("This_cannot_be_undone"),Local("Clear"),null,UiV21.ClearExport?Local("Export_first"):null);
                var result=dialog.ShowDialog(this);
                if(result==System.Windows.Forms.DialogResult.Retry&&Export(true))continue;
                if(result!=System.Windows.Forms.DialogResult.OK)return;
                if(revision!=Audit.Revision)continue;
                Audit.Rows.Clear();Audit.Trim();Audit.Revision++;ResetLog();return;
            }
        }
        var menu=new ContextMenu{Background=paper,Foreground=fg};Design.Apply(menu);
        var clear=new MenuItem{Header=Dashboard.Local("V21_Clear"),Foreground=Design.Get("Error.Fg")};
        clear.Click+=delegate{try{Clear();}catch(Exception ex){Error(ex);}};menu.Items.Add(clear);
        var more=Button("⋯",()=>menu.IsOpen=true);menu.PlacementTarget=more;
        logActions=Line(Button(UiV21.Csv?Local("V21_Export_CSV"):Local("Export"),()=>Export(false)),more);
        var searchBox=new Grid{Width=185};
        query.Width=double.NaN;query.Margin=new Thickness(0);query.Padding=new Thickness(30,5,4,5);query.Height=32;
        var hint=Txt((string)query.ToolTip,13,muted);hint.Margin=new Thickness(30,0,0,0);hint.IsHitTestVisible=false;
        hint.Visibility=query.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
        query.TextChanged+=delegate{hint.Visibility=query.Text.Length==0?Visibility.Visible:Visibility.Collapsed;};
        var glass=Glyph("Search",muted,15);glass.Margin=new Thickness(9,0,0,0);glass.HorizontalAlignment=HorizontalAlignment.Left;glass.IsHitTestVisible=false;
        searchBox.Children.Add(query);searchBox.Children.Add(hint);searchBox.Children.Add(glass);
        filters=new WrapPanel{Margin=new Thickness(0,0,0,6)};
        var tools=Line(searchBox,when,new Border{Width=1,Height=20,Background=edge,Margin=new Thickness(10,0,10,0)});
        tools.Margin=new Thickness(0,1,0,5);filters.Children.Add(tools);
        when.Height=32;var terms=new[]{0,7,30,90}.Concat(new[]{Pref.Days}).Distinct().ToArray();
        var days=new ComboBox{ItemsSource=terms.Select(n=>n==0?Dashboard.Local("V21_Memory_only"):n+Dashboard.Local("V21_days")).ToArray(),SelectedIndex=Array.IndexOf(terms,Pref.Days),MinWidth=158};
        days.SelectionChanged+=delegate{
            if(days.SelectedIndex<0)return;
            int value=terms[days.SelectedIndex];int old=Pref.Days;
            if(value<old&&!Alert.ShowAlert(this,Dashboard.Local("V21_Shorten_retention"),Dashboard.Local("V21_Older_records_on_disk_will_be_deleted"),Dashboard.Local("V21_Apply"))){Build();return;}
            try{
                Pref.Days=value;config.Save();
                if(value==0&&File.Exists(Audit.PathName))File.Delete(Audit.PathName);
                Changed();
            }catch(Exception ex){Pref.Days=old;Error(ex);Build();}
        };
        total=Txt("",13,fg,true);lastFailure=Stack();
        if(!UiV21.ActivityFilters){lastFailure.Visibility=when.Visibility=Visibility.Collapsed;group=period=0;focusEvent=null;}
        fixedActions=Stack(Row(Stack(total,Txt(Pref.Days==0?Dashboard.Local("V21_Events_disappear_on_exit"):"",13,muted)),Line(Txt(Dashboard.Local("V21_Retention"),13,muted),days)),
            Txt(Dashboard.Local("V21_PINs_passwords_and_signing_data_are_never_logged"),13,muted));
        fixedActions=new Border{Child=fixedActions,BorderBrush=edge,BorderThickness=new Thickness(0,1,0,0),Margin=new Thickness(0,8,0,0),Padding=new Thickness(0,7,0,0)};
        logHeader=(Border)EventLine(Headings);logTop=Stack(filters,lastFailure,logHeader);RefreshEvents();
    }
}
