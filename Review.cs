#if STORAGE_TESTS
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Forms.Integration;
using Forms=System.Windows.Forms;
internal sealed partial class Dashboard {
    static void Picture(Forms.Form f,string name){
        if(int.Parse(name.Substring(0,2))<50&&File.Exists("obj/ui-review/"+name+"-"+(Dark?"dark":"light")+"-100.png"))return;
        if(!f.Visible){f.Opacity=0;f.ShowInTaskbar=false;f.Show();}
        Forms.Application.DoEvents();System.Threading.Thread.Sleep(165);Forms.Application.DoEvents();
        var root=(FrameworkElement)f.Controls.OfType<ElementHost>().Single().Child;
        root.UpdateLayout();
        var dir="obj/ui-review/";Directory.CreateDirectory(dir);
        foreach(int percent in new[]{100,150}){
            double s=percent/100d;
            var bmp=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth*s),(int)Math.Ceiling(root.ActualHeight*s),96*s,96*s,PixelFormats.Pbgra32);
            var v=new DrawingVisual();
            using(var g=v.RenderOpen()){
                var r=new Rect(0,0,root.ActualWidth,root.ActualHeight);
                g.DrawRectangle(Design.Get("Bg.Card"),null,r);
                g.DrawRectangle(new VisualBrush(root),null,r);
            }
            bmp.Render(v);var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
            using(var stream=File.Create(dir+name+"-"+(Dark?"dark":"light")+"-"+percent+".png"))enc.Save(stream);
        }
    }
    static System.Collections.Generic.IEnumerable<DependencyObject> Walk(DependencyObject node){
        yield return node;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
            foreach(var child in Walk(VisualTreeHelper.GetChild(node,i)))yield return child;
    }
    static KeyList FindList(DependencyObject node){
        if(node is KeyList list)return list;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){
            var found=FindList(VisualTreeHelper.GetChild(node,i));if(found!=null)return found;
        }
        return null;
    }
    static void CaptureReview(Dashboard d,Settings c,FileEntry file){
        if(Alert.Matches("Home","home")||Alert.Matches("Home","")||Alert.Matches("Home","Home ")||!Alert.Matches("Home","Home"))throw new Exception("Delete guard");
        if(Local("Cancel")!="Отмена"||en.GetString("Cancel")!="Cancel")throw new Exception("Localization");
        foreach(var theme in new[]{1,2}){
            c.Options.Theme=theme;d.ApplyTheme(theme==2);
            d.Navigate(1);Picture(d,"00-theme");
            d.Navigate(0);Picture(d,"00-baseline");
            var demo=d.keys.ToArray();var work=demo[0];
            PinDialog.Account="demo";
            foreach(var path in new[]{@"C:\Windows\System32\OpenSSH\ssh.exe",null,@"C:\Demo\client.exe"}){
                PinDialog.Client=path;
                using(var sign=new PinDialog("Work",hardware:work)){
                    Picture(sign,path==null?"02-pageant":path.Contains("Demo")?"03-unsigned":"01-openssh");
                    if(sign.Visible&&sign.SignatureOverflow>0)throw new Exception("Signature overflow "+sign.SignatureOverflow);
                }
            }
            PinDialog.Client=@"C:\Program Files\OpenSSH\"+string.Concat(Enumerable.Repeat(@"Client tools\",16))+"ssh.exe";
            using(var sign=new PinDialog(new string('W',90),hardware:work)){
                Picture(sign,"51-signature-warning");
                Console.WriteLine("Signature warning overflow: "+sign.SignatureOverflow);
                if(sign.SignatureOverflow>0&&sign.Height<Forms.Screen.FromControl(sign).WorkingArea.Height-20)throw new Exception("Warning clipped");
            }
            PinDialog.Client=PinDialog.Account=null;
            using(var pin=new PinDialog("Work")){pin.PrepareRetry(2,3,true);Picture(pin,"04-pin-error");}
            using(var alert=new Alert("Удалить «Home»?","Будет удалена защищённая копия · Windows DPAPI\n"+Settings.Fingerprint(file.Blob)+"\n\nРезервная копия не подтверждена. Без неё ключ нельзя будет восстановить. Для удаления введите точное имя ключа.\nHome","Удалить ключ","Home","Указать копию…"))Picture(alert,"05-delete");
            using(var alert=new Alert("Удалить «Home»?","Будет удалена защищённая копия · Windows DPAPI\n"+Settings.Fingerprint(file.Blob)+"\n\nРезервная копия проверена. Ключ можно добавить заново.\nC:\\Demo\\home","Удалить ключ"))Picture(alert,"06-backup");
            using(var wait=new ProviderWait("Home",false))Picture(wait,"07-wait");
            using(var wait=new ProviderWait("5555",true))Picture(wait,"08-touch");
            using(var clear=new Alert("Удалить 4 события журнала?","Отменить нельзя.","Очистить",null,"Сначала экспортировать"))Picture(clear,"15-clear");
            d.Ready=k=>k.File!=null;
            d.State=k=>d.Paused?"Пауза":k.File==null?"Нужен PIN":"До блокировки Windows";
            d.Populate(demo,c);Picture(d,"09-keys");
            var size=d.ClientSize;d.ClientSize=d.LogicalSize(800,560);d.Build();Picture(d,"14-compact");d.ClientSize=size;d.Build();
            d.Paused=true;d.Build();Picture(d,"10-paused");
            d.Paused=false;d.Populate(demo.Skip(1),c);Picture(d,"11-missing");
            foreach(int n in new[]{10,50}){
                d.Populate(demo.Concat(Enumerable.Range(2,n-2).Select(i=>new FileEntry{Name=i==2?"Work":i==3?new string('W',90):"Demo "+i,Blob=BitConverter.GetBytes(i),Mode=Storage.Dpapi}.Identity)),c);
                Picture(d,n==10?"12-many":"13-fifty");
                var list=FindList((DependencyObject)d.host.Child);
                if(list==null||list.Items.Count!=n||n==50&&list.ItemContainerGenerator.ContainerFromIndex(49)!=null)throw new Exception("Virtualization");
                d.search="Home";d.refreshFilter();if(list.Items.Count!=1)throw new Exception("Search");
                d.search="";d.keyFilter=4;d.refreshFilter();if(list.Items.Count!=1)throw new Exception("Filter");
                d.keyFilter=0;
            }
            d.Populate(demo,c);
            work.Meta="PIN Once · Touch Never";d.editing=work;d.Build();Picture(d,"16-access-piv");
            d.Discard();d.editing=file.Identity;d.Build();d.draft.Rule.Apps=@"C:\Windows\System32\OpenSSH\ssh.exe";d.draft.Rule.SleepOverride=true;d.Build();Picture(d,"17-access-file");
            d.lastScroll.ScrollToBottom();Picture(d,"18-overrides");d.Discard();
            d.Navigate(2);Picture(d,"19-security");
            d.Navigate(3);Picture(d,"20-connections");d.Devices=new[]{"YubiKey · 5555 · FW 5.7","YubiKey · 6666 · FW 5.8"};
            d.Navigate(4);Picture(d,"21-device");
            d.SelectedSerial="6666";d.Build();Picture(d,"50-second-device");
            d.SelectedSerial=null;d.Devices=Array.Empty<string>();
            d.Navigate(5);Picture(d,"22-activity");d.filter="not-found";d.Build();Picture(d,"23-empty");d.ResetLog();
            c.Options.Language=1;d.Navigate(3);Picture(d,"24-connections-en");
            d.Navigate(5);Picture(d,"25-activity-en");
            d.Navigate(0);d.editing=file.Identity;d.Build();Picture(d,"26-access-en");d.Discard();
            c.Options.Language=0;
            PinDialog.Client=@"C:\Windows\System32\OpenSSH\ssh.exe";PinDialog.Details=new PipeClient(4321,PinDialog.Client,"Microsoft Windows");
            using(var sign=new PinDialog("Work",hardware:work))Picture(sign,"27-pipe-pid");
            PinDialog.Client=null;PinDialog.Details=null;
            d.Navigate(0);
            using(var pin=new PinDialog("Work")){pin.PrepareRetry(1,3,true);Picture(pin,"28-pin-last");}
            using(var save=new Alert(Local("V21_Save_changes"),Local("V21_Unsaved_changes")+"2",Local("V21_Save"),null,Local("V21_Discard"),Local("V21_Stay")))Picture(save,"29-draft");
            using(var hello=new KeyOptions("Demo",new FileEntry{Mode=Storage.Hello,Until=Lifetime.Windows})){
                Picture(hello,"50-storage");
                var panel=(System.Windows.Controls.Border)hello.Controls.OfType<ElementHost>().Single().Child;
                var buttons=Walk(panel).OfType<System.Windows.Controls.Button>().Where(b=>b.Content as string=="OK").Single();
                var combos=Walk(panel).OfType<System.Windows.Controls.ComboBox>().ToArray();
                foreach(Storage storage in Enum.GetValues(typeof(Storage)))
                foreach(Lifetime term in Enum.GetValues(typeof(Lifetime))){
                    combos[0].SelectedIndex=(int)storage;combos[1].SelectedIndex=(int)term;
                    Forms.Application.DoEvents();System.Threading.Thread.Sleep(35);Forms.Application.DoEvents();panel.UpdateLayout();
                    double gap=panel.ActualHeight-buttons.TranslatePoint(new Point(0,buttons.ActualHeight),panel).Y;
                    if(gap<16||gap>20)throw new Exception("Button gap "+gap+" "+storage+" "+term);
                }
                Console.WriteLine("Storage dialog: 32 layouts OK");
            }
            using(var memory=new KeyOptions("Demo",new FileEntry{Mode=Storage.Session,Until=Lifetime.Windows}))Picture(memory,"30-memory");
            d.Navigate(0);Forms.Application.DoEvents();
            var preview=FindList((DependencyObject)d.host.Child);
            preview.SelectedIndex=0;
            Picture(d,"31-selection");
            d.Navigate(2);Picture(d,"32-switches");d.Navigate(0);
            d.State=k=>k.File==null?"Нужен PIN":"Windows Hello";d.Ready=k=>false;
            d.Build();Picture(d,"33-centered");
            d.State=k=>k.File==null?"До закрытия сеанса PIV":"Windows Hello";d.Ready=k=>k.File==null;
            d.Build();Forms.Application.DoEvents();
            var activeList=FindList((DependencyObject)d.host.Child);
            activeList.SelectedIndex=1;
            var row=(System.Windows.Controls.ListBoxItem)activeList.ItemContainerGenerator.ContainerFromIndex(1);
            row.ApplyTemplate();
            var outline=(System.Windows.Controls.Border)row.Template.FindName("outline",row);
            if(row.FocusVisualStyle!=null||(!row.IsKeyboardFocused&&!row.IsMouseOver&&outline.BorderBrush!=null))throw new Exception("Stale focus");
            Picture(d,"34-centered-long");
            d.Navigate(3);Picture(d,"35-service");Picture(d,"40-openssh");
            d.ClientSize=d.LogicalSize(800,560);d.Build();Picture(d,"41-openssh-small");
            d.ClientSize=size;d.Navigate(0);
            Picture(d,"39-logo");
            Picture(d,"42-copy");
            Forms.Application.DoEvents();
            var listView=FindList((DependencyObject)d.host.Child);
            var first=(System.Windows.Controls.ListBoxItem)listView.ItemContainerGenerator.ContainerFromIndex(0);
            void CheckCopy(string caption,string expected){
                var button=Walk(first).OfType<System.Windows.Controls.Button>().Single(x=>System.Windows.Automation.AutomationProperties.GetName(x)==Local(caption));
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                if(d.copiedPreview!=expected)throw new Exception("Copy value");
                if(caption=="CopyPublic"&&((System.Windows.Controls.TextBlock)((System.Windows.Controls.ToolTip)button.ToolTip).Content).Text!=expected)throw new Exception("Tooltip");
            }
            CheckCopy("CopyHash",Settings.Fingerprint(work.Blob));
            CheckCopy("CopyPublic",work.Algorithm+" "+Convert.ToBase64String(work.Blob)+" "+work.Name);
            d.until=DateTime.MinValue;
            Console.WriteLine("Fingerprint, public key and tooltip OK");
            d.Navigate(3);d.pipeDraft="openssh-ssh-agent-work";d.Build();Picture(d,"43-save");Picture(d,"45-connections");d.Discard();
            d.Devices=new[]{"YubiKey · 5555"};d.Navigate(4);d.lastScroll.ScrollToBottom();Picture(d,"44-dll");Picture(d,"46-policy");d.Devices=Array.Empty<string>();
            d.Navigate(0);
            c.Disabled.Add(file.Identity.SelectionId);d.Build();Picture(d,"47-disabled");
            c.Disabled.Remove(file.Identity.SelectionId);
            d.Populate(demo.Skip(1),c);Picture(d,"48-absent");
            d.ForgetDisconnected(d.missing.Single());d.Populate(demo.Skip(1),c);
            if(d.missing.Any()||d.remembered.Any())throw new Exception("Stale missing key");
            d.Populate(demo,c);
            if(d.keys.Count!=2||d.missing.Any())throw new Exception("Reinsert");
            d.Devices=new[]{"YubiKey · 6666 · FW 5.7"};
            d.Populate(demo.Skip(1),c);
            if(d.missing.Count!=1)throw new Exception("Other device must preserve missing key");
            d.Devices=new[]{"YubiKey · 5555 · FW 5.7"};
            d.Populate(demo.Skip(1),c);
            if(d.missing.Any()||d.remembered.Any())throw new Exception("Deleted key on connected device");
            d.Devices=Array.Empty<string>();d.Populate(demo.Skip(1),c);
            if(d.missing.Any())throw new Exception("Deleted key reappeared");
            d.Populate(demo,c);
            var savedRows=Audit.Rows.ToArray();Audit.Rows.Clear();
            Audit.Add("Lock","—","Idle");
            Audit.Add("Agent","—","Resumed");
            Audit.Add("SSH","Orbit · Home","Cancelled","OpenSSH","ssh.exe");
            Audit.Add("PIN","Atlas · Work","Incorrect:2");
            Audit.Add("SSH","Studio · Test","Timeout","Pageant");
            Audit.Add("SSH","Atlas · Work","OK","OpenSSH",@"PID 1234 · C:\Windows\System32\OpenSSH\ssh.exe · Microsoft Windows");
            Audit.Add("SSH","Lab · Deploy","Restricted","OpenSSH",@"PID 2345 · C:\Demo\Downloads\ssh.exe · unsigned");
            d.period=1;d.Navigate(5);Picture(d,"36-journal");Picture(d,"49-aligned");
            var firstRow=(System.Windows.Controls.Border)d.content.Children[0];
            if(Math.Abs(d.logHeader.ActualWidth-firstRow.ActualWidth)>1)throw new Exception("Journal width");
            Console.WriteLine("Disconnected key removal, reinsertion and journal alignment OK");
            DismissFailure(LatestFailure());d.RefreshEvents();Picture(d,"37-dismissed");
            d.ClientSize=d.LogicalSize(800,560);d.Build();Picture(d,"38-narrow");d.ClientSize=size;
            Audit.Rows.Clear();Audit.Rows.AddRange(savedRows);d.period=0;d.Navigate(0);
            if(Priority(true,true,true,true)!=Availability.Missing||Priority(false,true,true,true)!=Availability.Paused||Priority(false,false,true,true)!=Availability.Hidden)throw new Exception("Priority");
        }
    }
}
#endif
