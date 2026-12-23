using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using W=System.Windows;
using C=System.Windows.Controls;
using static Dashboard;

internal sealed partial class Agent {
    bool adminRunning;
    CardWindow manager;
    async Task<CardWindow.Reply> RunCardOperation(Func<Task<CardWindow.Reply>> operation){
        if(busy||!Desktop.IsInteractive())throw new OperationCanceledException();
        busy=adminRunning=true;
        // Only the worker may use this provider until the refreshed list is published.
        var provider=piv;piv=null;
        long epoch=++generation;
        string dll=settings.Options.Dll;
        try{
            await Task.Run(()=>provider?.Reset());
            if(epoch!=generation||closing||!Desktop.IsInteractive())throw new OperationCanceledException();
            return await operation();
        }finally{
            try{
                var prepared=await Task.Run(()=>{
                    using(var reader=new Hardware())return ReadCards(provider,dll,reader.Snapshot(),true);
                });
                if(closing)await Task.Run(()=>prepared.Provider?.Dispose());
                else RefreshCards(true,prepared);
            }finally{busy=adminRunning=false;}
        }
    }
    void OpenPiv(){
        if(busy||manager!=null)return;
        using(var form=new CardWindow(ui.SelectedSerial)){
            manager=form;
            form.Find=source=>cards.FirstOrDefault(k=>k.Source==source);
            form.EnabledKey=k=>!settings.Disabled.Contains(k.SelectionId);
            form.Toggle=k=>{if(!busy&&cards.Contains(k)){ToggleKey(k,!form.EnabledKey(k));UpdateList();}};
            form.Run=RunCardOperation;
            try{form.ShowDialog(ui);}finally{manager=null;}
        }
    }
}

internal sealed partial class CardWindow:ThemedForm {
    #pragma warning disable CS0649 // Deserialized fields
    internal class Slot {
        public string id,stamp,algo,pin,touch;
        public bool cert;
    }
    internal class Card {
        public string serial,version,mgmt;
        public bool factory,stored,modern,aes,pinDefault,pukDefault;
        public int pin,puk;
        public Slot[] slots;
        public override string ToString()=>"YubiKey  #"+serial+"     ·     FW "+version;
    }
    internal class Reply {
        public string result;
        public int tries;
        public bool failed;
        public Card[] cards;
    }
    #pragma warning restore CS0649
    internal Func<string,Identity> Find;
    internal Func<Identity,bool> EnabledKey;
    internal Action<Identity> Toggle;
    internal Func<Func<Task<Reply>>,Task<Reply>> Run;
    internal static Reply Call(object request,byte[][] values){
        var json=new JavaScriptSerializer();
        var exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Python\Python315\python.exe");
        var script=Path.Combine(Path.GetDirectoryName(typeof(CardWindow).Assembly.Location),"PivAdmin.py");
        var start=new ProcessStartInfo(exe,"-I -B \""+script+"\""){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            WorkingDirectory=Path.GetDirectoryName(exe)};
        using(var proc=Process.Start(start)){
            proc.BeginErrorReadLine();
            var output=proc.StandardOutput.ReadToEndAsync();
            using(var input=proc.StandardInput.BaseStream){
                void Line(byte[] bytes){input.Write(bytes,0,bytes.Length);input.WriteByte(10);}
                Line(System.Text.Encoding.UTF8.GetBytes(json.Serialize(request)));
                foreach(var value in values)Line(value);
            }
            if(!proc.WaitForExit(90000)){proc.Kill();throw new TimeoutException();}
            return json.Deserialize<Reply>(output.Result)??throw new InvalidDataException();
        }
    }
    const int PanelWidth=556,PanelHeight=492;
    readonly C.WrapPanel actions=new C.WrapPanel{HorizontalAlignment=W.HorizontalAlignment.Right,Margin=new W.Thickness(0,8,0,0)};
    readonly C.StackPanel body=new C.StackPanel();
    readonly C.TextBlock notice=new C.TextBlock{FontSize=14,TextWrapping=W.TextWrapping.Wrap,Margin=new W.Thickness(0,12,0,0)};
    readonly C.Border surface=new C.Border{Padding=new W.Thickness(24,18,24,18)};
    readonly C.ScrollViewer scroll=new C.ScrollViewer{VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto};
    Card[] devices=Array.Empty<Card>();
    Card card;
    bool running;
    [DllImport("user32")] static extern bool SetWindowDisplayAffinity(IntPtr h,uint flags);
    readonly string initialSerial;
    readonly C.Border banner=new C.Border{CornerRadius=new W.CornerRadius(8),Margin=new W.Thickness(0,8,0,0)};
    void ErrorStyle(bool error){
        banner.Background=error?Design.Get("Error.Bg"):null;
        notice.Foreground=Design.Get(error?"Error.Fg":"Text.Primary");
        notice.FontWeight=error?W.FontWeights.SemiBold:W.FontWeights.Normal;
        notice.Margin=new W.Thickness(error?12:0,error?10:4,error?12:0,error?10:0);
    }
    internal CardWindow(string serial=null){
        initialSerial=serial;
        Text=T("Управление PIV","Manage PIV")+" · YubiPivAgent";AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.CenterParent;MinimizeBox=MaximizeBox=false;FormBorderStyle=FormBorderStyle.FixedDialog;
        ClientSize=LogicalSize(PanelWidth,PanelHeight);
        var root=new C.DockPanel();
        C.DockPanel.SetDock(actions,C.Dock.Bottom);root.Children.Add(actions);
        banner.Child=notice;C.DockPanel.SetDock(banner,C.Dock.Bottom);root.Children.Add(banner);
        scroll.Content=body;PrepareWait(root);surface.Child=root;
        StyleFields(surface);scroll.Template=(W.Controls.ControlTemplate)surface.Resources["Scroll"];
        Controls.Add(new ElementHost{Dock=DockStyle.Fill,Child=surface});
        BackColorChanged+=delegate{PaintPanel();};
        Shown+=delegate{
            if(Pref.Shield&&!SetWindowDisplayAffinity(Handle,17))SetWindowDisplayAffinity(Handle,1);
            Height=Math.Min(Height,Screen.FromControl(this).WorkingArea.Height-20);Scan();
        };
        FormClosing+=(_,e)=>{if(running&&e.CloseReason==CloseReason.UserClosing)e.Cancel=true;};
        PaintPanel();
    }
    void PaintPanel(){
        StyleFields(surface);surface.Background=Design.Get("Bg.Card");
        surface.SetValue(W.Documents.TextElement.ForegroundProperty,Design.Get("Text.Primary"));
    }
    void Reset(string title){
        foreach(var p in body.Children.OfType<C.DockPanel>().SelectMany(x=>x.Children.OfType<C.PasswordBox>()))p.Clear();
        actions.Children.Clear();actions.Visibility=W.Visibility.Collapsed;
        body.Children.Clear();scroll.ScrollToTop();LabelText(title,23);
    }
    internal void Locked(){Reset(T("Сеанс завершён","Session ended"));if(!running)Close();}
    void LabelText(string text,int size=14){
        body.Children.Add(new C.TextBlock{Text=text,FontSize=size,FontWeight=size>15?W.FontWeights.SemiBold:W.FontWeights.Normal,
            TextWrapping=W.TextWrapping.Wrap,Margin=new W.Thickness(0,size>20?0:size>14?10:4,0,3)});
    }
    C.WrapPanel Row(){var row=new C.WrapPanel();body.Children.Add(row);return row;}
    void Add(C.WrapPanel row,string title,Action click,bool primary=false){
        var b=Dashboard.ActionButtonBase(title,primary);
        b.Margin=new W.Thickness(0,4,6,2);
        b.Content=new C.TextBlock{Text=title,FontSize=14,FontWeight=W.FontWeights.SemiBold,Margin=new W.Thickness(0,2,0,2)};
        b.Click+=delegate{click();};row.Children.Add(b);
    }
    U InputField<U>(string name,U box) where U:C.Control{
        var line=new C.DockPanel{Margin=new W.Thickness(0,7,0,0)};
        line.Children.Add(new C.TextBlock{Text=name,FontSize=14,Width=174,VerticalAlignment=W.VerticalAlignment.Center,TextWrapping=W.TextWrapping.Wrap});
        box.FontSize=14;box.Padding=new W.Thickness(10,6,10,6);box.MinHeight=36;
        W.Automation.AutomationProperties.SetName(box,name);
        box.SetResourceReference(C.Control.BackgroundProperty,"Bg.Window");
        box.SetResourceReference(C.Control.ForegroundProperty,"Text.Primary");
        box.BorderThickness=new W.Thickness(0);Design.Focus(box);
        line.Children.Add(box);body.Children.Add(line);return box;
    }
    C.ComboBox Choices(string label,params string[] items)=>InputField(label,new C.ComboBox{ItemsSource=items,SelectedIndex=0});
    readonly W.Media.RotateTransform spin=new W.Media.RotateTransform();
    readonly C.TextBlock phase=new C.TextBlock{FontSize=19,FontWeight=W.FontWeights.SemiBold,TextAlignment=W.TextAlignment.Center,Margin=new W.Thickness(0,20,0,8)};
    readonly C.TextBlock guidance=new C.TextBlock{FontSize=14,TextAlignment=W.TextAlignment.Center,TextWrapping=W.TextWrapping.Wrap,LineHeight=22};
    readonly C.StackPanel waiting=new C.StackPanel{VerticalAlignment=W.VerticalAlignment.Center,Visibility=W.Visibility.Collapsed};
    void PrepareWait(C.DockPanel root){
        var ring=new W.Shapes.Ellipse{Width=42,Height=42,StrokeThickness=4,StrokeDashArray=new W.Media.DoubleCollection{22,12},
            StrokeDashCap=W.Media.PenLineCap.Round,RenderTransformOrigin=new W.Point(.5,.5),RenderTransform=spin};
        ring.SetResourceReference(W.Shapes.Shape.StrokeProperty,"Accent");
        guidance.SetResourceReference(C.TextBlock.ForegroundProperty,"Text.Secondary");
        waiting.Children.Add(ring);waiting.Children.Add(phase);waiting.Children.Add(guidance);
        var layer=new C.Grid();layer.Children.Add(scroll);layer.Children.Add(waiting);root.Children.Add(layer);
    }
    void ShowWait(string message,bool writing){
        notice.Text="";
        scroll.Visibility=W.Visibility.Collapsed;
        waiting.Visibility=W.Visibility.Visible;
        if(W.SystemParameters.ClientAreaAnimation&&!spin.HasAnimatedProperties)
            spin.BeginAnimation(W.Media.RotateTransform.AngleProperty,new W.Media.Animation.DoubleAnimation(0,360,TimeSpan.FromSeconds(1)){
                RepeatBehavior=W.Media.Animation.RepeatBehavior.Forever});
        Design.Announce(phase,message);
        guidance.Text=writing?T("Не извлекайте YubiKey.\nЕсли индикатор мигает, коснитесь ключа.","Keep your YubiKey connected.\nTouch it if the light flashes."):"";
    }
    void EndWait(){
        spin.BeginAnimation(W.Media.RotateTransform.AngleProperty,null);
        waiting.Visibility=W.Visibility.Collapsed;scroll.Visibility=W.Visibility.Visible;
    }
    void Scan()=>Execute(new {op="scan"},new[]{new byte[0],new byte[0],new byte[0]},true);
    async void Execute(object request,byte[][] values,bool scan,bool creating=false){
        if(running)return;
        running=true;body.IsEnabled=false;ErrorStyle(false);
        try{
            ShowWait(scan?T("Читаю карту…","Reading card…"):creating?T("Создаю ключ и сертификат…","Creating key and certificate…"):T("Записываю изменения…","Writing changes…"),!scan);
            Reply outcome=null;
            var reply=await Run(async ()=>{
                try{
                    var response=await Task.Run(()=>Call(request,values));
                    if(scan)return response;
                    outcome=response;
                }finally{
                    foreach(var v in values)Array.Clear(v,0,v.Length);
                }
                ShowWait(T("Обновляю список ключей…","Refreshing keys…"),false);
                return await Task.Run(()=>Call(new {op="scan"},new[]{new byte[0],new byte[0],new byte[0]}));
            });
            if(outcome!=null){ErrorStyle(outcome.result!="ok");notice.Text=MessageFor(outcome);}
            else notice.Text="";
            devices=reply.cards??Array.Empty<Card>();
            card=devices.FirstOrDefault(x=>x.serial==(card?.serial??initialSerial))??devices.FirstOrDefault();
            if(reply.failed||reply.result!="scan")ErrorStyle(true);
            if(reply.failed||reply.result!="scan")notice.Text+=" "+T("Карта занята или недоступна. Требуется поддержка метаданных PIV (5.3+).","Cannot read card. PIV metadata required (5.3+).");
            Home();
        }catch{
            devices=Array.Empty<Card>();card=null;Home();ErrorStyle(true);
            notice.Text=T("Нет ответа. Проверьте состояние карты перед повтором. Требуется Python 3.15 с yubikey-manager.","No response. Check card before retrying. Python 3.15 with yubikey-manager required.");
        }finally{
            foreach(var v in values)Array.Clear(v,0,v.Length);
            EndWait();running=false;body.IsEnabled=true;
        }
    }
    static string MessageFor(Reply r){
        switch(r.result){
            case "ok":return T("Изменения записаны на карту.","Changes written to card.");
            case "puk":return T("Неверный PUK-код. Осталось попыток: ","Incorrect PUK. Attempts left: ")+r.tries;
            case "pin":return T("Неверный PIN-код. Осталось попыток: ","Incorrect PIN. Attempts left: ")+r.tries;
            case "partial":return T("Ключ есть. Проверьте сертификат. Если он отсутствует, создайте его отдельно.","Key present. Check certificate and create it separately if missing.");
            case "partialDelete":return T("Ключ удалён, но сертификат остался.","Key deleted, certificate remains.");
            case "protected":return T("Сначала измените режим производного ключа управления в ykman.","Change derived management key mode in ykman first.");
            case "same":return T("Новый ключ совпадает с текущим. Сгенерируйте другой.","Generate a different management key.");
            case "partialManagement":return T("Не удалось подтвердить смену ключа управления. Сохраните оба ключа и проверьте состояние карты перед повтором.","Management key update unconfirmed. Keep both keys and check the card before retrying.");
            case "busy":return T("Не удалось открыть карту. Проверьте подключение и закройте другие программы, использующие PIV.","Cannot open card. Check connection and close other PIV applications.");
            case "changed":return T("Карта или слот изменились. Проверьте выбор.","Card or slot changed. Check selection.");
            case "format":return T("Проверьте длину и формат полей.","Check field lengths and format.");
            default:return T("Операция не подтверждена. Проверьте карту и ключ управления перед повтором.","Operation unconfirmed. Check card and management key before retrying.");
        }
    }
    #if STORAGE_TESTS
    internal void CheckViews(){
        card=new Card{serial="5555",version="5.7",modern=true,aes=true,mgmt="AES256",pin=3,puk=3,slots=new[]{"9A","9C","9D","9E"}.Select(id=>new Slot{id=id,algo="ED25519",pin="ONCE",touch="NEVER",cert=true}).ToArray()};
        devices=new[]{card};Find=_=>new Identity{Name="Example SSH"};EnabledKey=_=>true;
        Home();
        void Layout(string page="home"){
            surface.Measure(new W.Size(PanelWidth,PanelHeight));
            surface.Arrange(new W.Rect(0,0,PanelWidth,PanelHeight));surface.UpdateLayout();Console.WriteLine(page+" "+scroll.ExtentHeight+" / "+scroll.ViewportHeight);
            if(scroll.ExtentHeight>scroll.ViewportHeight+1)throw new InvalidOperationException("PIV layout "+page);
            var bmp=new W.Media.Imaging.RenderTargetBitmap(PanelWidth,PanelHeight,96,96,W.Media.PixelFormats.Pbgra32);
            bmp.Render(surface);var png=new W.Media.Imaging.PngBitmapEncoder();png.Frames.Add(W.Media.Imaging.BitmapFrame.Create(bmp));
            using(var output=File.Create("obj/piv-"+page+".png"))png.Save(output);
        }
        Layout();
        foreach(var op in new[]{"PIN","PUK","unblock","management","create","delete","repair"}){
            Edit(op,op=="create"?"Создать ключ":op=="management"?"Сменить ключ управления":op,op=="create"||op=="repair"||op=="delete"?card.slots[0]:null);Layout(op);
        }
        Edit("management","Сменить ключ управления",null);
        var fields=body.Children.OfType<C.DockPanel>().SelectMany(line=>line.Children.OfType<C.PasswordBox>()).ToArray();
        var selector=body.Children.OfType<C.DockPanel>().SelectMany(line=>line.Children.OfType<C.ComboBox>()).Single();
        var generate=body.Children.OfType<C.WrapPanel>().Single().Children.OfType<C.Button>().Single();
        foreach(string type in new[]{"TDES","AES128","AES192","AES256"}){
            selector.SelectedItem=type;
            using(var empty=fields[2].SecurePassword)if(empty.Length!=0)throw new Exception("Stale generated key");
            generate.RaiseEvent(new W.RoutedEventArgs(C.Button.ClickEvent));
            var first=Read(fields[2]);var second=Read(fields[3]);
            try{if(!ValidKey(first,type)||!first.SequenceEqual(second))throw new Exception("Generator form");}
            finally{Array.Clear(first,0,first.Length);Array.Clear(second,0,second.Length);}
            string random=GenerateKey(type);
            if(random.Length!=HexLength(type)||!random.All(Uri.IsHexDigit))throw new Exception("Invalid generated key");
        }
        var actual=card;
        card=devices[0]=new Card{serial="5555",version="5.7",modern=true,aes=true,mgmt="AES192",pin=3,puk=3,pinDefault=true,pukDefault=true,factory=true,slots=actual.slots.Select(x=>new Slot{id=x.id,algo=""}).ToArray()};
        if(SetupAdvice(card)==null||SetupAdvice(actual)!=null)throw new Exception("Setup hint");
        Find=_=>null;Home();Layout("factory");
        card=devices[0]=actual;
        Reset("");ShowWait("Создаю ключ и сертификат…",true);Layout("wait");EndWait();
        if(spin.HasAnimatedProperties||waiting.IsVisible)throw new Exception("Wait indicator still active");
        Home();Layout();
        // Exercise the real wait panel with a slow stand-in and no card commands.
        Run=async unused=>{
            await Task.Run(()=>System.Threading.Thread.Sleep(900));
            return new Reply{result="scan",cards=devices};
        };
        Opacity=0;ShowInTaskbar=false;Show();Application.DoEvents();
        var elapsed=Stopwatch.StartNew();
        int frames=0;double angle=spin.Angle;
        while(running&&elapsed.ElapsedMilliseconds<4000){
            Application.DoEvents();
            if(spin.Angle!=angle){angle=spin.Angle;frames++;}
            System.Threading.Thread.Sleep(10);
        }
        Console.WriteLine("Wait animation samples: "+frames);
        if(running||spin.HasAnimatedProperties||(W.SystemParameters.ClientAreaAnimation&&frames<3))
            throw new Exception("Wait indicator stalled");
        Hide();
    }
    #endif
    void Home(){
        Reset(T("Управление PIV","Manage PIV"));
        var row=Row();
        if(card!=null){
            var select=new C.ComboBox{ItemsSource=devices,SelectedItem=card,Width=350,MinHeight=36,FontSize=14,Margin=new W.Thickness(0,6,10,2)};
            select.SelectionChanged+=delegate{if(select.SelectedItem is Card x){card=x;notice.Text="";Home();}};
            row.Children.Add(select);
        }
        Add(row,T("Обновить","Refresh"),Scan);
        if(card==null){LabelText(T("Подключите YubiKey с включённым PIV и нажмите «Обновить».","Connect a PIV-enabled YubiKey and click Refresh."));return;}
        if(SetupAdvice(card) is string advice){
            var tip=new C.TextBlock{Text=advice,TextWrapping=W.TextWrapping.Wrap,FontSize=13,Padding=new W.Thickness(10,6,10,6)};
            tip.SetResourceReference(C.TextBlock.ForegroundProperty,"Warning.Fg");
            tip.SetResourceReference(C.TextBlock.BackgroundProperty,"Warning.Bg");
            body.Children.Add(tip);
        }
        foreach(var slot in card.slots){
            var k=Find("YubiKey "+card.serial+" · "+slot.id);
            var exists=slot.algo!="";
            var line=new C.DockPanel{Margin=new W.Thickness(0,2,0,0)};
            row=new C.WrapPanel{VerticalAlignment=W.VerticalAlignment.Center};
            C.DockPanel.SetDock(row,C.Dock.Right);line.Children.Add(row);
            var heading=new C.StackPanel{VerticalAlignment=W.VerticalAlignment.Center,Margin=new W.Thickness(0,0,8,0)};
            var name=slot.id+"   "+(exists?slot.algo:slot.cert?T("Только сертификат","Certificate only"):T("Свободен","Empty"))+(k==null?"":"   ·   "+k.Name);
            heading.Children.Add(new C.TextBlock{Text=name,ToolTip=name,FontSize=14,FontWeight=W.FontWeights.SemiBold,TextTrimming=W.TextTrimming.CharacterEllipsis});
            if(exists){
                var policy=new C.TextBlock{Text="PIN "+slot.pin+"  ·  Touch "+slot.touch,FontSize=12,TextTrimming=W.TextTrimming.CharacterEllipsis};
                policy.ToolTip=policy.Text;
                policy.SetResourceReference(C.TextBlock.ForegroundProperty,"Text.Secondary");
                heading.Children.Add(policy);
            }
            line.Children.Add(heading);body.Children.Add(line);
            if(k!=null&&slot.cert&&exists)Add(row,EnabledKey(k)?T("Отключить в агенте","Disable in agent"):T("Добавить в агент","Add to agent"),()=>{Toggle(k);Home();});
            if(!slot.cert)ActionButton(row,exists?"repair":"create",exists?T("Создать сертификат","Create certificate"):T("Создать ключ","Create key"),slot,true);
            if(exists&&card.modern)ActionButton(row,"delete",T("Удалить с карты","Delete from card"),slot);
        }
        if(!card.modern&&card.slots.Any(s=>s.algo!=""))LabelText(T("Удаление ключей доступно с прошивки 5.7.","Key deletion requires firmware 5.7."));

        string Factory(bool b)=>b?T(" (заводской)"," (default)"):"";
        LabelText(T("Осталось попыток","Attempts left")+"   PIN "+card.pin+Factory(card.pinDefault)+"   ·   PUK "+card.puk+Factory(card.pukDefault));
        if(!card.factory||SetupAdvice(card)==null)LabelText(T("Ключ управления","Management key")+"   "+card.mgmt+Factory(card.factory)+(card.stored?T(" · защищён PIN"," · PIN protected"):""));
        row=Row();
        if(card.pin>0)ActionButton(row,"PIN",T("Сменить PIN","Change PIN"));
        if(card.puk>0){
            ActionButton(row,"PUK",T("Сменить PUK","Change PUK"));
            ActionButton(row,"unblock",T("Сбросить PIN по PUK","Reset PIN via PUK"));
        }
        ActionButton(row,"management",T("Сменить ключ управления","Change management key"));
        PaintPanel();
    }
    void ActionButton(C.WrapPanel row,string op,string title,Slot slot=null,bool primary=false)=>Add(row,title,()=>Edit(op,title,slot),primary);
    static byte[] Read(C.PasswordBox box){
        if(box==null)return Array.Empty<byte>();
        using(var buffer = box.SecurePassword){
            var ptr=Marshal.SecureStringToGlobalAllocUnicode(buffer);
            try{
                var a=new byte[buffer.Length];
                for(int i=0;i<a.Length;i++){
                    int ch=Marshal.ReadInt16(ptr,i*2);
                    a[i]=(byte)(ch>=33&&ch<=126?ch:63);
                }
                return a;
            }finally{Marshal.ZeroFreeGlobalAllocUnicode(ptr);}
        }
    }
    void Edit(string op,string title,Slot slot){
        ErrorStyle(false);notice.Text="";Reset(title);
        string target="YubiKey #"+card.serial+"   "+slot?.id;
        if(op=="management"){ManagementForm(title);return;}
        LabelText(target,17);
        bool create=op=="create",sign=create||op=="repair",admin=slot!=null;
        C.ComboBox algo=null,pin=null,touch=null;
        C.TextBox cn=null;
        C.PasswordBox old=null,mg=null,next=null,repeat=null;
        C.PasswordBox Password(string label,int length)=>InputField(label,new C.PasswordBox{MaxLength=length});
        if(sign)cn=InputField(T("Имя ключа (CN)","Key name (CN)"),new C.TextBox{Text="SSH "+slot.id,MaxLength=64});
        if(create){
            algo=Choices(T("Алгоритм","Algorithm"),card.modern?new[]{"ED25519","ECCP256"}:new[]{"ECCP256"});
            pin=Choices(T("Политика PIN","PIN policy"),"ONCE","ALWAYS");
            void Hint(C.ComboBox option,string[] text){
                var hint=new C.TextBlock{FontSize=13,TextWrapping=W.TextWrapping.Wrap,Margin=new W.Thickness(0,5,0,0),Text=text[0]};
                hint.SetResourceReference(C.TextBlock.ForegroundProperty,"Text.Secondary");
                option.SelectionChanged+=delegate{if(option.SelectedIndex>=0)hint.Text=text[option.SelectedIndex];};
                body.Children.Add(hint);
            }
            Hint(pin,new[]{T("ONCE — ввод PIN при первом использовании в сеансе карты.","ONCE — enter the PIN on first use in a card session."),T("ALWAYS — ввод PIN перед каждой подписью.","ALWAYS — enter the PIN for every signature.")});
            touch=Choices(T("Политика касания","Touch policy"),"NEVER","ALWAYS","CACHED");
            Hint(touch,new[]{T("NEVER — касание не требуется.","NEVER — no touch required."),T("ALWAYS — касайтесь карты для каждой подписи.","ALWAYS — touch for every signature."),T("CACHED — повторное касание потребуется через 15 секунд.","CACHED — touch again after 15 seconds.")});
        }
        if(op=="PIN"&&card.pinDefault)LabelText(T("Заводской PIN — 123456.","Default PIN is 123456."));
        if(op=="PUK"&&card.pukDefault)LabelText(T("Заводской PUK — 12345678.","Default PUK is 12345678."));
        if(!admin||sign||card.stored)old=Password(T("Текущий ","Current ")+(op=="PUK"||op=="unblock"?"PUK":"PIN"),8);
        if(admin){
            if(card.factory)LabelText(T("Будет использован заводской ключ управления.","The factory management key will be used."));
            else if(!card.stored)mg=Password(T("Ключ управления (hex) ","Management key (hex) ")+card.mgmt,64);
        }
        if(!admin){
            string name=(op=="PUK"?"PUK":"PIN")+T(" · 6–8 цифр"," · 6–8 digits");
            next=Password(T("Новый ","New ")+name,8);repeat=Password(T("Повторите ввод","Repeat"),8);
        }
        actions.Visibility=W.Visibility.Visible;
        var row=actions;Add(row,T("Назад","Back"),Home);
        Add(row,title,()=>{
            var values=new[]{Read(old),Read(next),Read(mg)};
            var check=Read(repeat);
            bool sent=false;
            try{
                if(!values[1].SequenceEqual(check)||(old!=null&&values[0].Length==0)||(next!=null&&values[1].Length==0)||(mg!=null&&values[2].Length==0)){
                    ErrorStyle(true);notice.Text=T("Заполните поля и проверьте повторный ввод.","Complete fields and check repeated value.");return;
                }
                string message=target;
                if(create&&SetupAdvice(card) is string advice)message+="\n"+advice;
                if(sign)message+="\nCN="+cn.Text.Trim()+"\n"+(create?algo.Text+" · PIN "+pin.Text+" · Touch "+touch.Text+"\n":"")+T("Карта подпишет самоподписанный сертификат на 10 лет.","Card will sign a self-signed certificate valid for 10 years.");
                if(op=="delete")message+=T("\nПриватный ключ и сертификат будут удалены безвозвратно. Убедитесь, что есть другой способ входа. Для подтверждения введите ","\nPermanently deletes key and certificate. Ensure alternative access. Type ")+slot.id;
                using(var confirm=new Alert(title,message,title,op=="delete"?slot.id:null)){
                    if(confirm.ShowDialog(this)!=DialogResult.OK||!Visible||!Desktop.IsInteractive())return;
                }
                var request=new {op,serial=card.serial,slot=slot?.id,stamp=slot?.stamp,card.factory,cn=cn?.Text.Trim(),algo=algo?.Text,pin=pin?.Text,touch=touch?.Text};
                Reset(title);sent=true;Execute(request,values,false,create);
            }finally{
                Array.Clear(check,0,check.Length);
                if(!sent)foreach(var v in values)Array.Clear(v,0,v.Length);
            }
        },true);
        PaintPanel();
    }
}
