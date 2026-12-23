using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Microsoft.Win32;

internal static class AppIcons {
    internal static readonly Icon Main=Load("YubiPivAgent.ico",32);
    static System.Windows.Media.ImageSource logo;
    internal static System.Windows.Media.ImageSource Logo=>logo??= (System.Windows.Media.ImageSource)
        new System.Windows.ResourceDictionary{Source=new Uri("pack://application:,,,/YubiPivAgent;component/Assets/AppIcon.xaml")}["AppLogo"];
    internal static Icon Load(string resource,int size){
        using var stream=typeof(AppIcons).Assembly.GetManifestResourceStream(resource);
        return new Icon(stream,size,size);
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    internal static int TraySize(){
        uint dpi=GetDpiForWindow(FindWindow("Shell_TrayWnd",null));
        return dpi<=96?16:dpi<=120?20:dpi<=144?24:32;
    }
    internal static string TaskbarTheme(){
        if(System.Windows.Forms.SystemInformation.HighContrast)return SystemColors.Window.GetBrightness()<.5?"dark":"light";
        try{return Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","SystemUsesLightTheme",1),0)?"dark":"light";}
        catch(Exception){return "dark";}
    }
}
