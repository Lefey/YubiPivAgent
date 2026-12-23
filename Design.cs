using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Input;

internal static class Design {
    static ResourceDictionary colors;
    static string current;
    internal static ResourceDictionary Colors {
        get{
            var theme=SystemParameters.HighContrast?"Contrast":ThemedForm.Dark?"Dark":"Light";
            if(current!=theme){
                colors=Dictionary("Colors."+theme);
                current=theme;
            }
            return colors;
        }
    }
    static ResourceDictionary Dictionary(string name)=>new ResourceDictionary{Source=new Uri("pack://application:,,,/YubiPivAgent;component/"+name+".xaml")};
    internal static Brush Get(string key)=>(Brush)Colors[key];
    internal static readonly FontFamily Mono=new FontFamily("Cascadia Mono, Consolas");
    internal static void Apply(FrameworkElement root){
        root.UseLayoutRounding=true;
        root.SnapsToDevicePixels=true;
        root.SetValue(TextElement.FontFamilyProperty,new FontFamily("Segoe UI Variable Text, Segoe UI"));
        root.SetResourceReference(TextElement.ForegroundProperty,"Text.Primary");
        var merged=root.Resources.MergedDictionaries;
        if(merged.Count==0){merged.Add(Colors);merged.Add(Dictionary("Controls"));}
        else merged[0]=Colors;
        if(root is ContextMenu menu){
            menu.Template=(ControlTemplate)menu.Resources["PopupMenu"];
            menu.FocusVisualStyle=null;
        }
    }
    internal static void Focus(FrameworkElement c)=>c.SetResourceReference(FrameworkElement.FocusVisualStyleProperty,"KeyFocus");
    internal static void Announce(TextBlock label,string text,bool urgent=false){
        AutomationProperties.SetLiveSetting(label,urgent?AutomationLiveSetting.Assertive:AutomationLiveSetting.Polite);
        label.Text=text;
        var peer=System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(label)??System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(label);
        peer?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }
}
