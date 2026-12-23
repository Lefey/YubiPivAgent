using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using Microsoft.Win32;

internal class ThemedForm : Form {
    protected ThemedForm(){Icon=AppIcons.Main;}
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int value,int size);
    [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd,string app,string classes);
    protected Size LogicalSize(int width,int height){
        return new Size((int)Math.Round(width*DeviceDpi/96d),(int)Math.Round(height*DeviceDpi/96d));
    }
    internal static Preferences Pref=new Preferences();
    internal static bool Dark {
        get {
            if(SystemInformation.HighContrast)return false;
            if(Pref.Theme!=0)return Pref.Theme==2;
            try{return Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1),0);}
            catch(System.Security.SecurityException){return false;}
            catch(UnauthorizedAccessException){return false;}
            catch(System.IO.IOException){return false;}
        }
    }
    internal static readonly Color Surface=Color.FromArgb(27,40,48),Field=Color.FromArgb(43,54,60),
        TextLight=Color.FromArgb(238,246,251),Accent=Color.FromArgb(98,222,199),BaseDark=Color.FromArgb(18,26,32);
    bool? applied;bool high;
    bool pending;
    protected override void OnHandleCreated(EventArgs e){
        base.OnHandleCreated(e);applied=null;ApplyTheme(Dark);
    }
    protected override void WndProc(ref Message m){
        base.WndProc(ref m);
        if((m.Msg==0x1a||m.Msg==0x31a||m.Msg==0x15)&&IsHandleCreated&&!pending){
            pending=true;
            BeginInvoke(new Action(()=>{pending=false;if(!IsDisposed&&IsHandleCreated)ApplyTheme(Dark);}));
        }
    }
    internal void ApplyTheme(bool dark){
        if(applied==dark&&high==SystemInformation.HighContrast)return;
        high=SystemInformation.HighContrast;
        applied=dark;
        int flag=dark?1:0;
        if(DwmSetWindowAttribute(Handle,20,ref flag,4)!=0)DwmSetWindowAttribute(Handle,19,ref flag,4);
        if(this is Dashboard){int mica=2;DwmSetWindowAttribute(Handle,38,ref mica,4);}
        BackColor=this is Dashboard?(dark?BaseDark:Palette.Paper):(dark?Surface:Color.White);
        ForeColor=dark?TextLight:Palette.Ink;
        if(high){BackColor=SystemColors.Window;ForeColor=SystemColors.WindowText;}
        PaintChildren(this,dark);
        Invalidate(true);
        if(this is Dashboard dashboard)dashboard.ThemeChanged();
    }
    static void PaintChildren(Control parent,bool dark){
        var ink=dark?TextLight:Palette.Ink;
        foreach(Control c in parent.Controls){
            if(c is Label label){
                if(parent.BackColor==Palette.Navy)continue;
                var role=label.Tag is Color?(Color)label.Tag:Palette.Ink;
                label.ForeColor=role==Palette.Muted?(dark?Color.FromArgb(174,195,201):Palette.Muted):
                    role==Palette.Teal?(dark?Accent:Palette.Teal):ink;
            }else if(c is Button b){
                bool primary=Equals(b.Tag,true);
                b.BackColor=primary?(dark?Accent:Palette.Teal):(dark?Field:Color.White);
                b.ForeColor=primary?(dark?BaseDark:Color.White):ink;
                b.FlatAppearance.BorderColor=primary?b.BackColor:(dark?Color.FromArgb(79,98,106):Color.FromArgb(195,208,206));
                b.FlatAppearance.MouseOverBackColor=primary?(dark?Color.FromArgb(137,237,217):Color.FromArgb(0,122,107)):
                    (dark?Color.FromArgb(57,73,80):Palette.Paper);
            }else if(c is ThemeTabs tabs){
                tabs.UseDark(dark);
            }else if(c is TabPage page){
                page.UseVisualStyleBackColor=false;page.BackColor=dark?Surface:Color.White;
            }else if(c is ListView||c is TextBox||c is NumericUpDown||c is ComboBox){
                c.BackColor=dark?(c is ListView?BaseDark:Field):SystemColors.Window;
                c.ForeColor=dark?TextLight:SystemColors.WindowText;
                if(c.IsHandleCreated)SetWindowTheme(c.Handle,dark?"DarkMode_Explorer":null,null);
                if(c is ComboBox combo)combo.FlatStyle=FlatStyle.Flat;
                continue;
            }else if(c is CheckBox)c.ForeColor=ink;
            PaintChildren(c,dark);
        }
    }
    internal static void PrepareMenu(ContextMenuStrip menu){
        menu.ShowImageMargin=false;menu.Font=new Font("Segoe UI",9f);
        menu.Opening+=delegate{StyleTrayItems(menu);};
    }
    internal static void StyleTrayItems(ContextMenuStrip menu){
        bool dark=Dark;
        menu.Renderer=SystemInformation.HighContrast?(ToolStripRenderer)new ToolStripSystemRenderer():dark?(ToolStripRenderer)new DarkMenu():new TrayRenderer();
        menu.BackColor=dark?Surface:SystemColors.Menu;

        int Scale(int value)=>(int)Math.Round(value*menu.DeviceDpi/96d);
        menu.Padding=new Padding(Scale(5),Scale(4),Scale(5),Scale(4));
        foreach(ToolStripItem item in menu.Items){
            item.ForeColor=Dark?TextLight:SystemColors.MenuText;
            if(item is ToolStripMenuItem)item.Padding=new Padding(Scale(16),Scale(3),Scale(8),Scale(3));
        }
    }
    class TrayRenderer : ToolStripProfessionalRenderer {
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
            var bounds=e.TextRectangle;
            bounds.Offset((int)Math.Round(e.ToolStrip.DeviceDpi*8/96d),0);
            e.TextRectangle=bounds;
            base.OnRenderItemText(e);
        }
    }
    sealed class DarkMenu : TrayRenderer {
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(Surface);}
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
            using(var brush=new SolidBrush(e.Item.Selected?Field:Surface))e.Graphics.FillRectangle(brush,new Rectangle(Point.Empty,e.Item.Size));
        }
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
            ControlPaint.DrawBorder(e.Graphics,e.AffectedBounds,Field,ButtonBorderStyle.Solid);
        }
    }
}

internal sealed class ThemeTabs : TabControl {
    internal void UseDark(bool dark){
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer,dark);
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.Clear(ThemedForm.BaseDark);
        for(int i=0;i<TabCount;i++){
            var rect=GetTabRect(i);bool selected=SelectedIndex==i;
            using(var bg=new SolidBrush(selected?ThemedForm.Surface:ThemedForm.BaseDark))e.Graphics.FillRectangle(bg,rect);
            TextRenderer.DrawText(e.Graphics,TabPages[i].Text,Font,rect,selected?ThemedForm.Accent:ThemedForm.TextLight,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            if(selected){
                using(var brush=new SolidBrush(ThemedForm.Accent))e.Graphics.FillRectangle(brush,rect.X,rect.Bottom-2,rect.Width,2);
                if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,rect);
            }
        }
    }
}

internal sealed class ThemeButton : Button {
    protected override void OnPaint(PaintEventArgs e){
        if(Enabled||BackColor!=ThemedForm.Field){base.OnPaint(e);return;}
        e.Graphics.Clear(BackColor);
        ControlPaint.DrawBorder(e.Graphics,ClientRectangle,FlatAppearance.BorderColor,ButtonBorderStyle.Solid);
        TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Color.FromArgb(149,165,171),
            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
    }
}
