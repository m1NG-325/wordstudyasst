using System.IO;
using System.Text.Json.Nodes;
namespace WordStudyDesktop;

sealed class DesktopPreferences
{
    readonly string path;readonly JsonObject values;
    internal DesktopPreferences(string root){path=Path.Combine(root,"preferences.json");try{values=JsonNode.Parse(File.ReadAllText(path))!.AsObject();}catch{values=new();}}
    internal string Text(string key,string fallback="")=>values[key]?.ToString()??fallback;
    internal bool Flag(string key){try{return values[key]?.GetValue<bool>()==true;}catch{return false;}}
    internal void Set(string key,JsonNode? value){values[key]=value;Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllText(path,values.ToJsonString());}
    internal bool Consent=>Text("consentVersion")=="pc-2026-10-20-login-options"&&Flag("consentCheckbox");
    internal void Accept(){Set("consentVersion",JsonValue.Create("pc-2026-10-20-login-options"));Set("consentCheckbox",JsonValue.Create(true));}
}
