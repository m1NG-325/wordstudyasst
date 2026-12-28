using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
namespace WordStudyDesktop;

static class WindowChrome
{
    [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
    [DllImport("dwmapi.dll")]static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);
    [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out RECT rectangle);
    [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr window,IntPtr context,uint flags);
    struct RECT{public int Left,Top,Right,Bottom;}
    sealed class Applied{internal int Dark,Border,Caption,Text;}
    static readonly ConditionalWeakTable<Form,Applied> attached=new();
    static int Rgb(Color color)=>color.R|(color.G<<8)|(color.B<<16);
    internal static void Apply(Form form){
        if(!attached.TryGetValue(form,out var applied)){applied=new();attached.Add(form,applied);form.HandleCreated+=(_,_)=>Apply(form);}
        if(!form.IsHandleCreated||form.IsDisposed)return;
        int dark=DesktopTheme.Dark?1:0;
        applied.Dark=DwmSetWindowAttribute(form.Handle,20,ref dark,4);
        if(applied.Dark<0)applied.Dark=DwmSetWindowAttribute(form.Handle,19,ref dark,4);
        int border=Rgb(DesktopTheme.Line),caption=Rgb(DesktopTheme.Page),ink=Rgb(DesktopTheme.Ink);
        // 34/35/36 are Windows SDK DWMWA_BORDER_COLOR/CAPTION_COLOR/TEXT_COLOR.
        // Older Windows keeps its system chrome if an attribute is unsupported.
        applied.Border=DwmSetWindowAttribute(form.Handle,34,ref border,4);
        applied.Caption=DwmSetWindowAttribute(form.Handle,35,ref caption,4);
        applied.Text=DwmSetWindowAttribute(form.Handle,36,ref ink,4);
    }
    internal static JsonObject State(Form form){
        var result=new JsonObject();
        foreach(var (key,attribute) in new[]{("dark",20),("border",34),("caption",35),("text",36)}){
            int status=DwmGetWindowAttribute(form.Handle,attribute,out int value,4);
            result[key]=new JsonObject{["supported"]=status>=0,["value"]=value};
        }
        if(attached.TryGetValue(form,out var applied))result["setStatus"]=new JsonObject{["dark"]=applied.Dark,["border"]=applied.Border,["caption"]=applied.Caption,["text"]=applied.Text};
        return result;
    }
    internal static bool SaveFrame(Form form,string path){
        if(!GetWindowRect(form.Handle,out var rect))return false;
        form.Refresh();
        using var bitmap=new Bitmap(rect.Right-rect.Left,rect.Bottom-rect.Top);
        using var graphics=Graphics.FromImage(bitmap);IntPtr context=graphics.GetHdc();bool captured;
        try{captured=PrintWindow(form.Handle,context,2);}finally{graphics.ReleaseHdc(context);}
        // DWM can retain an old client surface for off-screen windows. Capture the
        // current native client separately while retaining the actual DWM frame.
        if(captured){
            using var client=new Bitmap(form.ClientSize.Width,form.ClientSize.Height);
            using(var clientGraphics=Graphics.FromImage(client)){
                IntPtr clientContext=clientGraphics.GetHdc();
                try{captured=PrintWindow(form.Handle,clientContext,1);}finally{clientGraphics.ReleaseHdc(clientContext);}
            }
            if(captured){var origin=form.PointToScreen(Point.Empty);graphics.DrawImageUnscaled(client,origin.X-rect.Left,origin.Y-rect.Top);}
        }
        if(captured)bitmap.Save(path);return captured;
    }
}
