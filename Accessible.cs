using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Windows.Automation;

namespace WordStudyDesktop;
sealed class TargetPageException(string message) : Exception(message);
sealed class VerificationRequiredException() : Exception("词达人要求安全验证，等待用户本人完成；未操作验证按钮");
static class Accessible
{
    internal static JsonObject AnswerChunk(JsonArray current,JsonObject original){
        var matches=current.OfType<JsonObject>().Where(r=>r["text"]?.ToString()==original["text"]?.ToString()
            &&new[]{"x","y","w","h"}.All(field=>Math.Abs((int)r[field]!-(int)original[field]!)<=3)).ToArray();
        if(matches.Length!=1)throw new PageChangedException("词块位置已变化或无法唯一定位，重新读取后核对");
        return matches[0];
    }
    internal static (int Attempts,int Needed)? CollocationCounts(JsonArray rows)
    {
        var text=string.Concat(rows.Select(r=>r!["text"]!.ToString()));
        var a=System.Text.RegularExpressions.Regex.Match(text,@"剩余机会\s*[:：]?\s*(\d+)");
        var n=System.Text.RegularExpressions.Regex.Match(text,@"还需选中\s*[:：]?\s*(\d+)");
        int? Counter(string label,System.Text.RegularExpressions.Match fallback) {
            var labels=rows.Where(r=>r!["text"]!.ToString().Trim().TrimEnd(':','：')==label).ToArray();
            if(labels.Length==1) {
                var r=labels[0]!;
                var nums=rows.Where(v=>System.Text.RegularExpressions.Regex.IsMatch(v!["text"]!.ToString().Trim(),@"^\d+$")&&(int)v["x"]!>=(int)r["x"]!+(int)r["w"]!-5&&Math.Abs((int)v["y"]!-(int)r["y"]!)<12).OrderBy(v=>(int)v!["x"]!).ToArray();
                if(nums.Length>0)return int.Parse(nums[0]!["text"]!.ToString().Trim());
            }
            return fallback.Success?int.Parse(fallback.Groups[1].Value):null;
        }
        var attempts=Counter("剩余机会",a);var needed=Counter("还需选中",n);
        return attempts.HasValue&&needed.HasValue?(attempts.Value,needed.Value):null;
    }
    internal static Rectangle? FocusedInput(nint hwnd)
    {
        var element=AutomationElement.FocusedElement;
        if(element==null||element.Current.ControlType!=ControlType.Edit)return null;
        AutomationElement? parent=element;bool owned=false;
        for(int i=0;i<30&&parent!=null;i++,parent=TreeWalker.ControlViewWalker.GetParent(parent))
            if((nint)parent.Current.NativeWindowHandle==hwnd){owned=true;break;}
        if(!owned)return null;
        var b=element.Current.BoundingRectangle;
        return new Rectangle((int)b.X,(int)b.Y,(int)b.Width,(int)b.Height);
    }
    static string? InputValue(AutomationElement el)=>el.TryGetCurrentPattern(ValuePattern.Pattern,out var p)?((ValuePattern)p).Current.Value:null;
    internal static bool SetFocusedWord(string word){
        var el=AutomationElement.FocusedElement;
        if(el==null||el.Current.ControlType!=ControlType.Edit||el.Current.IsPassword)
            throw new PageChangedException("输入焦点已变化");
        if(!el.TryGetCurrentPattern(ValuePattern.Pattern,out var pattern)||((ValuePattern)pattern).Current.IsReadOnly)return false;
        ((ValuePattern)pattern).SetValue(word);
        return true;
    }
    internal static bool SameRows(JsonArray a,JsonArray b)
    {
        if(a.Count!=b.Count)return false;
        // The counter slides up four pixels after each collocation selection.
        // Sorting by Y then puts its digits before the labels until it settles.
        // Match rows one-to-one; never mistake that animation for a new question.
        bool Counter(JsonNode r,JsonArray page)=>System.Text.RegularExpressions.Regex.IsMatch(r["text"]!.ToString().Trim(),@"^\d+$")&&
            page.Any(label=>label!["text"]!.ToString().Trim().TrimEnd(':','：') is "剩余机会" or "还需选中" &&
                (int)r["x"]!>=(int)label["x"]!+(int)label["w"]!-5&&(int)r["x"]!<=(int)label["x"]!+(int)label["w"]!+50&&Math.Abs((int)r["y"]!-(int)label["y"]!)<12);
        var remaining=b.ToList();
        foreach(var row in a) {
            var matches=remaining.Where(other=>row!["text"]!.ToString().Trim()==other!["text"]!.ToString().Trim()&&
                new[]{"x","y","w","h"}.All(field=>Math.Abs((int)row[field]!-(int)other[field]!)<=
                    (Counter(row,a)&&Counter(other,b)?field switch{"y"=>6,"w"=>6,"h"=>10,_=>2}:2))).ToArray();
            if(matches.Length==0)return false;
            remaining.Remove(matches[0]);
        }
        return true;
    }
    internal static bool CollocationCountersSettled(JsonArray rows)
    {
        foreach(string name in new[]{"剩余机会","还需选中"}) {
            var label=rows.FirstOrDefault(r=>r!["text"]!.ToString().Trim().TrimEnd(':','：')==name);
            if(label==null)continue; // Inline counters have no separate digit animation.
            var number=rows.Where(r=>System.Text.RegularExpressions.Regex.IsMatch(r!["text"]!.ToString().Trim(),@"^\d+$")&&
                (int)r["x"]!>=(int)label["x"]!+(int)label["w"]!-5&&Math.Abs((int)r["y"]!-(int)label["y"]!)<12).OrderBy(r=>(int)r!["x"]!).FirstOrDefault();
            if(number==null||Math.Abs((int)number["y"]!-(int)label["y"]!)>2||Math.Abs((int)number["h"]!-(int)label["h"]!)>2)return false;
        }
        return CollocationCounts(rows)!=null;
    }
    internal static void InvokeListening(nint hwnd)
    {
        var root=AutomationElement.FromHandle(hwnd);
        var matches=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.NameProperty,"播放"))
            .Cast<AutomationElement>().Where(el=>!el.Current.IsOffscreen&&el.Current.ControlType==ControlType.Text).ToArray();
        if(matches.Length!=1||TreeWalker.ControlViewWalker.GetParent(matches[0]) is not AutomationElement parent||
            !parent.TryGetCurrentPattern(InvokePattern.Pattern,out var pattern))throw new TargetPageException("未找到唯一的听力播放控件");
        ((InvokePattern)pattern).Invoke();
    }
    internal static bool SameAudioRows(JsonArray a,JsonArray b)
    {
        JsonArray Question(JsonArray values)=>new(values.Where(r=>r!["text"]!.ToString().Trim() is not ("播放按钮" or "播放")).Select(r=>r!.DeepClone()).ToArray());
        return SameRows(Question(a),Question(b));
    }
    internal static JsonArray Read(nint hwnd,Rectangle crop,bool full=false)
    {
        var origin=Native.Bounds(hwnd);
        var root=AutomationElement.FromHandle(hwnd);
        var docs=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Document));
        AutomationElement? doc=null;
        foreach(AutomationElement candidate in docs) {
            if(candidate.Current.IsOffscreen)continue;
            if(candidate.TryGetCurrentPattern(ValuePattern.Pattern,out var p)&&((ValuePattern)p).Current.Value.Contains("app.vocabgo.com/")){
                string url=((ValuePattern)p).Current.Value;
                if(url.Contains("/error/safetyVerify",StringComparison.OrdinalIgnoreCase))throw new VerificationRequiredException();
                doc=candidate;break;
            }
        }
        if(doc==null)throw new TargetPageException("当前窗口没有打开词达人页面，请选择微信中的词达人窗口");
        var modalIds=new HashSet<string>();
        var nextButtons=doc.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
        foreach(AutomationElement next in nextButtons) {
            if(next.Current.Name.Trim()!="下一题")continue;
            AutomationElement? container=TreeWalker.ControlViewWalker.GetParent(next);
            for(int i=0;i<6&&container!=null;i++,container=TreeWalker.ControlViewWalker.GetParent(container)) {
                var descendants=container.FindAll(TreeScope.Descendants,Condition.TrueCondition).Cast<AutomationElement>().ToArray();
                if(!descendants.Any(e=>e.Current.Name.Trim()=="用法")||!descendants.Any(e=>e.Current.Name.Trim()=="词义"))continue;
                foreach(AutomationElement child in container.FindAll(TreeScope.Descendants,Condition.TrueCondition))modalIds.Add(string.Join(",",child.GetRuntimeId()));
                break;
            }
        }
        var elements=doc.FindAll(TreeScope.Descendants,Condition.TrueCondition);
        var rows=new List<JsonObject>();
        foreach(AutomationElement el in elements) {
            var c=el.Current;
            if((c.IsOffscreen&&!full)||string.IsNullOrWhiteSpace(c.Name))continue;
            if(c.ControlType!=ControlType.Text&&c.ControlType!=ControlType.Button&&c.ControlType!=ControlType.Edit&&c.ControlType!=ControlType.Hyperlink&&c.ControlType!=ControlType.Header&&c.ControlType!=ControlType.ListItem)continue;
            var label=c.Name is "\ue63b" or "\ue606"?"播放按钮":c.Name;
            if(label.All(ch=>char.IsWhiteSpace(ch)||char.GetUnicodeCategory(ch)==System.Globalization.UnicodeCategory.PrivateUse))continue;
            var b=c.BoundingRectangle;
            var r=new Rectangle((int)b.X-origin.X-crop.X,(int)b.Y-origin.Y-crop.Y,(int)b.Width,(int)b.Height);
            if(!full&&(r.Width<1||r.Height<1||!new Rectangle(Point.Empty,crop.Size).Contains(new Point(r.X+r.Width/2,r.Y+r.Height/2))))continue;
            int feedback=0;bool selectedMeaning=false;
            if(MeaningText.IsOption(c.Name)) {
                var parent=TreeWalker.ControlViewWalker.GetParent(el);
                if(parent!=null)(feedback,selectedMeaning)=MeaningText.ReadFeedback(c.Name,
                    parent.FindAll(TreeScope.Children,Condition.TrueCondition).Cast<AutomationElement>().Select(sibling=>sibling.Current.Name));
            }
            var row=new JsonObject{["text"]=label,["score"]=1.0,["x"]=r.X,["y"]=r.Y,["w"]=r.Width,["h"]=r.Height,["editable"]=c.ControlType==ControlType.Edit,["control"]=c.ControlType.ProgrammaticName,["feedback"]=feedback,["selectedMeaning"]=selectedMeaning,["modal"]=modalIds.Contains(string.Join(",",el.GetRuntimeId()))};
            if(c.ControlType==ControlType.Edit&&!c.IsPassword&&InputValue(el) is string value&&(value.Length==0||FillEntry.IsWord(value)))row["inputValue"]=value;
            rows.Add(row);
        }
        return new JsonArray(rows.OrderBy(r=>(int)r["y"]!).ThenBy(r=>(int)r["x"]!).Select(r=>(JsonNode)r).ToArray());
    }
}
