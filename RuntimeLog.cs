namespace WordStudyDesktop;

static class RuntimeLog
{
    internal static string? Display(string message){
        if(message.StartsWith("Windows文字：")||message.StartsWith("OCR：")||message.StartsWith("已确认反馈："))return null;
        if(message.Contains(" · 决策 "))return message.StartsWith("wait ·")||message.StartsWith("continue ·")?null:"正在答题…";
        if(message.StartsWith("已提交，"))return "正在核对结果…";
        if(message.StartsWith("已记录正确反馈"))return "回答正确";
        if(message.StartsWith("已记录错误反馈"))return "回答错误";
        return message;
    }
    internal static bool StatusOnly(string message)=>message.Contains(" · 决策 ")||message.StartsWith("已提交，");
}
