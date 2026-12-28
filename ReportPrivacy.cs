using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace WordStudyDesktop;

static class ReportPrivacy
{
    internal static string Redact(string text){
        text=Regex.Replace(text,@"(?i)https?://\S+","[链接已隐藏]");
        text=Regex.Replace(text,@"(?i)Bearer\s+[^\s,;]+|(?:token|password|authorization|cookie|兑换码|邀请码)\s*[=:：]\s*[^\s,;，；]+","[凭证已隐藏]");
        text=Regex.Replace(text,@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}","[邮箱已隐藏]");
        text=Regex.Replace(text,@"(?<![0-9])(?:\+?86[- ]?)?1[3-9][0-9]{9}(?![0-9])","[手机号已隐藏]");
        return Regex.Replace(text,@"(?i)[A-Z]:\\[^\r\n]+","[本机路径已隐藏]");
    }
    internal static JsonNode? Node(JsonNode? node,string key=""){
        if(node is JsonObject obj){var result=new JsonObject();foreach(var pair in obj)result[pair.Key]=Node(pair.Value,pair.Key);return result;}
        if(node is JsonArray array){var result=new JsonArray();foreach(var item in array)result.Add(Node(item));return result;}
        if(node is JsonValue value&&value.TryGetValue<string>(out var text)){
            if(key is "id" or "snapshotId" or "questionId" or "attemptId" && Regex.IsMatch(text,"^[a-fA-F0-9-]{32,64}$"))return JsonValue.Create(text);
            return JsonValue.Create(Redact(text));
        }
        return node?.DeepClone();
    }
}
