using System;
using W=System.Windows;
using C=System.Windows.Controls;
using M=System.Windows.Media;
using static Dashboard;
using System.Windows.Forms.Integration;
using System.Windows.Forms;

internal sealed class KeyOptions : ThemedForm {
    internal static string[] Modes=>Pref.Language==1?new[]{"Original file","Memory only","Windows DPAPI","Windows Hello + TPM"}:new string[]{"Исходный файл","Только в памяти","Windows DPAPI","Windows Hello + TPM"};
    internal static string[] Terms=>Pref.Language==1?new[]{"Until Windows locks","Until exit","Until YubiKey removal","5 minutes","15 minutes","30 minutes","60 minutes","Every signature"}:new string[]{"До блокировки Windows","До выхода из приложения","До извлечения YubiKey","5 минут","15 минут","30 минут","60 минут","Подтверждать каждую подпись"};
    static readonly string[] Notes={
        "При разблокировке агент заново прочитает файл и запросит пароль, если он задан.",
        "Ключ хранится в памяти процесса. Агент не сохраняет его на диске.",
        "Копия ключа будет защищена учётной записью Windows. При первом обращении после запуска пароль не требуется.",
        "Windows Hello и TPM защитят копию ключа. При импорте нужно подтвердить доступ дважды для проверки. Сохраните резервную копию файла."
    };
    readonly C.ComboBox mode=new C.ComboBox(),term=new C.ComboBox();
    internal Storage Mode=>(Storage)mode.SelectedIndex;
    internal Lifetime Until=>(Lifetime)term.SelectedIndex;
    readonly C.StackPanel stack=new C.StackPanel{Margin=new W.Thickness(24,18,24,18)};
    C.TextBlock Caption(string text,int font=14){
        var b=new C.TextBlock{Text=text,FontSize=font,TextWrapping=W.TextWrapping.Wrap,Margin=new W.Thickness(0,5,0,6)};
        stack.Children.Add(b);return b;
    }
    internal KeyOptions(string title,FileEntry current){
        Text="YubiPivAgent";AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;
        Controls.Add(new ElementHost{Dock=DockStyle.Fill,Child=new C.Border{Child=stack}});
        Caption(Dashboard.Local("Storage_and_access"),23).FontWeight=W.FontWeights.SemiBold;
        var name=Caption(title);name.TextWrapping=W.TextWrapping.NoWrap;name.TextTrimming=W.TextTrimming.CharacterEllipsis;
        foreach(var c in new[]{mode,term}){c.FontSize=15;c.Padding=new W.Thickness(10,6,10,6);}
        Caption(Dashboard.Local("Storage"));stack.Children.Add(mode);
        var note=Caption("");
        Caption(Dashboard.Local("Unlock_duration"));stack.Children.Add(term);
        var hint=Caption("");
        var actions=new C.StackPanel{Orientation=C.Orientation.Horizontal,HorizontalAlignment=W.HorizontalAlignment.Right};
        var cancel=new C.Button{Content=Dashboard.Local("Cancel_2")};
        var ok=new C.Button{Content=current!=null&&UiV21.Drafts?"OK":Dashboard.Local("Save")};
        foreach(var b in new[]{cancel,ok}){
            Design.Focus(b);b.FontSize=14;b.Height=36;b.MinWidth=119;b.Template=Dashboard.Rounded;b.Margin=new W.Thickness(8,10,0,0);actions.Children.Add(b);
        }
        stack.Children.Add(actions);
        cancel.Click+=delegate{DialogResult=DialogResult.Cancel;};ok.Click+=delegate{DialogResult=DialogResult.OK;};
        stack.PreviewKeyDown+=(s,e)=>{if(e.Key==W.Input.Key.Escape)DialogResult=DialogResult.Cancel;};
        void PaintColors(){
            Dashboard.StyleFields(stack);
            ((C.Border)stack.Parent).Background=Design.Get("Bg.Card");
            var ink=Design.Get("Text.Primary");
            stack.SetValue(W.Documents.TextElement.ForegroundProperty,ink);
            cancel.Background=Design.Get("Bg.Card");cancel.Foreground=ink;
            ok.Background=Design.Get("Accent");ok.Foreground=Design.Get("OnAccent");
        }
        BackColorChanged+=delegate{PaintColors();};PaintColors();
        void Fit(){
            if(IsDisposed||Disposing)return;
            var root=(C.Border)stack.Parent;
            root.InvalidateMeasure();stack.InvalidateMeasure();
            root.Measure(new W.Size(536,double.PositiveInfinity));
            var size=LogicalSize(536,(int)Math.Ceiling(root.DesiredSize.Height));
            if(ClientSize!=size)ClientSize=size;
        }
        Shown+=delegate{Fit();};
        DpiChanged+=delegate{BeginInvoke(new Action(Fit));};
        mode.ItemsSource=Modes;term.ItemsSource=Terms;
        C.SelectionChangedEventHandler update=delegate{
            if(mode.SelectedIndex<0||term.SelectedIndex<0)return;
            note.Text=Pref.Language==0?Notes[mode.SelectedIndex]:new[]{"The original file is needed to unlock the key.","The key stays in process memory. The agent does not save it to disk.","Windows protects the copy for your account. Access is automatic after startup.","Windows Hello and TPM protect this copy. Import verifies access a second time. Keep a backup."}[mode.SelectedIndex];
            hint.Text=Mode==Storage.Session?Dashboard.Local("Locking_removes_this_key_from_the_agent_To_resto"):
            Until==Lifetime.Exit?Dashboard.Local("The_cache_survives_Windows_lock_Manual_lock_and_"):
                Until==Lifetime.Removal?Dashboard.Local("Requires_a_YubiKey_Smart_card_changes_also_lock_"):
                Until==Lifetime.Once?Dashboard.Local("Each_signature_needs_approval_Session_keys_stay_"):
                Until==Lifetime.Windows?Dashboard.Local("V21_This_key_s_Windows_lock_rules_apply"):Dashboard.Local("V21_Unlock_again_after_the_selected_interval");
            if(Visible)BeginInvoke(new Action(Fit));else Fit();
        };
        mode.SelectionChanged+=update;term.SelectionChanged+=update;
        mode.SelectedIndex=current==null?0:(int)current.Mode;term.SelectedIndex=current==null?0:(int)current.Until;
    }
}
