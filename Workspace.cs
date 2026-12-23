using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Markup;
using Wpf.Ui.Controls;
using Btn=System.Windows.Controls.Button;
using Text=System.Windows.Controls.TextBlock;
using H=System.Windows.HorizontalAlignment;
using V=System.Windows.VerticalAlignment;
using Scroll=System.Windows.Controls.ScrollViewer;
using Rail=System.Windows.Controls.StackPanel;
using Panel=System.Windows.Controls.Panel;
using Box=System.Windows.Controls.TextBox;

internal sealed partial class Dashboard {
    internal event Action ManagePiv;
    internal string SelectedSerial;
    Btn AddMenuButton(){
        var menu=new System.Windows.Controls.ContextMenu();
        Design.Apply(menu);menu.Background=paper;menu.Foreground=fg;menu.BorderBrush=edge;
        void Item(string text,Action action){
            var i=new System.Windows.Controls.MenuItem{Header=text};
            i.Click+=delegate{try{action();}catch(Exception ex){Error(ex.Message);}};
            menu.Items.Add(i);
        }
        Item(T("Из файла…","From file…"),()=>Import?.Invoke());
        Item(T("С устройства…","From device…"),()=>{SelectedSerial=null;ManagePiv?.Invoke();});
        Btn b=null;
        b=Button(T("Добавить  ▾","Add  ▾"),()=>{
            menu.PlacementTarget=b;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;menu.IsOpen=true;
        },true,"Add");
        return b;
    }
    int page;
    Identity editing;
    Brush bg,paper,fg,muted,edge,accent,tint;
    Rail content;
    Text status,foot;
    DateTime until;
    readonly Dictionary<Identity,Action> states=new Dictionary<Identity,Action>();
    static Brush B(string hex)=>new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+hex));
    internal static string T(string ru,string en)=>Pref.Language==1?en:ru;
    internal static ControlTemplate Rounded=>rounded;
    static readonly ControlTemplate rounded=(ControlTemplate)XamlReader.Parse(@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'>
        <Grid><Border Name='surface' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='4'/>
        <Border Name='wash' CornerRadius='4' IsHitTestVisible='False'/>
        <ContentPresenter Name='presenter' Margin='{TemplateBinding Padding}' VerticalAlignment='Center' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/></Grid>
        <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='wash' Property='Background' Value='{DynamicResource Over}'/></Trigger>
        <Trigger Property='IsPressed' Value='True'><Setter TargetName='wash' Property='Background' Value='{DynamicResource Down}'/></Trigger>
        <Trigger Property='IsEnabled' Value='False'><Setter TargetName='surface' Property='Background' Value='{DynamicResource Disabled.Bg}'/><Setter TargetName='presenter' Property='TextElement.Foreground' Value='{DynamicResource Disabled.Fg}'/></Trigger>
        </ControlTemplate.Triggers></ControlTemplate>");
    Text Txt(string value,double size=14,Brush color=null,bool bold=false){
        return new Text{Text=value,FontSize=Math.Max(12,size),Foreground=color??fg,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            VerticalAlignment=V.Center,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,2,0,2)};
    }
    static Rail Stack(params UIElement[] items){
        var s=new Rail();foreach(var i in items)if(i!=null)s.Children.Add(i);return s;
    }
    static Rail Line(params UIElement[] items){var s=Stack(items);s.Orientation=Orientation.Horizontal;s.VerticalAlignment=V.Center;return s;}
    static DockPanel Row(UIElement fill,UIElement right){
        var d=new DockPanel();DockPanel.SetDock(right,System.Windows.Controls.Dock.Right);d.Children.Add(right);d.Children.Add(fill);return d;
    }
    static readonly FontFamily Symbols=new FontFamily(new Uri("pack://application:,,,/Wpf.Ui;component/Resources/Fonts/"),"./#FluentSystemIcons-Regular");
    Text Glyph(string name,Brush color,int size=20){
        SymbolRegular icon;if(!Enum.TryParse(name+"24",out icon))icon=SymbolRegular.Key24;
        return new Text{Text=char.ConvertFromUtf32((int)icon),FontFamily=Symbols,Foreground=color,FontSize=size,VerticalAlignment=V.Center,Margin=new Thickness(0,0,10,0)};
    }
    internal static Btn ActionButtonBase(string label,bool primary){
        var b=new Btn{Template=rounded,BorderThickness=new Thickness(1),HorizontalContentAlignment=H.Center,
            Padding=new Thickness(12,7,12,7),MinHeight=32,Cursor=System.Windows.Input.Cursors.Hand};
        b.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty,primary?"Accent":"Bg.Card");
        b.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty,primary?"OnAccent":"Text.Primary");
        if(primary)b.BorderBrush=Brushes.Transparent;
        else b.SetResourceReference(System.Windows.Controls.Control.BorderBrushProperty,"Border.Card");
        System.Windows.Automation.AutomationProperties.SetName(b,label);
        Design.Focus(b);return b;
    }
    Btn Button(string label,Action click,bool primary=false,string icon=null,bool nav=false,bool active=false){
        var ink=primary?Design.Get("OnAccent"):active?Design.Get("Success.Fg"):fg;
        var b=ActionButtonBase(label,primary);
        b.Margin=nav?new Thickness(0,2,0,2):new Thickness(6,0,0,0);
        if(nav){b.BorderBrush=Brushes.Transparent;b.Background=active?tint:Brushes.Transparent;b.HorizontalContentAlignment=H.Left;b.MinHeight=40;}
        b.Content=Line(icon==null?null:Glyph(icon,ink,18),Txt(label,14,ink,true));
        if(active)b.SetResourceReference(System.Windows.Controls.Control.TemplateProperty,"NavActive");
        b.IsEnabledChanged+=delegate{if(b.Content is Rail r)foreach(var labelText in r.Children.OfType<Text>())labelText.Foreground=b.IsEnabled?ink:Design.Get("Disabled.Fg");};
        b.Click+=delegate{try{click();}catch(Exception ex){Error(ex.Message);}};return b;
    }
    System.Windows.Controls.Primitives.ToggleButton Switch(bool on,Action<bool> changed,string name){
        var b=new System.Windows.Controls.Primitives.ToggleButton{Width=40,Height=32,IsChecked=on,
            Margin=new Thickness(8,0,0,0),VerticalAlignment=V.Center,ToolTip=name,Cursor=System.Windows.Input.Cursors.Hand};
        b.SetResourceReference(System.Windows.Controls.Control.TemplateProperty,"SwitchTrack");
        System.Windows.Automation.AutomationProperties.SetName(b,name);
        Design.Focus(b);
        b.Click+=delegate{try{changed(b.IsChecked==true);}catch(Exception ex){b.IsChecked=on;Error(ex.Message);}};
        return b;
    }
    Border Card(UIElement child,int pad=17){
        return new Border{Child=child,Padding=new Thickness(pad),BorderThickness=new Thickness(1),BorderBrush=edge,
            Background=paper,CornerRadius=new CornerRadius(8),Margin=new Thickness(0,0,0,8)};
    }
    internal void Navigate(int n){if(!ResolveChanges())return;editing=null;page=n;Build();}
    internal static void StyleFields(FrameworkElement view)=>Design.Apply(view);
    UIElement fixedActions;
    void PinActions(params UIElement[] buttons){
        var wrap=new WrapPanel{HorizontalAlignment=H.Right};
        foreach(var b in buttons)if(b!=null)wrap.Children.Add(b);
        fixedActions=new Border{BorderBrush=edge,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(0,10,0,0),Child=wrap};
    }
    Scroll lastScroll;
    int lastPage=-1;
    void Build(){
        bool dark=Dark;
        bg=Design.Get("Bg.Window");paper=Design.Get("Bg.Card");fg=Design.Get("Text.Primary");
        muted=Design.Get("Text.Secondary");edge=Design.Get("Border.Card");accent=Design.Get("Accent");tint=Design.Get("Success.Bg");
        var root=new DockPanel{Background=bg,LastChildFill=true};
        StyleFields(root);
        root.SetValue(System.Windows.Documents.TextElement.FontSizeProperty,14d);
        root.SetResourceReference(Panel.BackgroundProperty,"Bg.Window");
        var scale=Math.Min(Pref.Scale/100d,Math.Max(0.8,host.Width/(double)Math.Max(1,LogicalSize(760,1).Width)));
        root.LayoutTransform=new ScaleTransform(scale,scale);
        bool narrow=host.Width<LogicalSize(880,1).Width;
        var brand=Line(new System.Windows.Controls.Image{Source=AppIcons.Logo,Width=26,Height=26,Margin=new Thickness(0,0,10,0)},Txt("YubiPivAgent",17,fg,true));
        brand.HorizontalAlignment=H.Center;
        var nav=Stack(brand,Txt("  ",10));
        var labels=new[]{Dashboard.Local("SSH_keys"),Dashboard.Local("General"),Dashboard.Local("Security"),Dashboard.Local("Connections"),"YubiKey",Dashboard.Local("Activity")};
        var icons=new[]{"Key","Settings","Shield","PlugConnected","UsbPlug","History"};
        for(int i=0;i<labels.Length;i++){int n=i;nav.Children.Add(Button(labels[i],()=>Navigate(n),false,icons[i],true,page==i));}
        var side=new DockPanel();
        var bottom=Stack(Button(Paused?Dashboard.Local("Resume_agent_2"):Dashboard.Local("Pause_agent_2"),()=>Pause?.Invoke(),false,Paused?"Play":"Pause",true),
            Button(Dashboard.Local("Lock_all_keys_2"),()=>ManualLock?.Invoke(),false,"LockClosed",true),Txt("  v"+typeof(Dashboard).Assembly.GetName().Version.ToString(3),12,muted));
        DockPanel.SetDock(bottom,System.Windows.Controls.Dock.Bottom);side.Children.Add(bottom);side.Children.Add(nav);
        if(narrow)nav.Children.RemoveAt(0);
        foreach(var b in nav.Children.OfType<Btn>().Concat(bottom.Children.OfType<Btn>())){
            var line=(Rail)b.Content;var label=(Text)line.Children[1];b.ToolTip=label.Text;
            if(narrow){line.Children.RemoveAt(1);b.Padding=new Thickness(9,4,0,4);}
            else{label.MaxWidth=159;b.Padding=new Thickness(7,4,7,4);}
        }
        if(narrow)bottom.Children.RemoveAt(2);
        var sidebar=new Border{Child=side,Width=narrow?48:224,Padding=new Thickness(5,25,5,16),Background=Design.Get("Bg.Nav"),BorderBrush=edge,BorderThickness=new Thickness(0,0,1,0)};
        DockPanel.SetDock(sidebar,System.Windows.Controls.Dock.Left);root.Children.Add(sidebar);
        var main=new DockPanel{Margin=new Thickness(24,22,24,12)};
        var headerTools=Line();
        var head=Row(Txt(editing!=null?Dashboard.Local("Key_access"):labels[page]+(page==0?"  ·  "+(keys.Count+missing.Count):""),24,fg,true),
            editing==null&&page==0?AddMenuButton():headerTools);
        head.Margin=new Thickness(0,0,0,16);DockPanel.SetDock(head,System.Windows.Controls.Dock.Top);main.Children.Add(head);
        foot=Txt("",13,muted,true);status=Txt("",13,accent);var bar=Stack(status,foot);bar.Margin=new Thickness(0,8,0,0);
        if(editing==null&&page!=5){DockPanel.SetDock(bar,System.Windows.Controls.Dock.Bottom);main.Children.Add(bar);}
        refreshChannels=null;refreshFilter=null;content=Stack();states.Clear();fixedActions=null;
        if(editing!=null){if(UiV21.Drafts)DraftAccess(editing);else Access(editing);}
        else if(page==0){
            root.Children.Add(main);ShowList(main);host.Child=root;Pulse();return;
        }else Options();
        if(page==5&&logTop!=null){headerTools.Children.Add(logActions);DockPanel.SetDock(logTop,System.Windows.Controls.Dock.Top);main.Children.Add(logTop);}
        if(editing!=null&&fixedActions is Border footer){
            var actions=footer.Child;footer.Child=null;
            bar.Margin=new Thickness(0);bar.VerticalAlignment=V.Center;
            foreach(Btn b in ((WrapPanel)actions).Children)b.MinWidth=112;
            footer.Height=64;footer.Child=Row(bar,actions);footer.Padding=new Thickness(0,14,0,3);
        }
        if(fixedActions!=null){DockPanel.SetDock(fixedActions,System.Windows.Controls.Dock.Bottom);main.Children.Add(fixedActions);}
        var scroll=new Scroll{Template=(ControlTemplate)root.Resources["Scroll"],Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        if(page==5){
            var header=logHeader;
            header.HorizontalAlignment=H.Left;
            header.SetBinding(FrameworkElement.WidthProperty,new System.Windows.Data.Binding("ActualWidth"){Source=content});
        }
        if(lastPage==page&&lastScroll!=null)scroll.ScrollToVerticalOffset(lastScroll.VerticalOffset);
        lastPage=page;lastScroll=scroll;
        main.Children.Add(scroll);root.Children.Add(main);host.Child=root;Pulse();
        if(SystemParameters.ClientAreaAnimation)content.BeginAnimation(UIElement.OpacityProperty,new DoubleAnimation(.9,1,TimeSpan.FromMilliseconds(125)));
    }
    sealed class KeyList : System.Windows.Controls.ListBox {
        internal Func<Identity,Border> RenderKey;
        protected override void PrepareContainerForItemOverride(DependencyObject o,object item){
            base.PrepareContainerForItemOverride(o,item);
            var row=(System.Windows.Controls.ListBoxItem)o;
            row.SetResourceReference(System.Windows.Controls.Control.TemplateProperty,"KeyItem");
            row.Padding=new Thickness(0);row.BorderThickness=new Thickness(0);
            row.HorizontalContentAlignment=H.Stretch;
            row.Content=RenderKey((Identity)item);row.FocusVisualStyle=null;
        }
    }
    string search="";
    int keyFilter;
    Action refreshFilter;
    void ShowList(DockPanel main){
        var all=keys.Concat(missing).ToList();
        if(Paused){
            var banner=Card(Row(Txt(Dashboard.Local("Agent_paused"),14,Design.Get("Warning.Fg"),true),
                Button(Dashboard.Local("Resume"),()=>Pause?.Invoke(),true)),8);
            banner.Background=Design.Get("Warning.Bg");DockPanel.SetDock(banner,System.Windows.Controls.Dock.Top);main.Children.Add(banner);
        }
        if(all.Count==0){
            main.Children.Add(Txt(Devices.Length>0?Dashboard.Local("No_PIV_certificates_available_for_SSH"):Dashboard.Local("Connect_a_YubiKey_or_add_a_key_file")));return;
        }
        var list=new KeyList{FocusVisualStyle=null,RenderKey=KeyCard,Background=Brushes.Transparent,BorderThickness=new Thickness(0)};
        System.Windows.Controls.ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        System.Windows.Controls.ScrollViewer.SetCanContentScroll(list,true);
        VirtualizingPanel.SetIsVirtualizing(list,true);
        VirtualizingPanel.SetScrollUnit(list,ScrollUnit.Pixel);
        var viewer=new FrameworkElementFactory(typeof(System.Windows.Controls.ScrollViewer));
        viewer.SetValue(System.Windows.Controls.Control.TemplateProperty,((FrameworkElement)main.Parent).FindResource("Scroll"));
        viewer.SetValue(System.Windows.Controls.ScrollViewer.CanContentScrollProperty,true);
        viewer.SetValue(System.Windows.Controls.ScrollViewer.VerticalScrollBarVisibilityProperty,ScrollBarVisibility.Auto);
        viewer.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        list.Template=new ControlTemplate(typeof(KeyList)){VisualTree=viewer};
        list.ItemsPanel=new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        if(all.Count>6){
            var query=Input(search);query.Width=190;query.Margin=new Thickness(8,0,12,0);
            var choice=new System.Windows.Controls.ComboBox{ItemsSource=new[]{Dashboard.Local("All_states"),Dashboard.Local("Disconnected_2"),Dashboard.Local("Paused_2"),Dashboard.Local("Hidden"),Dashboard.Local("Locked"),Dashboard.Local("Unlocked")},SelectedIndex=keyFilter,MinWidth=185};
            System.Windows.Automation.AutomationProperties.SetName(query,Dashboard.Local("Search_by_name"));
            System.Windows.Automation.AutomationProperties.SetName(choice,Dashboard.Local("State"));
            var tools=Line(Txt(Dashboard.Local("Search_2")),query,choice);tools.Margin=new Thickness(0,0,0,10);
            DockPanel.SetDock(tools,System.Windows.Controls.Dock.Top);main.Children.Add(tools);
            query.TextChanged+=delegate{search=query.Text;refreshFilter?.Invoke();};
            choice.SelectionChanged+=delegate{keyFilter=choice.SelectedIndex;refreshFilter?.Invoke();};
        }else{search="";keyFilter=0;}
        refreshFilter=()=>{
            var matches=all.Where(k=>k.Name.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0&&(keyFilter<=0||(int)AvailabilityOf(k)==keyFilter-1)).ToList();
            if(list.ItemsSource is List<Identity> prev&&prev.SequenceEqual(matches))return;
            states.Clear();list.ItemsSource=matches;
        };
        refreshFilter();main.Children.Add(list);
    }
    Btn IconAction(string icon,string title,Action click,bool border=false){
        var b=Button(title,click);var glyph=Glyph(icon,fg,18);
        glyph.Margin=new Thickness(0);b.Content=glyph;b.ToolTip=title;
        b.Width=b.Height=b.MinHeight=border?34:28;
        b.Margin=new Thickness(border?6:3,0,0,0);b.Padding=new Thickness(0);
        b.VerticalAlignment=V.Center;
        if(!border){b.Background=Brushes.Transparent;b.BorderThickness=new Thickness(0);}
        b.IsEnabledChanged+=delegate{glyph.Foreground=b.IsEnabled?fg:Design.Get("Disabled.Fg");};
        return b;
    }
#if STORAGE_TESTS
    string copiedPreview;
#endif
    static string PublicLine(Identity key)=>key.Algorithm+" "+Convert.ToBase64String(key.Blob)+" "+key.Name;
    void ForgetDisconnected(Identity k){
        if(!missing.Remove(k))return;
        remembered.Remove(k.SelectionId);
        Build();
    }
    Border KeyCard(Identity k){
        string id=k.SelectionId,hash=Settings.Fingerprint(k.Blob);bool enabled=!config.Disabled.Contains(id),absent=missing.Contains(k);
        var label=k.Name+(keys.Concat(missing).Count(x=>x.Name==k.Name)>1?" · "+hash.Substring(hash.Length-7):"");
        var name=Txt(label,16,absent?muted:fg,true);name.TextWrapping=TextWrapping.NoWrap;name.TextTrimming=TextTrimming.CharacterEllipsis;name.ToolTip=label;
        var state=Txt("",13,accent,true);
        var chip=Button("",()=>{if(AvailabilityOf(k)==Availability.Locked&&UiV21.KeyStates){Selected=k;Login?.Invoke();Pulse();}});
        state.TextAlignment=TextAlignment.Center;
        chip.HorizontalAlignment=H.Center;chip.VerticalAlignment=V.Center;chip.Margin=new Thickness(4,0,4,0);
        chip.Content=state;chip.MinHeight=28;chip.Padding=new Thickness(6,0,6,0);
        void Update(){
            var a=AvailabilityOf(k);
            var tone=a==Availability.Ready?"Success":a==Availability.Locked?"Info":a==Availability.Hidden?null:"Warning";
            state.Foreground=tone==null?muted:Design.Get(tone+".Fg");chip.Background=tone==null?bg:Design.Get(tone+".Bg");
            var prefix=new[]{"⚠ ","Ⅱ ","◉ ","🔒 ","✓ "}[(int)a];
            chip.Visibility=a==Availability.Hidden?Visibility.Collapsed:Visibility.Visible;
            state.Text=prefix+(absent?Dashboard.Local("Insert")+Device(k):Paused?Dashboard.Local("Paused_2"):!enabled?Dashboard.Local("Hidden_from_clients"):State?.Invoke(k)??"");
            chip.Focusable=chip.IsHitTestVisible=UiV21.KeyStates&&a==Availability.Locked&&k.File?.Until!=Lifetime.Once;
            System.Windows.Automation.AutomationProperties.SetName(chip,k.Name+" · "+state.Text);
        }
        states[k]=Update;Update();
        var toggle=Switch(enabled,v=>{KeyToggled?.Invoke(k,v);Build();},Local(enabled?"RemoveFromAgent":"AddToAgent")+" · "+k.Name);
        toggle.IsEnabled=!Paused&&!absent;
        // Preserve the switch column so all status chips share the same centre.
        toggle.Visibility=absent?Visibility.Hidden:Visibility.Visible;
        string origin=k.File==null?k.Source:k.File.Mode==Storage.Original?Path.GetFileName(k.File.Path):k.Source;
        var meta=Txt(origin+" · "+k.Algorithm,13,muted);meta.TextWrapping=TextWrapping.NoWrap;meta.TextTrimming=TextTrimming.CharacterEllipsis;meta.ToolTip=meta.Text;
        var digest=Txt(hash,13,muted);digest.FontFamily=Design.Mono;
        string publicLine=PublicLine(k);
        Action<string> copy=value=>{
#if STORAGE_TESTS
            copiedPreview=value;
#else
            Clipboard.SetText(value);
#endif
            Status(Local("Copied"));
        };
        var menu=new System.Windows.Controls.ContextMenu();
        Design.Apply(menu);menu.Background=paper;menu.Foreground=fg;menu.BorderBrush=edge;
        void Add(System.Windows.Controls.ContextMenu m,string caption,string icon,Action action){
            var item=new System.Windows.Controls.MenuItem{Header=caption,Icon=Glyph(icon,fg,16)};
            item.Click+=delegate{try{action();}catch(Exception ex){Error(ex.Message);}};m.Items.Add(item);
        }
        Add(menu,Local("Public_key_pub"),"Copy",()=>copy(publicLine));
        Add(menu,Local("SHA256_fingerprint"),"Copy",()=>copy(hash));
        if(!absent){
            Add(menu,Dashboard.Local("Lock_2"),"LockClosed",()=>Revoke?.Invoke(k));
            if(k.File!=null)Add(menu,Dashboard.Local("Delete_2"),"Delete",()=>{Selected=k;Remove?.Invoke();});
        }
        else Add(menu,Local("ForgetDisconnected"),"Delete",()=>ForgetDisconnected(k));
        var access=absent?IconAction("Delete",Local("ForgetDisconnected")+" · "+k.Name,()=>ForgetDisconnected(k),true):
            IconAction("Settings",Local("Key_access")+" · "+k.Name,()=>{editing=k;Build();},true);
        var hashCopy=IconAction("Copy",Local("CopyHash"),()=>copy(hash));
        var pubCopy=IconAction("Copy",Local("CopyPublic"),()=>copy(publicLine));
        var pubLabel=Txt(Local("PublicLabel"),13,fg);
        var pub=Line(pubLabel,pubCopy);pub.Margin=new Thickness(16,0,0,0);
        foreach(var target in new FrameworkElement[]{pubLabel,pubCopy}){
            var preview=Txt(publicLine,13,fg);preview.FontFamily=Design.Mono;
            target.ToolTip=new System.Windows.Controls.ToolTip{Content=preview,MaxWidth=480,Padding=new Thickness(12,8,12,8),
                Background=paper,Foreground=fg,BorderBrush=edge};
            ToolTipService.SetShowDuration(target,30000);
        }
        var values=new WrapPanel();
        var fingerprint=Line(digest,hashCopy);
        values.SizeChanged+=delegate{digest.MaxWidth=Math.Max(60,values.ActualWidth-34);};
        values.Children.Add(fingerprint);values.Children.Add(pub);
        var center=new Grid();
        center.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(55,GridUnitType.Star)});
        center.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(45,GridUnitType.Star),MinWidth=118,MaxWidth=200});
        Grid.SetColumn(chip,1);center.Children.Add(Stack(name,meta));center.Children.Add(chip);
        var box=Card(Stack(Row(center,Line(toggle,access)),values),9);box.MinHeight=88;
        var mark=Glyph(k.File==null?"UsbPlug":k.File.Mode==Storage.Hello?"Fingerprint":k.File.Mode==Storage.Dpapi?"Shield":"Document",absent||!enabled?muted:accent,23);
        mark.Margin=new Thickness(0);mark.HorizontalAlignment=H.Center;
        var symbol=new Border{Width=38,Height=38,Background=absent||!enabled?bg:tint,CornerRadius=new CornerRadius(10),Child=mark,Margin=new Thickness(0,0,10,0),VerticalAlignment=V.Center};
        var dock=new DockPanel();dock.Children.Add(symbol);var inner=box.Child;box.Child=null;dock.Children.Add(inner);box.Child=dock;
        box.ContextMenu=menu;return box;
    }
    internal void Pulse(){
        if(foot==null)return;refreshChannels?.Invoke();
        if(page==5&&lastAudit!=Audit.Revision)RefreshEvents();
        var attached=Devices.Select(x=>x.Split('·')).Where(x=>x.Length>1).Select(x=>"YubiKey "+x[1].Trim()).Concat(keys.Where(x=>x.File==null).Select(Device)).Distinct().ToList();
        string Channel(bool active)=>active?Dashboard.Local("listening_2"):Dashboard.Local("off_2");
        foot.Text="OpenSSH: "+Channel(PipeActive)+"    Pageant: "+Channel(PageantActive)+"    YubiKey: "+attached.Count+Dashboard.Local("of")+attached.Union(missing.Select(Device)).Count()+Dashboard.Local("connected")+(Fault==null?"":" · "+Fault);
        if(editing!=null&&draft!=null)foot.Text=ChangeCount();
        if(DateTime.UtcNow>=until){status.Text="";status.Visibility=Visibility.Collapsed;}
        if(keyFilter>0)refreshFilter?.Invoke();
        foreach(var update in states.Values.ToArray())update();
    }
    internal void Status(string text){status.Visibility=Visibility.Visible;Design.Announce(status,text,false);until=DateTime.UtcNow.AddSeconds(6);}
}
