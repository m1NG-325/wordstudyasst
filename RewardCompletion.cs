using System.Text.Json.Nodes;
namespace WordStudyDesktop;

sealed partial class MainForm
{
    bool CompleteRewardIfVisible(){
        if(!practicing||sessionStore?.Active==null||rows==null||!PracticeCompletion.IsReward(rows))return false;
        sessionStore.Append("reward_settlement_detected");
        sessionStore.Complete("page_confirmed");
        pending=null;pendingRows=null;navigationRows=null;plan=null;fillEntry=null;
        pendingShot?.Dispose();pendingShot=null;observedCorrect=false;transcript="";
        Stop();RefreshRecords();Say("本轮已完成，日志已保存");return true;
    }
}
