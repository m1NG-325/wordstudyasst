using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace WordStudyDesktop;

sealed class TargetWindowInactiveException() : Exception("微信练习窗口不在前台，已暂停");

record WindowItem(nint Handle, string Title) { public override string ToString() => Title; }
static class Native
{
    delegate bool EnumProc(nint hwnd, nint param);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc callback, nint param);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowText(nint hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] internal static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")] static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint hwnd, ref POINT point);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern nint WindowFromPoint(POINT point);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd,uint flag);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint dx,uint dy,uint data,nuint extra);
    [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left,Top,Right,Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X,Y; }

    internal static List<WindowItem> Windows()
    {
        var result=new List<WindowItem>();
        EnumWindows((hwnd,_)=>{
            try {
                if(!IsWindowVisible(hwnd)) return true;
                GetWindowThreadProcessId(hwnd,out var pid);
                string process=Process.GetProcessById((int)pid).ProcessName;
                if(!new[]{"Weixin","WeChat","WeChatAppEx"}.Contains(process,StringComparer.OrdinalIgnoreCase)) return true;
                var title=new StringBuilder(512);GetWindowText(hwnd,title,512);
                if(title.Length>0)result.Add(new(hwnd,$"{title} · {process} [{hwnd} ]"));
            } catch { }
            return true;
        },0);
        return result;
    }
    internal static Rectangle Bounds(nint hwnd)
    {
        if(!IsWindow(hwnd)||IsIconic(hwnd)||!GetClientRect(hwnd,out var r)) throw new Exception("目标窗口已关闭或最小化");
        var p=new POINT(); if(!ClientToScreen(hwnd,ref p))throw new Exception("无法定位目标窗口");
        return new(p.X,p.Y,r.Right,r.Bottom);
    }
    internal static Bitmap Capture(nint hwnd,Rectangle? region=null)
    {
        if(GetForegroundWindow()!=hwnd)throw new TargetWindowInactiveException();
        var bounds=Bounds(hwnd); var crop=region??new Rectangle(0,0,bounds.Width,bounds.Height);
        if(!new Rectangle(0,0,bounds.Width,bounds.Height).Contains(crop)||crop.Width<30||crop.Height<30)
            throw new Exception("窗口尺寸变化，请重新选择识别区域");
        var bitmap=new Bitmap(crop.Width,crop.Height);
        using var g=Graphics.FromImage(bitmap);g.CopyFromScreen(bounds.X+crop.X,bounds.Y+crop.Y,0,0,bitmap.Size);
        return bitmap;
    }
    internal static void Click(nint hwnd, Rectangle crop, int x,int y)
    {
        if(GetAsyncKeyState(0x1B)<0||GetForegroundWindow()!=hwnd)throw new Exception("操作已取消或目标失去焦点");
        var b=Bounds(hwnd);var p=new POINT{X=b.X+crop.X+x,Y=b.Y+crop.Y+y};
        if(!b.Contains(p.X,p.Y)||GetAncestor(WindowFromPoint(p),2)!=hwnd)throw new Exception("点击位置被遮挡，已暂停");
        SetCursorPos(p.X,p.Y);mouse_event(2,0,0,0,0);mouse_event(4,0,0,0,0);
    }
    internal static bool Same(Bitmap a,Bitmap b)
    {
        if(a.Size!=b.Size)return false;
        // Exact pixels sampled every third pixel, including all text regions.
        for(int y=0;y<a.Height;y+=3)for(int x=0;x<a.Width;x+=3)
            if(a.GetPixel(x,y)!=b.GetPixel(x,y))return false;
        return true;
    }
    internal static int Feedback(Bitmap before,Bitmap after,Rectangle target)
    {
        if(before.Size!=after.Size)return 0;
        var box=Rectangle.Intersect(new Rectangle(0,0,before.Width,before.Height),
            new Rectangle(target.X-14,target.Y-10,target.Width+28,target.Height+20));
        int green=0,red=0,total=0;
        for(int y=box.Top;y<box.Bottom;y+=2)for(int x=box.Left;x<box.Right;x+=2) {
            var a=before.GetPixel(x,y);var b=after.GetPixel(x,y);if(Math.Abs(a.R-b.R)+Math.Abs(a.G-b.G)+Math.Abs(a.B-b.B)<60)continue;
            total++;
            if(b.G>125&&b.G-b.R>55&&b.G-b.B>35)green++;
            if(b.R>170&&b.R-b.G>65&&b.R-b.B>55)red++;
        }
        int minimum=Math.Max(20,box.Width*box.Height/4/15);
        if(green>=minimum&&red==0)return 1;
        if(red>=minimum&&green==0)return -1;
        return 0;
    }
    internal static bool GreenInk(Bitmap bitmap,Rectangle target)
    {
        var box=Rectangle.Intersect(new Rectangle(Point.Empty,bitmap.Size),target);int green=0,ink=0;
        for(int y=box.Top;y<box.Bottom;y+=2)for(int x=box.Left;x<box.Right;x+=2) {
            var c=bitmap.GetPixel(x,y);if(Math.Min(c.R,Math.Min(c.G,c.B))<170)ink++;
            if(c.G>125&&c.G-c.R>55&&c.G-c.B>35)green++;
        }
        return green>=8&&green>ink*.45;
    }
    internal static bool InputUnderline(Bitmap bitmap,Rectangle target)
    {
        int left=Math.Max(0,target.Left-8),right=Math.Min(bitmap.Width,target.Right+80);
        for(int y=Math.Max(0,target.Bottom);y<Math.Min(bitmap.Height,target.Bottom+15);y++) {
            int run=0;
            for(int x=left;x<right;x++) {
                var c=bitmap.GetPixel(x,y);bool gray=c.R is >=110 and <=190&&Math.Abs(c.R-c.G)<12&&Math.Abs(c.R-c.B)<12;
                run=gray?run+1:0;if(run>=Math.Max(45,target.Width+12))return true;
            }
        }
        return false;
    }
    internal static int BlankSlots(Bitmap bitmap)
    {
        var lines=new List<Rectangle>();
        for(int y=(int)(bitmap.Height*.12);y<(int)(bitmap.Height*.28);y++) {
            int start=-1;
            for(int x=15;x<bitmap.Width-15;x++) {
                var c=bitmap.GetPixel(x,y);bool gray=c.R is >=110 and <=190&&Math.Abs(c.R-c.G)<8&&Math.Abs(c.R-c.B)<8;
                if(gray&&start<0)start=x;
                if((!gray||x==bitmap.Width-16)&&start>=0) {
                    if(x-start>=45&&!lines.Any(r=>Math.Abs(r.X-start)<4&&Math.Abs(r.Y-y)<4))lines.Add(new(start,y,x-start,1));
                    start=-1;
                }
            }
        }
        return lines.Count is >=1 and <=20?lines.Count:0;
    }
}
