using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Forms=System.Windows.Forms;
internal sealed partial class Dashboard {
    void DraftAccess(Identity k){
        if(draft==null){original=new KeyDraft(k,Pref.For(k));draft=new KeyDraft(k,Pref.For(k));}
        var d=draft;var p=d.Rule;
        var left=Stack();var summary=Stack();
        var panel=Card(summary,12);panel.Width=218;panel.Margin=new Thickness(10,0,0,0);panel.VerticalAlignment=VerticalAlignment.Top;
        content.Children.Add(UiV21.Summary?Row(left,panel):(UIElement)left);
        var save=Button(Dashboard.Local("V21_Save"),()=>{if(CommitDraft()){Discard();Navigate(0);}},true);
        void Update(){
            foot.Text=ChangeCount();save.IsEnabled=d.Changes(original)>0;
            var e=EffectiveKeyPolicy.Compute(d,Pref,k.File==null?k:null);
            summary.Children.Clear();
            void Note(string line,bool warn=false)=>summary.Children.Add(Txt(line,13,warn?Design.Get("Warning.Fg"):muted));
            void Group(string name){
                var title=Txt(name,14,fg,true);title.Margin=new Thickness(0,summary.Children.Count==0?0:14,0,4);summary.Children.Add(title);
            }
            Group(T("Каналы и приложения","Channels and apps"));
            if(e.Pipe||e.Pageant)Note(e.Pipe?(e.Pageant?"OpenSSH  ·  Pageant":"OpenSSH"):"Pageant");
            if(!string.IsNullOrEmpty(p.Apps)){
                Note(p.AskOutsideList?T("Другие приложения — по запросу","Other apps require approval"):T("Только приложения из списка","Listed apps only"));
                if(!p.NoPageant)Note(T("Pageant отключён для ключа, так как не передаёт путь к EXE.","Pageant is off for this key because it cannot identify the EXE."));
            }
            if(e.Confirm&&(k.File==null||d.Term!=Lifetime.Once))Note(T("Подтверждать каждую подпись","Approve each signature"));
            if(k.File==null){
                Group(T("Политика карты","Card policy"));
                Note(e.Token??Local("V21_PIN_and_touch_unknown"));
            }else{
                Group(T("Хранение","Storage"));Note(KeyOptions.Modes[(int)d.Mode]);Note(KeyOptions.Terms[(int)d.Term]);
            }
            Group(T("Когда блокируется","Locks on"));
            if(e.Windows)Note(T("Блокировка Windows","Windows lock"));
            if(e.Sleep)Note(T("Переход в сон","Sleep"));
            if(e.Removal)Note(T("Смена карты","Card change"));
            if(config.IdleMinutes>0)Note(T("Бездействие, мин — ","Idle minutes — ")+config.IdleMinutes);
            Note(T("Ручная блокировка","Manual lock"));
            if(!e.Pageant&&!e.Pipe)Note(Dashboard.Local("V21_Both_channels_blocked_for_this_key"),true);
        }
        void Block(params UIElement[] items)=>left.Children.Add(Card(Stack(items),11));
        var lockKey=Button(Dashboard.Local("V21_Lock_this_key"),()=>{Revoke?.Invoke(k);if(k.File?.Mode==Storage.Session){Discard();Navigate(0);}else Status(Dashboard.Local("V21_Key_locked"));},false,"LockClosed");
        var more=Button("⋯",()=>{});more.Visibility=k.File==null?Visibility.Collapsed:Visibility.Visible;
        var menu=new ContextMenu{Background=paper,Foreground=fg};Design.Apply(menu);
        var remove=new MenuItem{Header=Dashboard.Local("V21_Delete"),Foreground=Design.Get("Error.Fg")};
        remove.Click+=delegate{if(!ResolveChanges())return;Selected=keys.FirstOrDefault(x=>x.SelectionId==k.SelectionId);if(Selected!=null)Remove?.Invoke();Navigate(0);};
        menu.Items.Add(remove);more.Click+=delegate{menu.PlacementTarget=more;menu.IsOpen=true;};
        Block(Txt(k.Source,13,muted),Line(lockKey,more));
        var alias=Input(p.Alias);alias.MaxLength=100;alias.TextChanged+=delegate{p.Alias=alias.Text;Update();};
        CheckBox Check(string text,bool value,Action<bool> set){
            var box=new CheckBox{Content=text,Foreground=fg,IsChecked=value,Margin=new Thickness(0,5,12,5)};
            box.Click+=delegate{set(box.IsChecked==true);Update();};Design.Focus(box);return box;
        }
        Block(Txt(Dashboard.Local("V21_Display_name")),alias,Line(Check("Pageant",!p.NoPageant,v=>p.NoPageant=!v),Check("OpenSSH",!p.NoPipe,v=>p.NoPipe=!v)),Check(Dashboard.Local("V21_Confirm_each_signature"),p.Confirm,v=>p.Confirm=v));
        var apps=Stack();
        var paths=(p.Apps??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).ToList();
        void Paths(){
            apps.Children.Clear();
            foreach(var path in paths.ToArray()){
                var label=Txt(path,13,muted);label.ToolTip=path;
                apps.Children.Add(Row(label,Button("×",()=>{paths.Remove(path);if(paths.Count==0)p.AskOutsideList=false;p.Apps=string.Join("\n",paths);Paths();Update();})));
            }
            if(paths.Count==0)apps.Children.Add(Txt(Local("V21_All_applications_allowed"),13,muted));
            else if(UiV21.SignatureDialog)apps.Children.Add(Check(T("Спрашивать для EXE вне списка","Ask for unlisted apps"),p.AskOutsideList,v=>p.AskOutsideList=v));
        }
        Paths();
        if(UiV21.ApplicationList)Block(Row(Txt(Dashboard.Local("V21_Applications"),14,fg,true),Button(Dashboard.Local("V21_Choose_EXE"),()=>{
            using var chooser=new Forms.OpenFileDialog{Filter="EXE|*.exe",CheckFileExists=true};
            if(chooser.ShowDialog(this)!=Forms.DialogResult.OK)return;
            var path=Path.GetFullPath(chooser.FileName);
            if(!paths.Contains(path,StringComparer.OrdinalIgnoreCase))paths.Add(path);
            p.Apps=string.Join("\n",paths);Paths();Update();
        })),apps);
        if(k.File!=null){
            Block(Row(Txt(Dashboard.Local("V21_Storage_and_duration"),14,fg,true),Button(Dashboard.Local("V21_Change"),()=>{
                using var options=new KeyOptions(k.Name,new FileEntry{Mode=d.Mode,Until=d.Term});
                if(options.ShowDialog(this)==Forms.DialogResult.OK){d.Mode=options.Mode;d.Term=options.Until;Build();}
            })),Txt(KeyOptions.Modes[(int)d.Mode]+" · "+KeyOptions.Terms[(int)d.Term],13,muted));
            void Override(string label,bool inherited,bool? value,Action<bool?> set){
                var badge=Txt(value.HasValue?Dashboard.Local("V21_override"):"",12,accent);
                var select=new ComboBox{ItemsSource=new[]{Dashboard.Local("V21_Inherit")+(inherited?Dashboard.Local("V21_yes_2"):Dashboard.Local("V21_no_2")),Dashboard.Local("V21_Always"),Dashboard.Local("V21_Never")},SelectedIndex=value.HasValue?value.Value?1:2:0,MinWidth=155};
                select.SelectionChanged+=delegate{set(select.SelectedIndex==0?(bool?)null:select.SelectedIndex==1);badge.Text=select.SelectedIndex==0?"":Dashboard.Local("V21_override");Update();};
                Block(Row(Stack(Txt(label),badge),select));
            }
            if(UiV21.LockOverrides){
                Override("Windows",Pref.LockWindows,p.WindowsOverride,v=>p.WindowsOverride=v);
                Override(Dashboard.Local("V21_Sleep"),Pref.LockSleep,p.SleepOverride,v=>p.SleepOverride=v);
                if(d.Term!=Lifetime.Removal)Override(Dashboard.Local("V21_Card_change"),Pref.Removal,p.RemovalOverride,v=>p.RemovalOverride=v);
            }
        }
        PinActions(Button(Dashboard.Local("V21_Cancel"),()=>{Discard();Navigate(0);}),save);Update();
    }
}
