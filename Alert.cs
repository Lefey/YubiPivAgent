using System;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using W=System.Windows;
using C=System.Windows.Controls;
using M=System.Windows.Media;

internal sealed class Alert : ThemedForm {
    internal static bool Matches(string required,string value)=>required==null||required.Length>0&&string.Equals(required,value,StringComparison.Ordinal);
    internal Alert(string heading,string message,string action=null,string required=null,string extra=null,string cancelText=null){
        Text="YubiPivAgent";AutoScaleMode=AutoScaleMode.None;FormBorderStyle=FormBorderStyle.FixedDialog;
        MaximizeBox=MinimizeBox=false;StartPosition=FormStartPosition.CenterParent;
        var root=new C.DockPanel{Margin=new W.Thickness(24,18,24,18)};
        Dashboard.StyleFields(root);
        var title=new C.TextBlock{Text=heading,FontSize=21,FontWeight=W.FontWeights.SemiBold,TextWrapping=W.TextWrapping.Wrap,Margin=new W.Thickness(0,0,0,12)};
        var body=new C.TextBlock{Text=message,FontSize=15,TextWrapping=W.TextWrapping.Wrap,LineHeight=22};
        var buttons=new C.StackPanel{Orientation=C.Orientation.Horizontal,HorizontalAlignment=W.HorizontalAlignment.Right,Margin=new W.Thickness(0,16,0,0)};
        C.Button Make(string label,DialogResult result){
            var b=new C.Button{Template=Dashboard.Rounded,Content=label,MinWidth=92,Height=36,FontSize=14,
                Padding=new W.Thickness(12,2,12,2),Margin=new W.Thickness(8,0,0,0)};
            Design.Focus(b);b.Click+=delegate{DialogResult=result;};buttons.Children.Add(b);return b;
        }
        var secondary=extra==null?null:Make(extra,DialogResult.Retry);
        var cancel=action==null?null:Make(cancelText??Dashboard.Local("Cancel"),DialogResult.Cancel);
        var ok=Make(action??Dashboard.Local("OK"),DialogResult.OK);
        if(action!=null)ok.Margin=new W.Thickness(22,0,0,0);
        C.DockPanel.SetDock(buttons,C.Dock.Bottom);root.Children.Add(buttons);
        if(required!=null){
            var field=new C.TextBox{FontSize=14,MinHeight=36,Padding=new W.Thickness(8,6,8,6),Margin=new W.Thickness(0,8,0,0)};
            field.SetResourceReference(C.Control.ForegroundProperty,"Text.Primary");
            field.SetResourceReference(C.Control.BackgroundProperty,"Bg.Window");
            field.SetResourceReference(C.Control.BorderBrushProperty,"Border.Control");
            W.Automation.AutomationProperties.SetName(field,Dashboard.Local("Enter_the_key_name"));
            Design.Focus(field);ok.IsEnabled=false;
            field.TextChanged+=delegate{ok.IsEnabled=Matches(required,field.Text);};
            C.DockPanel.SetDock(field,C.Dock.Bottom);root.Children.Add(field);
        }
        C.DockPanel.SetDock(title,C.Dock.Top);root.Children.Add(title);
        root.Children.Add(new C.ScrollViewer{Template=(C.ControlTemplate)root.Resources["Scroll"],Content=body,
            VerticalScrollBarVisibility=C.ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=C.ScrollBarVisibility.Disabled});
        var surface=new C.Border{Child=root};
        void PaintColors(){
            Dashboard.StyleFields(root);
            surface.Background=Design.Get("Bg.Card");body.Foreground=Design.Get("Text.Secondary");
            title.Foreground=Design.Get("Text.Primary");
            ok.Background=Design.Get(action==null||cancelText!=null?"Accent":"Danger.Fill");
            ok.Foreground=Design.Get(action==null||cancelText!=null?"OnAccent":"Danger.Text");
            foreach(var b in new[]{cancel,secondary})if(b!=null){b.Foreground=title.Foreground;b.Background=surface.Background;}
        }
        BackColorChanged+=delegate{PaintColors();};PaintColors();
        body.Measure(new W.Size(420,double.PositiveInfinity));
        ClientSize=LogicalSize(extra==null?484:572,(required==null?150:202)+(int)Math.Min(235,Math.Max(50,body.DesiredSize.Height)));
        var host=new ElementHost{Dock=DockStyle.Fill,Child=surface};Controls.Add(host);
        Shown+=delegate{host.Focus();(cancel??ok).Focus();};
        root.PreviewKeyDown+=(s,e)=>{if(action!=null&&e.Key==W.Input.Key.Enter){e.Handled=true;return;}if(e.Key==W.Input.Key.Escape){e.Handled=true;DialogResult=DialogResult.Cancel;}};
    }
    internal static bool ShowAlert(Form owner,string title,string message,string action=null){
        using(var dialog=new Alert(title,message,action)){
            if(owner!=null&&owner.Visible)return dialog.ShowDialog(owner)==DialogResult.OK;
            dialog.StartPosition=FormStartPosition.CenterScreen;
            return dialog.ShowDialog()==DialogResult.OK;
        }
    }
}
