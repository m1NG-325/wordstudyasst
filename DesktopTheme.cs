using Microsoft.Win32;
namespace WordStudyDesktop;

static class DesktopTheme
{
    internal static bool Dark;
    internal static Color Page=>Dark?Color.FromArgb(24,24,24):Color.White;
    internal static Color Card=>Dark?Color.FromArgb(35,35,35):Color.FromArgb(248,248,248);
    internal static Color Input=>Dark?Color.FromArgb(43,43,43):Color.White;
    internal static Color Focus=>Dark?Color.FromArgb(145,145,145):Color.FromArgb(125,125,125);
    internal static Color Side=>Dark?Color.FromArgb(23,23,23):Color.FromArgb(249,249,249);
    internal static Color Ink=>Dark?Color.FromArgb(235,235,238):Color.FromArgb(35,35,35);
    internal static Color Muted=>Dark?Color.FromArgb(165,165,173):Color.FromArgb(120,120,120);
    internal static Color Line=>Dark?Color.FromArgb(54,54,54):Color.FromArgb(224,224,224);
    internal static Color Hover=>Dark?Color.FromArgb(53,53,59):Color.FromArgb(241,241,241);
    internal static Color Selected=>Dark?Color.FromArgb(47,47,47):Color.FromArgb(235,235,235);
    internal static void Select(string mode){
        if(mode=="dark"){Dark=true;return;}if(mode=="light"){Dark=false;return;}
        try{Dark=Convert.ToInt32(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize","AppsUseLightTheme",1))==0;}catch{Dark=false;}
    }
    internal static void Apply(Control root){
#pragma warning disable WFO5001 // Windows Forms native dark controls and scroll bars.
        if(root is Form&&Application.ColorMode!=(Dark?SystemColorMode.Dark:SystemColorMode.Classic))
            Application.SetColorMode(Dark?SystemColorMode.Dark:SystemColorMode.Classic);
#pragma warning restore WFO5001
        if(root is Form form)WindowChrome.Apply(form);
        root.BackColor=root is SoftPanel?Card:root.Tag?.ToString()=="sidebar"?Side:root is Form||root.Tag?.ToString()=="page"?Page:root.Parent?.BackColor??Page;
        root.ForeColor=root.Tag?.ToString()=="muted"?Muted:Ink;
        if(root is LinkLabel link){link.LinkColor=Ink;link.ActiveLinkColor=Muted;link.VisitedLinkColor=Ink;}
        if(root is TextBox or ListBox or ComboBox or ListView or TabControl){root.BackColor=Card;root.ForeColor=Ink;}
        if(root is TextBox field){if(field.Parent is RoundedInput)field.BackColor=Input;if(field.Multiline&&field.ReadOnly)field.BorderStyle=BorderStyle.None;}
        if(root is ListBox list)list.BorderStyle=BorderStyle.None;
        if(root is SoftPanel panel)panel.Line=Line;
        if(root is ModernScrollBar bar)bar.ApplyNativeTheme();
        foreach(Control child in root.Controls)Apply(child);
        root.Invalidate();
    }
}
