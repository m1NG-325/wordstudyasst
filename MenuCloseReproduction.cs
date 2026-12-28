using System.IO;
using System.Text.Json.Nodes;
namespace WordStudyDesktop;

static class MenuCloseReproduction
{
    internal static void OutsidePress(Control target){
        var message=Message.Create(target.Handle,0x0201,new IntPtr(1),new IntPtr((5<<16)|5));
        Application.FilterMessage(ref message);
    }
    internal static void Run(string output){
        using var host=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new(-10000,-10000)};
        var anchor=new Button{Text="menu",Location=new(10,10)};var refresh=new Button{Text="refresh",Location=new(10,70)};
        host.Controls.Add(anchor);host.Controls.Add(refresh);host.Show();Application.DoEvents();
        using var menu=new ContextMenuStrip();menu.Items.Add("fixture");menu.Closed+=(_,_)=>menu.Dispose();menu.Show(anchor,new Point(0,anchor.Height));
        var result=new JsonObject{["legacySynchronousDispose"]=true,["liveInputUsed"]=false};
        try{OutsidePress(refresh);result["reproduced"]=false;}
        catch(ObjectDisposedException ex){result["reproduced"]=true;result["exception"]=ex.ToString();}
        File.WriteAllText(output,result.ToJsonString(new(){WriteIndented=true}));
        // The intentionally broken modal filter is not reused after this probe.
    }
}
