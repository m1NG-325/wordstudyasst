using System.Text.Json.Nodes;
namespace WordStudyDesktop;

sealed class PracticeCompletedException : OperationCanceledException {}

static class PracticeCompletion
{
    internal static bool IsMenu(JsonArray rows)=>rows.Any(row=>row?["text"]?.ToString().Trim()
        is "继续任务" or "班级任务" or "自学任务" or "词汇竞赛" or "激活课程" or "选择单词" or "开始选词" or "开始练习");
    internal static bool CanResume(JsonArray rows){
        if(IsMenu(rows))return false;
        var labels=rows.Select(row=>row?["text"]?.ToString().Trim()??"").Where(s=>s.Length>0).ToHashSet();
        return labels.Count>=3&&labels.Overlaps(new[]{"跳过","提交","继续","下一题","回答正确","回答错误","词义","播放","播放按钮","题型说明","今日打卡成功"})
            ||labels.Any(s=>s.StartsWith("还需选中"));
    }
    internal static bool IsReward(JsonArray rows){
        var labels=rows.Select(row=>row?["text"]?.ToString().Trim()??"").ToHashSet();
        // The course settlement is distinct from the daily check-in reminder.
        return labels.Contains("恭喜您")&&(labels.Contains("积分")||labels.Contains("能量包"));
    }
}
