#if STORAGE_TESTS
using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows;
internal sealed partial class Dashboard {
    internal static void TestViews(){
        System.Windows.Forms.Application.EnableVisualStyles();
        var c=new Settings();c.Options.Theme=2;
        var f=new FileEntry{Mode=Storage.Dpapi,Until=Lifetime.Once,Name="Home",Blob=new byte[]{1,2,3}};
        using(var d=new Dashboard(c)){
            c.Pipe=c.Pageant=d.PageantActive=d.PipeActive=true;d.State=k=>"Подтверждение каждой подписи";
            d.keys.Add(new Identity{Name="Work",Source="YubiKey 5555 · 9C",Blob=new byte[]{1,2,4}});
            d.keys.Add(f.Identity);
            d.ShowInTaskbar=false;d.Opacity=0;d.Show();
            Audit.Add("SSH","Home","OK","OpenSSH","ssh.exe");
            Audit.Add("SSH","Work","Timeout","Pageant");
            Audit.Add("PIN","Work","Incorrect");
            Audit.Rows.Add("2026-01-02 11:22:33\tSSH\tHome\tOK");
            using(var error=new Alert("Неверный PIN-код YubiKey",new PinFailure(false).Message)){error.Opacity=0;error.Show();Render(error,"error");}
            ModelChecks(d,f);CaptureReview(d,c,f);
            for(int i=0;i<6;i++){d.Navigate(i);Render(d,"page"+i);}
            d.Navigate(2);System.Windows.Forms.Application.DoEvents();d.lastScroll.ScrollToBottom();
            d.lastScroll.UpdateLayout();
            if(d.lastScroll.VerticalOffset<1)throw new Exception("Scroll");
            d.Build();System.Windows.Forms.Application.DoEvents();
            if(d.lastScroll.VerticalOffset<1)throw new Exception("Restore scroll");
            d.Navigate(0);d.editing=d.keys[0];d.Build();Render(d,"pivAccess");d.Discard();d.editing=f.Identity;d.Build();Render(d,"access");
            c.Options.Theme=1;d.ApplyTheme(false);d.Navigate(0);Render(d,"light");
            c.Options.Theme=2;d.ApplyTheme(true);
            using(var opts=new KeyOptions("Home",f)){opts.Opacity=0;opts.Show();Render(opts,"opts");
                var panel=(System.Windows.Controls.Border)opts.Controls.OfType<ElementHost>().Single().Child;
                var combo=((System.Windows.Controls.StackPanel)panel.Child).Children.OfType<System.Windows.Controls.ComboBox>().First();
                combo.IsDropDownOpen=true;System.Windows.Forms.Application.DoEvents();
                var popup=(System.Windows.Controls.Primitives.Popup)combo.Template.FindName("PART_Popup",combo);
                var border=(System.Windows.Controls.Border)popup.Child;
                if(!popup.IsOpen||border.Background==null||border.ActualWidth<100)throw new Exception("Dropdown");
                combo.SelectedIndex=1;combo.IsDropDownOpen=false;
                if(opts.Mode!=Storage.Session)throw new Exception("Selection");
                Console.WriteLine("Dropdown and scrolling OK");}
            using(var pin=new PinDialog("Work")){pin.Opacity=0;pin.Show();Render(pin,"pin2");}
            using(var sign=new PinDialog("Home",confirmation:f)){sign.Opacity=0;sign.Show();Render(sign,"sign2");}
        }
        var blob=new byte[]{1,2,3};
        var test=new Identity{Source="Test",Name="Test",Blob=blob};
        var rules=c.Options.Rules;var policy=new Policy();rules[test.SelectionId]=policy;
        bool Allowed(string x)=>Agent.CanOffer(c.Options,test,x);
        if(!Allowed(null)||!Allowed("ssh"))throw new Exception("defaults");
        policy.NoPipe=true;if(Allowed("ssh")||!Allowed(null))throw new Exception("pipe");
        policy.NoPipe=false;policy.NoPageant=true;if(Allowed(null)||!Allowed("ssh"))throw new Exception("pageant");
        policy.NoPageant=false;policy.Apps="C:\\test.exe";
        if(Allowed(null)||Allowed("")||Allowed("ssh")||!Allowed("c:\\TEST.exe"))throw new Exception("allowlist");
        policy.AskOutsideList=true;
        if(Allowed(null)||Allowed("")||!Allowed(@"C:\other.exe")||!Agent.OutsideList(policy,@"C:\other.exe")||Agent.OutsideList(policy,@"C:\TEST.exe"))throw new Exception("unlisted");
        policy.NoPipe=true;if(Allowed(@"C:\other.exe"))throw new Exception("unlisted blocked");
        policy.NoPipe=false;policy.AskOutsideList=false;
        using(var stream=new MemoryStream()){
            var serializer=new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(Settings));
            serializer.WriteObject(stream,c);stream.Position=0;
            if(((Settings)serializer.ReadObject(stream)).Options.For(test).Apps!=policy.Apps)throw new Exception("roundtrip");
        }
        var endpoint="YubiPivAgent-test-"+Guid.NewGuid().ToString("N");string client=null;
        using(var pipe=new OpenSshPipe((src,bytes,path)=>{
            if(path.Pid!=System.Diagnostics.Process.GetCurrentProcess().Id)throw new Exception("client PID");client=path.Image;return System.Threading.Tasks.Task.FromResult(new byte[]{12,0,0,0,0});
        },(src,error)=>Console.WriteLine(error),endpoint))
        using(var stream=new System.IO.Pipes.NamedPipeClientStream(".",endpoint,System.IO.Pipes.PipeDirection.InOut)){
            stream.Connect(2000);stream.Write(new byte[]{0,0,0,1,11},0,5);
            var expected=new byte[]{0,0,0,5,12,0,0,0,0};
            foreach(var b in expected)if(stream.ReadByte()!=b)throw new Exception("pipe reply");
            if(string.IsNullOrEmpty(client)||Path.GetFileName(client)!="YubiPivAgent.exe")throw new Exception("client process");
        }
        Console.WriteLine("Pipe request and EXE detection OK");
        Console.WriteLine("Views, channel policy, allowlist, persistence OK");
    }
    static void Render(Form f,string name){
        System.Windows.Forms.Application.DoEvents();
        var root=(FrameworkElement)f.Controls.OfType<ElementHost>().Single().Child;
        root.UpdateLayout();
        var image=new RenderTargetBitmap((int)root.ActualWidth,(int)root.ActualHeight,96,96,PixelFormats.Pbgra32);
        image.Render(root);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using(var stream=File.Create("obj/"+name+".png"))encoder.Save(stream);
    }
}
#endif
