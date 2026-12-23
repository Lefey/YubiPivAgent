using System;
using System.Linq;
using System.Security.Cryptography;
using W=System.Windows;
using C=System.Windows.Controls;
using static Dashboard;

internal sealed partial class CardWindow {
    internal static string SetupAdvice(Card c){
        if(c.slots==null||c.slots.Length==0||c.slots.Any(s=>!string.IsNullOrEmpty(s.algo)))return null;
        var defaults=new[]{c.pinDefault?"PIN":null,c.pukDefault?"PUK":null,c.factory?T("ключ управления","management key"):null}.Where(x=>x!=null);
        string names=string.Join(", ",defaults);
        return names==""?null:T("Перед созданием ключей рекомендуем сменить заводские значения — ","Before creating keys, we recommend changing the factory defaults — ")+names+".";
    }
    static int HexLength(string kind){
        switch(kind){
            case "AES128":return 32;
            case "AES192":case "TDES":return 48;
            case "AES256":return 64;
            default:throw new ArgumentException(nameof(kind));
        }
    }
    static string GenerateKey(string kind){
        var bytes=new byte[HexLength(kind)/2];
        try{
            using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);
            return BitConverter.ToString(bytes).Replace("-","");
        }finally{Array.Clear(bytes,0,bytes.Length);}
    }
    static bool ValidKey(byte[] value,string kind)=>value.Length==HexLength(kind)&&value.All(x=>Uri.IsHexDigit((char)x));
    void ManagementForm(string title){
        var selected=card;
        LabelText("YubiKey #"+selected.serial+"   ·   "+selected.mgmt+(selected.factory?T(" · заводской ключ"," · factory key"):selected.stored?T(" · под защитой PIN"," · PIN protected"):""));
        C.PasswordBox current=null;
        if(!selected.factory&&!selected.stored)
            current=InputField(T("Текущий ключ (hex)","Current key (hex)"),new C.PasswordBox{MaxLength=64});
        var kind=Choices(T("Новый алгоритм","New algorithm"),selected.aes?new[]{"AES256","AES192","AES128","TDES"}:new[]{"TDES"});
        var protect=new C.CheckBox{Content=T("Защитить PIN-кодом","Protect with PIN"),IsChecked=selected.stored,
            FontSize=14,Margin=new W.Thickness(0,8,0,0)};
        protect.SetResourceReference(C.Control.ForegroundProperty,"Text.Primary");
        protect.ToolTip=T("Копия ключа управления хранится на YubiKey. Для управления картой достаточно PIN. Сохраните резервную копию ключа отдельно.","Stores a copy on the YubiKey so you can manage it with your PIN. Keep a separate backup.");
        Design.Focus(protect);body.Children.Add(protect);
        var pin=InputField(T("Текущий PIN","Current PIN"),new C.PasswordBox{MaxLength=8});
        var next=InputField(T("Новый ключ (hex)","New key (hex)"),new C.PasswordBox{MaxLength=64});
        var repeat=InputField(T("Повторите ввод","Repeat key"),new C.PasswordBox{MaxLength=64});
        var controls=Row();
        var counter=new C.TextBlock{FontSize=13,VerticalAlignment=W.VerticalAlignment.Center,Margin=new W.Thickness(4,0,0,0)};
        var display=new C.TextBox{IsReadOnly=true,IsUndoEnabled=false,TextWrapping=W.TextWrapping.Wrap,FontFamily=Design.Mono,
            FontSize=13,Padding=new W.Thickness(8,5,8,5),BorderThickness=new W.Thickness(0),Visibility=W.Visibility.Collapsed};
        display.SetResourceReference(C.Control.ForegroundProperty,"Text.Primary");
        display.SetResourceReference(C.Control.BackgroundProperty,"Bg.Window");
        body.Children.Add(display);
        var keep=new C.CheckBox{Content=T("Новый ключ сохранён в надёжном месте","I saved the new key in a safe place"),FontSize=13,Margin=new W.Thickness(0,7,0,2)};
        keep.SetResourceReference(C.Control.ForegroundProperty,"Text.Primary");Design.Focus(keep);body.Children.Add(keep);
        string Algorithm()=>(string)kind.SelectedItem;
        bool NeedsPin()=>selected.stored||protect.IsChecked==true;
        void Protection(){
            if(!NeedsPin())pin.Clear();
            ((C.DockPanel)pin.Parent).Visibility=NeedsPin()?W.Visibility.Visible:W.Visibility.Collapsed;
            pin.ToolTip=selected.stored?T("PIN нужен для доступа к текущему ключу.","PIN required to access the current key."):protect.ToolTip;
            keep.IsChecked=false;
        }
        protect.Click+=delegate{Protection();};Protection();
        Add(controls,T("Сгенерировать случайно","Generate randomly"),()=>{
            try{var generated=GenerateKey(Algorithm());next.Password = generated;repeat.Password = generated;}
            catch(CryptographicException){next.Clear();repeat.Clear();ErrorStyle(true);notice.Text=T("Ошибка генератора случайных чисел.","Random generation failed.");}
        });
        var reveal=new C.CheckBox{Content=T("Показать","Show"),VerticalAlignment=W.VerticalAlignment.Center,Margin=new W.Thickness(4,0,8,0),FontSize=13};
        reveal.SetResourceReference(C.Control.ForegroundProperty,"Text.Primary");Design.Focus(reveal);
        controls.Children.Add(reveal);controls.Children.Add(counter);
        void HideValue(){display.Clear();display.Visibility=W.Visibility.Collapsed;reveal.IsChecked=false;}
        reveal.Click+=delegate{
            if(reveal.IsChecked==true){display.Text=next.Password;display.Visibility=W.Visibility.Visible;}
            else HideValue();
        };
        EventHandler hide=delegate{HideValue();};
        Deactivate+=hide;
        next.Unloaded+=delegate{Deactivate-=hide;HideValue();};
        void Changed(){
            HideValue();keep.IsChecked=false;
            using(var buffer=next.SecurePassword)counter.Text=buffer.Length+" / "+HexLength(Algorithm())+" hex";
        }
        next.PasswordChanged+=delegate{repeat.Clear();Changed();};
        repeat.PasswordChanged+=delegate{keep.IsChecked=false;};
        kind.SelectionChanged+=delegate{next.Clear();repeat.Clear();Changed();};
        Changed();
        actions.Visibility=W.Visibility.Visible;
        Add(actions,T("Назад","Back"),Home);
        Add(actions,T("Сохранить","Save"),()=>{
            HideValue();
            var values=new[]{Read(pin),Read(next),Read(current)};
            var check=Read(repeat);bool sent=false;
            void Error(string text){ErrorStyle(true);notice.Text=text;}
            try{
                if(current!=null&&!ValidKey(values[2],selected.mgmt)){
                    Error(T("Текущий ключ — ","Current key — ")+HexLength(selected.mgmt)+" hex");return;
                }
                if(NeedsPin()&&(values[0].Length<6||!values[0].All(x=>x>='0'&&x<='9'))){
                    Error(T("Введите текущий PIN из 6–8 цифр.","Enter the current 6–8 digit PIN."));return;
                }
                if(!ValidKey(values[1],Algorithm())||!values[1].SequenceEqual(check)){
                    Error(T("Проверьте новый ключ и повторный ввод. Требуется ","Check both new key fields. Required length: ")+HexLength(Algorithm())+" hex");return;
                }
                if(keep.IsChecked!=true){Error(T("Сохраните новый ключ отдельно и отметьте это в форме.","Save a backup and check the box first."));return;}
                bool store=protect.IsChecked==true;
                var message="YubiKey #"+selected.serial+"   ·   "+selected.mgmt+" → "+Algorithm()+"\n"+
                    (store?T("Ключ управления будет сохранён на карте под защитой PIN. Зная PIN, можно будет управлять картой.","The management key will be stored on the card. Anyone with the PIN can manage it."):
                    T("Ключ не будет храниться под защитой PIN. Для управления понадобится новый ключ.","PIN protection will be off. You will need the new key for administration."));
                if(store&&selected.pinDefault)message+=T("\nВнимание! Сейчас используется заводской PIN.","\nWarning! The factory PIN is still active.");
                if(!Alert.ShowAlert(this,title,message,T("Сменить ключ","Change key"))||!Visible||!Desktop.IsInteractive())return;
                var request=new {op="management",selected.serial,selected.factory,selected.stored,current=selected.mgmt,algorithm=Algorithm(),protect=store};
                Reset(title);sent=true;Execute(request,values,false);
            }finally{
                Array.Clear(check,0,check.Length);
                if(!sent)foreach(var v in values)Array.Clear(v,0,v.Length);
            }
        },true);
        PaintPanel();
    }
}
