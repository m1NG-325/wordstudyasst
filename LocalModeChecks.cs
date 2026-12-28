using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;

namespace WordStudyDesktop;

sealed partial class MainForm
{
    internal void CheckLocalMode(string folder){
        File.WriteAllText(Path.Combine(folder,"ui-stage.txt"),"constructed");
        Show();
        File.WriteAllText(Path.Combine(folder,"ui-stage.txt"),"shown");
        System.Windows.Forms.Application.DoEvents();
        string[] forbidden={"登录","注册","会员","兑换","注销","密码"};
        foreach(var control in Descendants(this)){
            if(control.Visible&&forbidden.Any(word=>control.Text.Contains(word)))
                throw new Exception("Unexpected account control: "+control.Text);
        }
        if(navigation.Count!=5||!shellLayout.Enabled||!startButton.Enabled)
            throw new Exception("Workspace is not ready without an account");
        foreach(var item in navigation){
            item.Button.PerformClick();
            System.Windows.Forms.Application.DoEvents();
            if(!item.Page.Visible)throw new Exception("Local page did not open");
        }
        string legacyRoot=Path.Combine(folder,"legacy-data");
        Directory.CreateDirectory(legacyRoot);
        string legacyOwner=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("legacy-user"))).ToLowerInvariant();
        string legacyFolder=Path.Combine(legacyRoot,"accounts",legacyOwner);
        Directory.CreateDirectory(legacyFolder);
        var legacyIdentity=new JsonObject{["username"]="legacy-user"};
        File.WriteAllText(Path.Combine(legacyRoot,"cloud-session.json"),new JsonObject{
            ["account"]=Convert.ToBase64String(SessionProtection.Transform(Encoding.UTF8.GetBytes(legacyIdentity.ToJsonString())))
        }.ToJsonString());
        using(var legacyClient=new PublicClient(legacyRoot,new OfflinePublicHandler())){
            if(legacyClient.AccountDirectory!=legacyFolder)throw new Exception("Legacy records were not retained");
        }
        navigation[0].Button.PerformClick();
        BeginSession();
        var unfinished=new JsonArray(new JsonObject{["text"]="旧题"});
        pending=new JsonObject{["kind"]="choice",["ids"]=new JsonArray(0)};
        pendingRows=unfinished;verificationInterruptedPending=true;
        Sessions.Submitted(unfinished);
        CompleteCurrentSession();BeginSession();
        if(pending!=null||pendingRows!=null||verificationInterruptedPending||resumeFence||Sessions.Active?["awaitingFeedback"]?.GetValue<bool>()==true)
            throw new Exception("Completed session leaked pending state into a new round");
        Sessions.Pause();
        using var screenshot=new Bitmap(ClientSize.Width,ClientSize.Height);
        DrawToBitmap(screenshot,new Rectangle(Point.Empty,ClientSize));
        screenshot.Save(Path.Combine(folder,"local-home.png"));
        File.WriteAllText(Path.Combine(folder,"local-mode.json"),new JsonObject{
            ["ok"]=true,["accountRequired"]=false,["pages"]=navigation.Count,
            ["sessionStartedLocally"]=Sessions.Active!=null,["legacyRecordsRetained"]=true,["livePracticeUsed"]=false
        }.ToJsonString());
        Close();
    }
}

sealed class OfflinePublicHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation){
        throw new Exception("Local mode test unexpectedly requested the network");
    }
}
