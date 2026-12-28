using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;

namespace WordStudyDesktop;
sealed class PageChangedException(string message) : Exception(message);
static class Program
{
    [STAThread] static void Main(string[] args)
    {
        System.Windows.Forms.Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        System.Windows.Forms.Application.EnableVisualStyles();
        System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
        if(args.Length==2&&args[0]=="--local-mode-check"){
            string folder=Path.GetFullPath(args[1]);
            Directory.CreateDirectory(folder);
            System.Windows.Forms.Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            try{
                using var form=new MainForm(Path.Combine(folder,"isolated-data"),true,new OfflinePublicHandler());
                form.CheckLocalMode(folder);
            }catch(Exception error){
                File.WriteAllText(Path.Combine(folder,"local-mode.json"),new JsonObject{["ok"]=false,["error"]=error.ToString()}.ToJsonString());
                Environment.ExitCode=1;
            }
            return;
        }
#if DEBUG
        if(args.Length==2&&args[0]=="--menu-close-repro"){
            MenuCloseReproduction.Run(args[1]);return;
        }
#endif
        if(args.Length==2&&args[0]=="--listening-recovery-probe"){
            File.WriteAllText(args[1],ListeningRecoveryChecks.Run().GetAwaiter().GetResult().ToJsonString());return;
        }
        if(args.Length==3&&args[0]=="--collocation-question-probe"){
            File.WriteAllText(args[2],CollocationQuestionChecks.Run(args[1]).ToJsonString());return;
        }
        if(args.Length==3&&args[0]=="--diagnostic-report-probe"){
            string folder=Path.GetFullPath(args[2]);Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"diagnostic-check.json"),DiagnosticChecks.Run(args[1],folder).ToJsonString());return;
        }
        if(args.Length==2&&args[0]=="--portable-model-check"){
            string folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"portable-model-check.json"),PortableModelChecks.Run(folder).ToJsonString());return;
        }
        if(args.Length==2&&args[0]=="--model-download-check"){
            string folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"model-download-check.json"),ModelDownloadChecks.Run(folder).GetAwaiter().GetResult().ToJsonString());return;
        }
        if(args.Length is 3 or 4&&args[0]=="--model-free-package-check"){
            string folder=Path.GetFullPath(args[2]);Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"model-free-package-check.json"),ModelFreePackageChecks.Run(args[1],folder,args.Length==4?args[3]:null).GetAwaiter().GetResult().ToJsonString());return;
        }
        if(args.Length==2&&args[0]=="--speech-download-probe"){
            string folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);
            try{string zip=ModelDownload.Fetch(ModelDownload.Speech,folder,new Progress<string>(),CancellationToken.None).GetAwaiter().GetResult();var catalog=new ModelCatalog(folder,folder);string model=catalog.Import(zip,new Progress<string>(),CancellationToken.None).GetAwaiter().GetResult();File.WriteAllText(Path.Combine(folder,"speech-download-check.json"),new JsonObject{["downloaded"]=true,["sha256Verified"]=true,["imported"]=Directory.Exists(Path.Combine(model,"am")),["liveNetworkUsed"]=true}.ToJsonString());}
            catch(Exception error){File.WriteAllText(Path.Combine(folder,"speech-download-check.json"),new JsonObject{["error"]=error.GetType().Name,["message"]=error.Message}.ToJsonString());Environment.ExitCode=1;}return;
        }
        if(args.Length==2&&args[0]=="--answer-retry-probe"){
            try{File.WriteAllText(args[1],AnswerRetryChecks.Run().GetAwaiter().GetResult().ToJsonString());}
            catch(Exception ex){File.WriteAllText(args[1],new JsonObject{["ok"]=false,["error"]=ex.ToString()}.ToJsonString());Environment.ExitCode=1;}
            return;
        }
        if(args.Length==3&&args[0]=="--audio-identity-probe") {
            var input=JsonNode.Parse(File.ReadAllText(args[1]))!;
            File.WriteAllText(args[2],new JsonObject{["same"]=Accessible.SameAudioRows(input["before"]!.AsArray(),input["after"]!.AsArray())}.ToJsonString());return;
        }
        if(args.Length>0&&(args[0]=="--worker-probe"||args[0]=="--model-probe")) {
            try{using var local=new LocalModel();if(args[0]=="--model-probe")local.Start(Path.Combine(AppContext.BaseDirectory,"models","qwen2.5-3b-instruct-q4_k_m.gguf"),AppContext.BaseDirectory,CancellationToken.None).GetAwaiter().GetResult();using var client=new WorkerClient(AppContext.BaseDirectory,args[1]);object request=args.Length>3?JsonNode.Parse(File.ReadAllText(args[3]))!:new{op="status"};var value=client.Call(request).GetAwaiter().GetResult();File.WriteAllText(args[2],value.ToJsonString());}
            catch(Exception ex){File.WriteAllText(args[2],ex.ToString());}return;
        }
        if(args.Length>0&&args[0]=="--probe") {
            try {
        var w=Native.Windows().First(w=>w.Title.Contains("WeChatAppEx"));var b=Native.Bounds(w.Handle);
                var sw=Stopwatch.StartNew();var rows=Accessible.Read(w.Handle,new(0,0,b.Width,b.Height));
                File.WriteAllText(args[1],new JsonObject{["rows"]=rows,["uiaMs"]=sw.Elapsed.TotalMilliseconds}.ToJsonString());
            }catch(Exception ex){File.WriteAllText(args[1],new JsonObject{["error"]=ex.Message}.ToJsonString());}
            return;
        }
        System.Windows.Forms.Application.Run(new MainForm());
    }
}

sealed partial class MainForm : Form
{
    readonly ComboBox windows=new(){Width=390,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly TextBox endpoint=new(){Width=270,Text="http://127.0.0.1:18741/v1"};
    readonly TextBox model=new(){Width=110,Text="local"};
    readonly Label memberStatus=new(){AutoSize=true,MaximumSize=new(710,0)};
    readonly Label status=new(){Text="选择微信中的词达人窗口，然后读取当前题。",AutoSize=true,ForeColor=Color.DarkGreen};
    readonly ListBox texts=new(){Dock=DockStyle.Fill,SelectionMode=SelectionMode.MultiExtended};
    readonly TextBox log=new(){Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical};
    readonly PictureBox picture=new(){Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=Color.FromArgb(235,239,237)};
    readonly ComboBox kind=new(){Width=120,DropDownStyle=ComboBoxStyle.DropDownList};
    readonly TextBox fill=new(){Width=140,PlaceholderText="填词完整单词"};
    readonly string rootData;
    string data=>worker.DataDirectory;
    readonly WorkerClient worker;
    readonly LocalModel localModel=new();
    readonly System.Windows.Forms.Timer escape=new(){Interval=100};
    CancellationTokenSource? run;
    WindowItem? target;
    Rectangle? region;
    Size targetSize;
    JsonArray? rows,pendingRows;
    JsonArray? navigationRows;
    JsonObject? plan,pending;
    FillEntry? fillEntry;
    Bitmap? shot;
    Bitmap? pendingShot;
    DateTime submittedAt;
    DateTime decisionStartedAt;
    DateTime lastProgressAt=DateTime.UtcNow;
    bool busy;
    bool practicing;
    string transcript="";
    bool observedCorrect;
    int listeningAttempt;
    JsonArray? listeningRows;
    int modelRetry;
    string lastModelError="";

    internal MainForm(string? dataRoot=null,bool smoke=false,System.Net.Http.HttpMessageHandler? accountHandler=null)
    {
        using(var iconStream=typeof(MainForm).Assembly.GetManifestResourceStream("WordStudyDesktop.AppIcon")??throw new IOException("应用图标缺失")){
            using var applicationIcon=new Icon(iconStream,32,32);Icon=(Icon)applicationIcon.Clone();ShowIcon=true;
        }
        rootData=dataRoot??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WordStudyDesktop");
        Directory.CreateDirectory(rootData);
        worker=new(AppContext.BaseDirectory,rootData,accountHandler);
        InitializeFeatures();worker.SpeechModelPath=preferences.Text("speechModel");
        InitializeInterface();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged+=SystemThemeChanged;
        Activated+=(_,_)=>{if(practicing){Stop();Say("已返回词学助手，任务已暂停；记录保留");}};
        if(!smoke)Shown+=async(_,_)=>await Startup();
        escape.Tick+=(_,_)=>{if(Native.GetAsyncKeyState(0x1B)<0)Stop();};escape.Start();
        FormClosing+=(_,_)=>{CloseInlinePages();Microsoft.Win32.SystemEvents.UserPreferenceChanged-=SystemThemeChanged;floatingBar?.Dispose();sidebarTips.Dispose();updateDownload?.Cancel();modelDownload?.Cancel();Stop();worker.Dispose();worker.Account.Dispose();localModel.Dispose();shot?.Dispose();picture.Image?.Dispose();};
        Say("准备开始");
    }
    async Task Guard(Func<Task> action)
    {
        if(busy){Say("正在处理，请先暂停或等待");return;}busy=true;SetWorking(true);
        if(run is null||run.IsCancellationRequested){run?.Dispose();run=new();listeningAttempt=0;listeningRows=null;modelRetry=0;lastModelError="";}
        try{await action();}catch(PracticeCompletedException){}catch(OperationCanceledException){Say("已暂停");}catch(Exception ex){Stop();Say(Friendly(ex));}finally{memberStatus.Text=worker.Account.Description;busy=false;SetWorking(false);}
    }
    void Diagnostic(string name,string content,bool append=false) {
        try{var folder=Path.Combine(data,"diagnostics");Directory.CreateDirectory(folder);if(append)File.AppendAllText(Path.Combine(folder,name),content);else File.WriteAllText(Path.Combine(folder,name),content);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void AppendData(string name,JsonObject entry){string line=entry.ToJsonString()+"\n";File.AppendAllText(Path.Combine(data,name),line);Diagnostic(name,line,true);}
    string lastVisibleLog="";
    void Say(string message){
        if(IsDisposed||Disposing)return;
        string? visible=RuntimeLog.Display(message);
        if(visible!=null){
            if(visible is "回答正确" or "回答错误"&&sessionStore?.Active?["questionNumber"]?.GetValue<int>() is int number&&number>0){
                string outcome=sessionStore.Active["multipleAnswers"]?.GetValue<bool>()==true?(visible=="回答正确"?"本次选词正确":"本次选词错误"):visible;
                visible=$"第 {number} 题 · {outcome}";
            }
            status.Text=visible;
            if(!RuntimeLog.StatusOnly(message)&&visible!=lastVisibleLog){log.AppendText($"{DateTime.Now:HH:mm:ss}  {visible}\r\n");lastVisibleLog=visible;if(log.TextLength>40000)log.Lines=log.Lines.TakeLast(200).ToArray();}
            if(floatingBar is {IsDisposed:false})floatingBar.Message.Text=visible;
        }
        try{AppendData("events.jsonl",new JsonObject{["at"]=DateTimeOffset.Now.ToString("O"),["message"]=message});if(sessionDirectory==data)sessionStore?.Append("status",new JsonObject{["message"]=Redact(message)});}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){status.Text=message+"（记录写入失败，请检查磁盘空间与权限）";}
    }
    void RefreshWindows(){
        var previous=(windows.SelectedItem as WindowItem)?.Handle;
        var available=Native.Windows();windows.Items.Clear();windows.Items.AddRange(available.Cast<object>().ToArray());
        if(available.Count>0){var preferred=available.FirstOrDefault(w=>w.Handle==previous)??available.FirstOrDefault(w=>w.Title.Contains("WeChatAppEx"))??available[0];windows.SelectedItem=preferred;}
    }
    void Bind(){var w=windows.SelectedItem as WindowItem??throw new Exception("请先打开电脑微信里的词达人");if(target?.Handle!=w.Handle){target=w;region=null;rows=null;plan=null;fillEntry=null;}var b=Native.Bounds(w.Handle);targetSize=b.Size;}
    async Task FocusTarget(){if(target==null)throw new Exception("请先选择目标窗口");Native.SetForegroundWindow(target.Handle);await Task.Delay(180);if(Native.GetForegroundWindow()!=target.Handle)throw new Exception("请手动将词达人窗口切到前台后重试");}
    Rectangle Crop(){var b=Native.Bounds(target!.Handle);if(b.Size!=targetSize)throw new Exception("目标窗口尺寸已变化，请重新读取和校准");return region??new(0,0,b.Width,b.Height);}
    CancellationToken Token=>run?.Token??CancellationToken.None;
    async Task Read(bool report=true,bool review=false,CancellationToken? cancellation=null)
    {
        
        var readToken=cancellation??Token;
        string owner=worker.Account.OwnerKey;
        readToken.ThrowIfCancellationRequested();var sw=Stopwatch.StartNew();var crop=Crop();
        using var current=CaptureTarget(crop);
        JsonArray read;
        string source="Windows文字";
        try{
            var handle=target!.Handle;
            read=await Task.Run(()=>Accessible.Read(handle,crop),readToken).WaitAsync(readToken);
            if(read.Count<2)throw new Exception("可访问性文字不足");
        }
        catch(TargetPageException){throw;}
        catch(VerificationRequiredException){throw;}
        catch(OperationCanceledException){throw;}
        catch {source="OCR";var path=Path.Combine(data,"current.png");current.Save(path);var result=await worker.Call(new{op="read",path},readToken);read=result["rows"]!.DeepClone().AsArray();}
        if(review){
            var path=Path.Combine(data,"ocr-review.png");current.Save(path);var check=await worker.Call(new{op="read",path,review=true},readToken);
            read=OcrReview.Agree(read,check["rows"]!.AsArray());Say("已复核当前画面文字；不一致的目标保持低置信度，未猜测提交");
        }
        readToken.ThrowIfCancellationRequested();if(owner!=worker.Account.OwnerKey)throw new LocalStateException("账号已变化，当前页面读取已取消");
        rows=read;shot?.Dispose();shot=new Bitmap(current);picture.Image?.Dispose();picture.Image=new Bitmap(current);
        if(rows.Count>0)rows[0]!["slotCount"]=Native.BlankSlots(current);
        foreach(var r in rows.OfType<JsonObject>())if(System.Text.RegularExpressions.Regex.IsMatch(r["text"]!.ToString().Trim(),"^[A-Za-z][A-Za-z' -]*$"))
        {
            var rectangle=new Rectangle((int)r["x"]!,(int)r["y"]!,(int)r["w"]!,(int)r["h"]!);
            r["marked"]=Native.GreenInk(current,rectangle);
            if(r["text"]!.ToString().Length<=3&&rectangle.Top<current.Height*.35)r["inputHint"]=Native.InputUnderline(current,rectangle);
        }
        texts.Items.Clear();for(int i=0;i<rows.Count;i++)texts.Items.Add($"{i:00}   {rows[i]!["text"]}");
        if(report)Say($"{source}：{rows.Count} 行，{sw.Elapsed.TotalMilliseconds:F0} ms");
        // Keep diagnostics local; never upload account data or screenshots.
        File.WriteAllText(Path.Combine(data,"current-rows.json"),rows.ToJsonString());
        Diagnostic("current-rows.json",rows.ToJsonString());
        if(CompleteRewardIfVisible())throw new PracticeCompletedException();
    }
    async Task Analyze(bool execute)
    {
        
        if(execute&&pending!=null)throw new Exception("上一操作结果尚未核对，未重复提交");
        decisionStartedAt=DateTime.UtcNow;
        var sw=Stopwatch.StartNew();await Read();
        if(await CompleteOnSelection())return;
        if(PracticeCompletion.IsMenu(rows!))throw new LocalStateException("请先进入练习题，再开始答题");
        var notice=await worker.Call(new{op="notice",rows},Token);
        plan=notice["plan"]?.DeepClone().AsObject();
        bool closingNotice=plan!=null;
        if(!closingNotice&&execute){
            if(fillEntry is { } entry){
                if(!FillEntry.HasFeedback(rows!)&&entry.HasSamePrompt(rows!)){
                    SubmitFill(entry);
                    return;
                }
                fillEntry=null;
            }
            if(!FillEntry.HasFeedback(rows!)&&rows!.Any(r=>r?["text"]?.ToString().Trim()=="提交")){
                var fields=FillEntry.Fields(rows!);
                if(fields.Length==1&&FillEntry.HasExistingText(rows![fields[0]]!))
                    throw new FillNeedsInputException("已暂停：输入框已有内容。请核对大小写后提交，或清空输入框再继续");
            }
        }
        Sessions.BeginPage(rows!);
        Sessions.Diagnostic("page_detected",new(){["page"]=SessionStore.DiagnosticText(rows!),["durationMs"]=sw.Elapsed.TotalMilliseconds});
        if(plan==null&&string.IsNullOrEmpty(transcript)&&NeedsAudio())await ResolveListening();
        async Task<JsonObject> Solve(){
            try{
                var result=await worker.Call(new{op="solve",rows,endpoint=endpoint.Text,model=model.Text,transcript,allow_model=true,feedback=observedCorrect?"correct":"",timeout=20,retry=modelRetry,last_error=lastModelError},Token);
                Sessions.ModelEvents(worker.LastModelEvents);return result;
            }catch(Exception error){
                Sessions.ModelEvents(worker.LastModelEvents);Sessions.Diagnostic("decision_failed",new(){["errorClass"]=error.GetType().Name,["errorMessage"]=Redact(error.Message)});throw;
            }
        }
        try{plan??=await Solve();}
        catch(ModelUnavailableException) when(endpoint.Text.TrimEnd('/')=="http://127.0.0.1:18741/v1") {
            Say("本地模型尚未启动，正在自动加载…");
            var before=rows!.DeepClone().AsArray();
            await StartModel();await FocusTarget();await Read(false);
            if(!Accessible.SameRows(before,rows!)){transcript="";throw new PageChangedException("模型加载期间页面已变化，重新识别当前题");}
            plan=await Solve();
        }
        double ms=sw.Elapsed.TotalMilliseconds;string k=plan["kind"]!.ToString();
        Sessions.Decision(plan,ms);
        string answerSource=plan["source"]?.ToString()=="server-bank"?"服务器匹配":plan["source"]?.ToString()??"";
        Say($"{k} · {answerSource} · 决策 {ms:F0} ms · {plan["reason"]}");
        if(k=="unknown"&&plan["source"]?.ToString()=="verification")throw new VerificationRequiredException();
        if(k=="unknown")throw new Exception(plan["reason"]?.ToString()??"答案不确定");
        if(k=="done"){Sessions.Complete("page_confirmed");Stop();RefreshRecords();Say("页面显示本次学习完成，记录已结束");return;}
        if(k=="wait")return;
        if(execute){await Execute(plan);if(closingNotice)await WaitForNoticeClosed();}
    }
    async Task PracticeRetry(Func<Task> action){
        await AnswerRetry.Run(action,PrepareRetry,new RetryState(lastProgressAt),Token);
    }
    async Task PrepareRetry(Exception error,int retry){
        modelRetry=retry;lastModelError=error.Message;
        Say($"遇到错误，正在重试 {retry}/2：{error.Message}");
        AppendData("retries.jsonl",new JsonObject{["at"]=DateTimeOffset.Now.ToString("O"),["retry"]=retry,["error"]=error.Message,["pending"]=pending!=null,["navigationPending"]=navigationRows!=null});
        transcript="";plan=null;await Task.Delay(350,Token);await FocusTarget();await Read(false,fillEntry==null);
    }
    async Task WaitForNoticeClosed()
    {
        var wait=Stopwatch.StartNew();
        while(wait.ElapsedMilliseconds<5000){
            await Task.Delay(100,Token);await Read(false);
            var notice=await worker.Call(new{op="notice",rows},Token);
            if(notice["visible"]?.GetValue<bool>()!=true){navigationRows=null;Say("提示已关闭，继续答题");return;}
        }
        throw new Exception("提示5秒内未关闭，已暂停以避免重复点击");
    }
    async Task Execute(JsonObject action)
    {
        
        if(rows==null||shot==null)throw new Exception("没有当前题目");
        await worker.Call(new{op="validate",plan=action,rows},Token);
        var crop=Crop();
        using(var check=CaptureTarget(crop)) {
            if(rows.All(r=>r!["control"]!=null)) {
                var fresh=await Task.Run(()=>Accessible.Read(target!.Handle,crop),Token);
                if(!Accessible.SameRows(rows,fresh))throw new PageChangedException("题干、选项或坐标已变化，请重新读取题目");
            } else if(!Native.Same(shot,check))throw new Exception("OCR页面已变化，请重新读取题目");
            shot.Dispose();shot=new Bitmap(check);
        }
        var ids=action["ids"]!.AsArray().Select(v=>v!.GetValue<int>()).ToArray();
        string k=action["kind"]!.ToString();if(ids.Length==0)return;
        if(k!="continue"&&pending!=null)throw new Exception("上一操作仍待核对，未重复提交");
        var original=rows.DeepClone().AsArray();
        if(k=="fill"){await StartFill(action,original,crop);return;}
        if(k!="continue")Sessions.Submitted(original);
        using var baseline=new Bitmap(shot);var actionStartedAt=DateTime.UtcNow;
        void MarkPending(){pending=action.DeepClone().AsObject();pendingRows=original;pendingShot?.Dispose();pendingShot=new Bitmap(baseline);submittedAt=actionStartedAt;}
        if(k=="continue")observedCorrect=false;
        foreach(int id in ids) {
            
            Token.ThrowIfCancellationRequested();var row=original[id]!.AsObject();
            if(ids.Length>1){await Read();row=Accessible.AnswerChunk(rows!,row);}
            ClickTarget(crop,(int)row["x"]!+(int)row["w"]!/2,(int)row["y"]!+(int)row["h"]!/2);
            if(k=="continue")navigationRows=original.DeepClone().AsArray();
            else if(pending==null)MarkPending();
            await Task.Delay(70,Token);
        }
        AnswerSent(action,original);
    }
    bool HasFillFocus(JsonNode field,Rectangle crop){
        var focus=Accessible.FocusedInput(target!.Handle);
        var origin=Native.Bounds(target.Handle).Location+new Size(crop.Location);
        return focus is { } bounds&&FillEntry.FocusMatches(field,bounds,origin);
    }
    async Task StartFill(JsonObject action,JsonArray original,Rectangle crop){
        var entry=new FillEntry(original,action.DeepClone().AsObject());
        var fields=FillEntry.Fields(original);
        if(fields.Length!=1||fields[0]!=action["ids"]![0]!.GetValue<int>()||entry.FindSubmit(original)==null)
            throw new PageChangedException("未确认唯一填词输入框和提交按钮");
        var field=original[fields[0]]!;
        if(FillEntry.HasExistingText(field))
            throw new FillNeedsInputException("已暂停：输入框已有内容。请核对大小写后提交，或清空输入框再继续");
        if(Control.IsKeyLocked(Keys.CapsLock)&&entry.Word.Any(char.IsLower))
            throw new FillNeedsInputException("已暂停：大写锁定（Caps Lock）已开启。请关闭后再继续填词");
        ClickTarget(crop,(int)field!["x"]!+(int)field["w"]!/2,(int)field["y"]!+(int)field["h"]!/2);
        await Task.Delay(40,Token);
        if(!HasFillFocus(field,crop)||Native.GetForegroundWindow()!=target!.Handle)
            throw new PageChangedException("没有确认到当前填词框的焦点，未输入");
        if(!Accessible.SetFocusedWord(entry.Word)){
            SendKeys.SendWait("^a");SendKeys.SendWait(entry.Word);
        }
        fillEntry=entry;
        await Task.Delay(75,Token);
        await Read(false);
        SubmitFill(entry);
    }
    void SubmitFill(FillEntry entry){
        if(FillEntry.HasFeedback(rows!)){fillEntry=null;return;}
        var button=entry.FindSubmit(rows!)??throw new PageChangedException("未能定位当前题的提交按钮，已保留填入内容");
        Token.ThrowIfCancellationRequested();
        var actionStartedAt=DateTime.UtcNow;
        ClickTarget(Crop(),(int)button["x"]!+(int)button["w"]!/2,(int)button["y"]!+(int)button["h"]!/2);
        pending=entry.Action;pendingRows=entry.Original;submittedAt=actionStartedAt;
        pendingShot?.Dispose();pendingShot=null;
        fillEntry=null;
        Sessions.Submitted(entry.Original);
        AnswerSent(entry.Action,entry.Original);
    }
    void AnswerSent(JsonObject action,JsonArray original){
        string k=action["kind"]!.ToString();
        var ids=action["ids"]!.AsArray().Select(v=>v!.GetValue<int>());
        JournalAnswer("submitted-unconfirmed",action,original);
        if(k!="continue"){
            var executed=new JsonObject{["source"]=action["source"]?.DeepClone(),["success"]=true};
            if(action["source"]?.ToString()!="server-bank")executed["parsedAction"]=SessionStore.DiagnosticAction(action);
            Sessions.Diagnostic("action_executed",executed);Sessions.Diagnostic("answer_submitted");
        }else if(ids.Any(i=>original[i]?["text"]?.ToString().Trim() is "继续" or "下一题" or "继续学习"))Sessions.MarkNavigation();
        lastProgressAt=DateTime.UtcNow;
        transcript="";listeningAttempt=0;listeningRows=null;modelRetry=0;lastModelError="";Say("已提交，等待页面反馈；尚未记为正确");
    }
    async Task ConfirmPending()
    {
            if(pending!=null) {
                var wait=Stopwatch.StartNew();bool confirmed=false;int notices=0;var collocationFeedback=new CollocationFeedback();
                while(wait.ElapsedMilliseconds<5000) {
                    await Task.Delay(90,Token);await Read(false);string text=string.Join("\n",rows!.Select(r=>r!["text"]!.ToString()));
                    if(await RecoverInterruptedChoice())return;
                    var notice=await worker.Call(new{op="notice",rows},Token);
                    if(notice["plan"] is JsonObject close){
                        if(++notices>3)throw new Exception("提示连续出现，已暂停");
                        await Execute(close);await WaitForNoticeClosed();wait.Restart();continue;
                    }
                    int color=0;
                    if(pending!["kind"]!.ToString()=="sentence"&&pendingRows!=null&&rows!.Any(r=>r!["text"]!.ToString().Trim()=="继续")) {
                        var ids=pending["ids"]!.AsArray().Select(v=>v!.GetValue<int>()).ToArray();
                        int top=ids.Min(i=>(int)pendingRows[i]!["y"]!);
                        string Normalize(string value)=>string.Concat(value.ToLowerInvariant().Where(char.IsLetterOrDigit));
                        var expected=Normalize(string.Concat(ids.Select(i=>pendingRows[i]!["text"]!.ToString())));
                        var actual=Normalize(string.Concat(rows!.Where(r=>r!["marked"]?.GetValue<bool>()==true&&(int)r["y"]!<top-20).Select(r=>r!["text"]!.ToString())));
                        if(actual==expected)color=1;
                    }
                    if(pending!["kind"]!.ToString()=="collocation"&&pendingRows!=null) {
                        var before=Accessible.CollocationCounts(pendingRows);var after=Accessible.CollocationCounts(rows!);
                        if(before!=null) {
                            color=collocationFeedback.Observe(before.Value,after,Accessible.CollocationCountersSettled(rows!),
                                (DateTime.UtcNow-submittedAt).TotalMilliseconds);
                        }
                    }
                    if(pending!["kind"]!.ToString()=="choice"&&pendingRows!=null&&pendingShot!=null&&shot!=null) {
                        int id=pending["ids"]![0]!.GetValue<int>();var r=pendingRows[id]!;
                        var matching=rows!.Where(v=>v!["text"]!.ToString()==r["text"]!.ToString()).ToArray();
                        if(matching.Any(v=>v!["feedback"]?.GetValue<int>()==-1))color=-1;
                        else if(matching.Any(v=>v!["feedback"]?.GetValue<int>()==1)&&rows!.Any(v=>v!["text"]!.ToString().Trim()=="继续"))color=1;
                        if(matching.Length==1&&Math.Abs((int)matching[0]!["y"]!-(int)r["y"]!)<5)
                            color=color!=0?color:Native.Feedback(pendingShot,shot,new((int)r["x"]!,(int)r["y"]!,(int)r["w"]!,(int)r["h"]!));
                    }
                    bool collocationPending=pending!["kind"]!.ToString()=="collocation";
                    if(color<0||(!collocationPending&&(text.Contains("回答错误")||text.Contains("再试一次")))) {
                        await Record("wrong");
                        Say("页面判错，已记录错误并继续作答");
                        await Task.Delay(300,Token);await Read(false);
                        var retry=rows!.OfType<JsonObject>().Where(r=>r["text"]!.ToString().Trim()=="再试一次").ToArray();
                        if(retry.Length==1){var r=retry[0];ClickTarget(Crop(),(int)r["x"]!+(int)r["w"]!/2,(int)r["y"]!+(int)r["h"]!/2);await Task.Delay(650,Token);}
                        confirmed=true;break;
                    }
                    if(color>0||(!collocationPending&&(text.Contains("回答正确")||text.Contains("答对了")))){double duration=(DateTime.UtcNow-submittedAt).TotalMilliseconds;double total=(DateTime.UtcNow-decisionStartedAt).TotalMilliseconds;await Record("correct");Say($"已确认反馈：提交至反馈 {duration:F0} ms，本题识别至反馈 {total:F0} ms");File.AppendAllText(Path.Combine(data,"timings.jsonl"),new JsonObject{["at"]=DateTimeOffset.Now.ToString("O"),["submitToFeedbackMs"]=duration,["questionToFeedbackMs"]=total}.ToJsonString()+"\n");confirmed=true;break;}
                }
                if(!confirmed)throw new Exception("5秒内未确认反馈，已暂停。请核对上一题后标注结果");
            }
    }
    async Task StartLoop()
    {
        
        Bind();run?.Dispose();run=new();
        Say("正在准备答题…");
        BeginSession();practicing=true;
        try{
        await FocusTarget();await CheckResumeFence();
        await worker.Call(new{op="reset_lesson",started=Sessions.Active?["startedAt"]?.GetValue<long>()},Token);
        lastProgressAt=DateTime.UtcNow;bool focused=false;
        var retryState=new RetryState(lastProgressAt);var lastRecovery=lastProgressAt;
        async Task Round(){
            if(!focused){await FocusTarget();focused=true;}
            if((DateTime.UtcNow-(lastProgressAt>lastRecovery?lastProgressAt:lastRecovery)).TotalSeconds>8)throw new Exception("页面8秒内未推进");
            if(navigationRows!=null) {
                var changed=Stopwatch.StartNew();
                do{await Task.Delay(80,Token);await Read(false);if(!Accessible.SameRows(navigationRows,rows!)){navigationRows=null;break;}}while(changed.ElapsedMilliseconds<5000);
                if(navigationRows!=null)throw new Exception("页面未切换，已暂停以避免重复点击");
            }
            await ConfirmPending();
            await Analyze(true);
            await Task.Delay(100,Token);
        }
        while(!Token.IsCancellationRequested){
            try{
                await AnswerRetry.Run(Round,async(error,retry)=>{
                    await PrepareRetry(error,retry);lastRecovery=DateTime.UtcNow;
                },retryState,Token);
                retryState.ObserveProgress(lastProgressAt);
            }catch(VerificationRequiredException){
                await WaitForVerification();
            }
        }
        }finally{practicing=false;}
    }
    async Task WaitForVerification()
    {
        verificationInterruptedPending=pending!=null;
        Sessions.Pause();
        Say("词达人要求安全验证，等待本人完成；验证期间不点击、不提交");
        Diagnostic("state.json",new JsonObject{["status"]="verification-required",["at"]=DateTimeOffset.Now.ToString("O")}.ToJsonString());
        bool prompted=false;
        while(true) {
            await Task.Delay(500,Token);
            try{
                await Read(false);
                if(PracticeCompletion.CanResume(rows!)){
                    await Task.Delay(180,Token);
                    await Read(false);
                    if(PracticeCompletion.CanResume(rows!))break;
                }
                if(!prompted&&PracticeCompletion.IsMenu(rows!)){
                    Say("请回到当前练习，进入题目后将自动继续");
                    prompted=true;
                }
            }catch(VerificationRequiredException){prompted=false;}
            catch(TargetPageException) when(target!=null&&Native.IsWindow(target.Handle)){}
        }
        lastProgressAt=DateTime.UtcNow;
        Sessions.ResumeTiming();
        Say("安全验证页面已离开，重新核对当前页面与提交反馈");
        Diagnostic("state.json",new JsonObject{["status"]="running",["at"]=DateTimeOffset.Now.ToString("O")}.ToJsonString());
    }
    void Stop(){run?.Cancel();try{sessionStore?.Pause();}catch(IOException){status.Text="已暂停，记录保存失败，请检查磁盘空间与权限";}catch(UnauthorizedAccessException){status.Text="已暂停，无法保存记录，请检查数据目录权限";}}
    Task Manual()
    {
        if(rows==null||texts.SelectedIndices.Count==0)throw new Exception("请先读取题目，再选择目标文字行");
        var ids=texts.SelectedIndices.Cast<int>().ToArray();
        if(kind.Text=="sentence"&&!string.IsNullOrWhiteSpace(fill.Text)) ids=fill.Text.Split(',').Select(int.Parse).ToArray();
        plan=new JsonObject{["kind"]=kind.Text,["ids"]=new JsonArray(ids.Select(i=>JsonValue.Create(i)).ToArray()),["text"]=kind.Text=="fill"?fill.Text:"",["source"]="manual"};
        Say("已生成标注答案。组句按文字行顺序排列；点击执行当前答案可提交");return Task.CompletedTask;
    }
    async Task Record(string outcome)
    {
        if(pending==null||pendingRows==null)throw new Exception("没有待确认的已提交答案");
        var result=await worker.Call(new{op="record",rows=pendingRows,plan=pending,outcome},Token);
        string selected=pending["kind"]?.ToString()=="fill"?pending["text"]?.ToString()??"":string.Join(" ",pending["ids"]!.AsArray().Select(i=>pendingRows[i!.GetValue<int>()]!["text"]!.ToString()));
        Sessions.Feedback(outcome,selected);
        Sessions.Diagnostic("feedback_timing",new(){["submitToFeedbackMs"]=(DateTime.UtcNow-submittedAt).TotalMilliseconds,["decisionToFeedbackMs"]=(DateTime.UtcNow-decisionStartedAt).TotalMilliseconds});
        JournalAnswer("feedback-confirmed",pending,pendingRows,outcome);
        pending=null;pendingRows=null;pendingShot?.Dispose();pendingShot=null;observedCorrect=outcome=="correct";
        Say($"已记录{(outcome=="correct"?"正确":"错误")}反馈，题库 {result["count"]} 条");
    }
    void JournalAnswer(string stage,JsonObject answer,JsonArray question,string? outcome=null){
        AppendData("session.jsonl",AnswerJournal.Entry(stage,answer,question,rows,outcome));
    }
    bool NeedsAudio()
    {
        if(rows==null||!rows.Any(r=>r!["text"]!.ToString().Trim() is "播放" or "播放按钮"))return false;
        var labels=rows.Select(r=>r!["text"]!.ToString().Trim()).ToHashSet();
        if(labels.Contains("今日打卡成功")||(labels.Contains("恭喜您")&&(labels.Contains("积分")||labels.Contains("能量包"))))return false;
        if(rows.Any(r=>r!["text"]!.ToString().Trim()=="继续"))return false;
        int meanings=rows.Count(r=>MeaningText.IsOption(r!["text"]!.ToString()));
        bool english=rows.Any(r=>System.Text.RegularExpressions.Regex.IsMatch(r!["text"]!.ToString(),"^[A-Za-z][A-Za-z '-]+$"));
        return meanings>=3&&!english;
    }
    async Task ResolveListening()
    {
        var elapsed=Stopwatch.StartNew();
        var original=rows!.DeepClone().AsArray();
        if(listeningRows==null||!Accessible.SameAudioRows(listeningRows,original)){listeningAttempt=0;listeningRows=original.DeepClone().AsArray();}
        JsonObject? lastMiss=null;
        bool quiet=preferences.Flag(QuietListeningPreference);
        bool allowPlayback=quiet||preferences.Flag(ListeningPlaybackPreference);
        bool extendSilentWait=preferences.Flag(ListeningExtendedWaitPreference);
        void LogMiss(bool willPlay){
            var diagnostic=lastMiss?.DeepClone().AsObject()??new JsonObject();diagnostic["at"]=DateTimeOffset.Now.ToString("O");
            diagnostic["playbackFallback"]=willPlay;
            diagnostic["elapsedMs"]=elapsed.ElapsedMilliseconds;
            AppendData("listening-metadata.jsonl",diagnostic);
        }
        async Task Capture(int attempt){
            LogMiss(true);
            Say(quiet?"正在静默识别听力…":"暂未确认听力答案，正在播放音频识别…");await ListenQuestion(attempt,quiet);
        }
        Task<bool> Lookup(CancellationToken cancellation)=>TryListeningData(original,result=>lastMiss=result,cancellation);
        bool CanPoll()=>lastMiss?["status"]?.ToString()!="unavailable";
        bool CanWaitForUpdate(){
            if(!extendSilentWait||lastMiss?["diagnostics"] is not JsonObject reasons||reasons.ContainsKey("ambiguous_profiles"))
                return false;
            return reasons.Any(reason=>reason.Key is "different_options" or "different_mode" or "store_changed" or "store_incomplete")||
                (reasons.Count==1&&reasons.ContainsKey("no_live_topic"));
        }
        if(quiet){
            if(await Lookup(Token))return;
            try{
                await Capture(1);
                await Lookup(Token);
                return;
            }catch(Exception ex) when(ex is LowConfidenceHearingException or TimeoutException){
                transcript="";
                Say(ex is TimeoutException?"听力设备准备超时，继续免播放核对…":"音频未能确定唯一答案，继续免播放核对…");
            }
        }
        if(!allowPlayback||quiet){
            await ListeningRecovery.WaitForSilentCache(Lookup,CanPoll,
                ()=>Say("正在核对听力题…（Esc 可暂停）"),()=>LogMiss(false),Token,
                canWaitForUpdate:CanWaitForUpdate,
                waitingForUpdate:()=>Say("当前听力题还未就绪，将自动继续核对（Esc 可暂停）"));
            return;
        }
        await ListeningRecovery.Resolve(()=>Lookup(Token),Capture,
            ()=>Say("听力暂未确认，正在核对当前题目…"),Token,maxCaptures:1,
            prePlaybackWaits:!quiet&&listeningAttempt==0?[120,240]:null,canPoll:CanPoll);
    }
    async Task<bool> TryListeningData(JsonArray original,Action<JsonObject> miss,CancellationToken cancellation)
    {
        async Task<JsonObject?> Lookup()
        {
            cancellation.ThrowIfCancellationRequested();
            if(Native.GetForegroundWindow()!=target!.Handle)throw new TargetWindowInactiveException();
            JsonObject? result=null;
            try{result=await worker.Call(new{op="resolve_audio",rows},cancellation);}
            catch(Exception ex) when(ex is not (OperationCanceledException or LocalStateException or VerificationRequiredException)){
                miss(new(){["status"]="unavailable",["errorType"]=ex.GetType().Name});
            }
            await Read(false,cancellation:cancellation);
            if(!Accessible.SameAudioRows(original,rows!))throw new PageChangedException("核对听力数据时题目已变化，重新识别");
            return result;
        }
        var first=await Lookup();
        if(first?["found"]?.GetValue<bool>()==true) {
            var second=await Lookup();
            if(second==null)return false;
            var identity=second["identity"]?.ToString();var word=second["word"]?.ToString();
            if(second["found"]?.GetValue<bool>()==true&&!string.IsNullOrEmpty(identity)&&!string.IsNullOrEmpty(word)&&
                first["identity"]?.ToString()==identity&&first["word"]?.ToString()==word) {
                transcript=word;
                AppendData("listening-metadata.jsonl",new JsonObject{["at"]=DateTimeOffset.Now.ToString("O"),["source"]=second["source"]?.ToString(),["status"]="confirmed"});
                Say("听力题已核对，正在答题…");return true;
            }
            miss(new(){["status"]="unconfirmed",["diagnostics"]=second["diagnostics"]?.DeepClone()});
        }else if(first!=null)miss(new(){["status"]="not_matched",["diagnostics"]=first["diagnostics"]?.DeepClone()});
        return false;
    }
    async Task ListenQuestion(int attempt,bool quiet)
    {
        attempt=++listeningAttempt;
        // Idempotent on a warm worker, also covers restart or model changes.
        try{await worker.Call(new{op="warm_speech"},Token);}
        catch(Exception ex) when(quiet&&ex is not OperationCanceledException){
            throw new LowConfidenceHearingException("听力模型未就绪");
        }
        catch(TimeoutException){Say("听力预热超时，正在重启识别进程重试…");await worker.Call(new{op="warm_speech"},Token);}
        var original=rows!.DeepClone().AsArray();
        {
            await Read(false);
            if(!Accessible.SameAudioRows(original,rows!))throw new PageChangedException("听力题目已变化，重新读取当前题");
            Say(quiet?"正在静默识别听力…":$"正在采集听力 {attempt}/3；未确认时会重新核对并自动重试…");
            var readyPath=Path.Combine(data,"listen-ready.txt");File.Delete(readyPath);
            using var capture=CancellationTokenSource.CreateLinkedTokenSource(Token);
            var options=rows!.Where(r=>MeaningText.IsOption(r!["text"]!.ToString())).Select(r=>r!["text"]!.ToString()).ToArray();
            Native.GetWindowThreadProcessId(target!.Handle,out uint pid);
            object request=quiet?new{op="listen",pid,hwnd=target.Handle.ToInt64(),notify_ready=true,options,attempt,seconds=3.0}
                :new{op="listen",notify_ready=true,options,attempt,seconds=attempt==1?3.0:4.5};
            var recording=worker.Call(request,capture.Token);
            JsonObject result;
            try {
                var readyWait=Stopwatch.StartNew();
                while(!File.Exists(readyPath)&&!recording.IsCompleted&&readyWait.ElapsedMilliseconds<5000)await Task.Delay(20,Token);
                long deviceReadyMs=readyWait.ElapsedMilliseconds;
                if(recording.IsCompleted){
                    var early=await recording;
                    if(quiet){
                        AppendData("listening.jsonl",new JsonObject{["at"]=DateTimeOffset.Now.ToString("O"),["result"]=early.DeepClone(),["reliable"]=false});
                        throw new LowConfidenceHearingException("静默听力未就绪");
                    }
                    throw new Exception("录音已结束但未能播放，已暂停");
                }
                if(!File.Exists(readyPath))throw new TimeoutException("录音设备5秒内未就绪");
                await Read(false);
                if(!Accessible.SameAudioRows(original,rows!))throw new PageChangedException("录音就绪后题目已变化，重新读取当前题");
                var play=rows!.OfType<JsonObject>().Where(r=>r["text"]!.ToString().Trim()=="播放按钮").ToArray();
                if(play.Length==0)play=rows!.OfType<JsonObject>().Where(r=>r["text"]!.ToString().Trim()=="播放").ToArray();
                if(play.Length!=1)throw new LowConfidenceHearingException("无法唯一定位听力播放按钮");
                if(quiet){
                    Native.GetWindowThreadProcessId(target.Handle,out uint current);
                    if(pid!=current||recording.IsCompleted||Native.GetForegroundWindow()!=target.Handle)throw new TargetWindowInactiveException();
                    Token.ThrowIfCancellationRequested();
                    Accessible.InvokeListening(target.Handle);
                }else{
                    var r=play[0];ClickTarget(Crop(),(int)r["x"]!+(int)r["w"]!/2,(int)r["y"]!+(int)r["h"]!/2);
                }
                long playMs=readyWait.ElapsedMilliseconds;
                result=await recording;
                result["deviceReadyMs"]=deviceReadyMs;
                result["playRequestedMs"]=playMs;
                result["responseMs"]=readyWait.ElapsedMilliseconds;
                await Read(false);
                result["pageCheckedMs"]=readyWait.ElapsedMilliseconds;
                if(!Accessible.SameAudioRows(original,rows!))throw new PageChangedException("录音期间题目已变化，丢弃转录并重新读取");
            } catch {
                capture.Cancel();try{await recording;}catch{}
                throw;
            } finally {File.Delete(readyPath);}
            if(quiet&&result["unavailable"]?.GetValue<bool>()==true)throw new LowConfidenceHearingException("未取得音频");
            var heard=result["transcript"]!.ToString().Trim().ToLowerInvariant();
            double confidence=result["confidence"]!.GetValue<double>();
            bool reliable=quiet?ListeningRecovery.ReliableQuiet(heard,confidence,result["uniqueChoice"]?.GetValue<bool>()==true)
                :ListeningRecovery.Reliable(heard,confidence);
            AppendData("listening.jsonl",new JsonObject{["at"]=DateTimeOffset.Now.ToString("O"),["attempt"]=attempt,["result"]=result.DeepClone(),["reliable"]=reliable,["rows"]=rows!.DeepClone()});
            if(!reliable)throw new LowConfidenceHearingException($"暂未确认听力（转录：{heard}，置信度：{result["confidence"]}，音量：{result["rms"]}）");
            transcript=heard;
        }
        await Read(false);Say("本地听力识别："+transcript);
    }
    async Task StartModel()=>await StartModel(true);
    async Task StartModel(bool interactive)
    {
        string path=preferences.Text("languageModel",Path.Combine(AppContext.BaseDirectory,"models","qwen2.5-3b-instruct-q4_k_m.gguf"));
        if(!File.Exists(path)) {
            Say("请先在设置中点击「下载语言模型」，下载完成后再开始答题");
            if(interactive)throw new IOException("尚未下载语言模型，请到设置下载或导入模型");
            return;
        }
        Say("正在加载本地模型并预热显卡，首次需要等待…");
        await localModel.Start(path,AppContext.BaseDirectory,Token);
        endpoint.Text="http://127.0.0.1:18741/v1";model.Text="local";
        Say("本地模型已就绪："+Path.GetFileName(path));
    }
    async Task CollectCards(bool continuous)
    {
        Bind();run?.Dispose();run=new();await FocusTarget();var seen=new HashSet<string>();
        async Task<JsonArray> ReadCard() {
            var current=await Task.Run(()=>Accessible.Read(target!.Handle,Crop(),true),Token);
            if(current.Any(r=>r!["text"]!.ToString().Trim()=="今日打卡成功"))throw new Exception("打卡提示遮挡了词卡，请关闭提示后继续采集；已采集数据会导出");
            return current;
        }
        async Task<JsonObject> Save(JsonArray card) {
            var saved=await worker.Call(new{op="learn_card",rows=card},Token);
            File.AppendAllText(Path.Combine(data,"course-card-evidence.jsonl"),new JsonObject{["at"]=DateTimeOffset.Now.ToString("O"),["word"]=saved["word"]!.ToString(),["rows"]=card.DeepClone()}.ToJsonString()+"\n");
            return saved;
        }
        try {
            do {
                Token.ThrowIfCancellationRequested();var crop=Crop();
                var all=await ReadCard();var result=await Save(all);var word=result["word"]!.ToString();
                if(!seen.Add(word)){Say("词卡未切换或已到末尾，停止采集；请核对导出词数");break;}
                var meanings=all.OfType<JsonObject>().Where(r=>MeaningText.IsOption(r["text"]!.ToString())).Select(r=>r["text"]!.ToString().Trim()).Distinct().ToArray();
                foreach(var meaning in meanings) {
                    var current=await ReadCard();
                    var matches=current.OfType<JsonObject>().Where(r=>r["text"]!.ToString().Trim()==meaning).ToArray();
                    if(matches.Length!=1)throw new Exception("词卡义项无法唯一定位，保留已采集数据");
                    var item=matches[0];
                    if(item["selectedMeaning"]?.GetValue<bool>()==true)continue;
                    if((int)item["y"]!<100||(int)item["y"]!+(int)item["h"]!>crop.Height-80)throw new Exception("义项位于屏幕外，已暂停；请滚动后续采");
                    ClickTarget(crop,(int)item["x"]!+(int)item["w"]!/2,(int)item["y"]!+(int)item["h"]!/2);
                    await Task.Delay(650,Token);
                    bool settled=false;
                    for(int retry=0;retry<6;retry++) {
                        var before=await ReadCard();await Task.Delay(200,Token);all=await ReadCard();
                        if(Accessible.SameRows(before,all)&&all.Any(r=>r!["text"]!.ToString().Trim()==meaning&&r["selectedMeaning"]?.GetValue<bool>()==true)){settled=true;break;}
                    }
                    if(!settled)throw new Exception("义项内容尚未稳定，保留已采集数据后暂停");
                    result=await Save(all);
                    if(result["word"]!.ToString()!=word)throw new Exception("词卡已被切换，停止采集");
                }
                Say($"已采集 {word}：释义 {result["meanings"]} 条，已读义项 {result["senses"]} 条，用法 {result["usages"]} 条，例句 {result["examples"]} 条；本次 {seen.Count} 词");
                if(!continuous)break;
                all=await ReadCard();var next=all.OfType<JsonObject>().Where(r=>r["text"]!.ToString().Trim()=="下一个").ToArray();
                if(next.Length!=1)throw new Exception("未找到唯一的下一张词卡，采集结束");
                var r=next[0];ClickTarget(crop,(int)r["x"]!+(int)r["w"]!/2,(int)r["y"]!+(int)r["h"]!/2);
                await Task.Delay(700,Token);
            } while(seen.Count<500);
        } finally {
            if(seen.Count>0) {
                var exported=await worker.Call(new{op="export_cards",words=seen.ToArray()});
                Say($"本次 {seen.Count} 词已导出：{exported["path"]}");
            }
        }
    }
    async void ChooseRegion()
    {
        if(shot==null){Say("请先读取当前题目");return;}
        using var bitmap=new Bitmap(shot);using var page=Dialog("拖动框选题目区域 · 松开确认");
        var picker=new RegionSelector(bitmap);page.Content.Controls.Add(picker);
        picker.Confirmed+=()=>{page.Result=DialogResult.OK;page.Close();};
        if(await ShowInline(page)==DialogResult.OK){var old=region??Rectangle.Empty;var selected=picker.Selection;region=new Rectangle(old.X+selected.X,old.Y+selected.Y,selected.Width,selected.Height);Say("已选择识别区域，请重新读取");}
    }
}

sealed class RegionSelector : Panel
{
    readonly PictureBox picture;
    Point start,end;
    bool dragging;
    internal Rectangle Selection {get;private set;}
    internal event Action? Confirmed;
    internal RegionSelector(Bitmap bitmap){
        Dock=DockStyle.Fill;
        picture=new(){Dock=DockStyle.Fill,Image=bitmap,SizeMode=PictureBoxSizeMode.StretchImage};Controls.Add(picture);
        Point Clamp(Point point)=>new(Math.Clamp(point.X,0,picture.Width),Math.Clamp(point.Y,0,picture.Height));
        picture.MouseDown+=(_,e)=>{if(e.Button!=MouseButtons.Left)return;start=end=Clamp(e.Location);dragging=true;picture.Capture=true;};
        picture.MouseMove+=(_,e)=>{if(dragging){end=Clamp(e.Location);picture.Invalidate();}};
        picture.Paint+=(_,e)=>{if(dragging)e.Graphics.DrawRectangle(Pens.SeaGreen,Math.Min(start.X,end.X),Math.Min(start.Y,end.Y),Math.Abs(end.X-start.X),Math.Abs(end.Y-start.Y));};
        picture.MouseUp+=(_,e)=>{
            if(!dragging||e.Button!=MouseButtons.Left)return;end=Clamp(e.Location);dragging=false;picture.Capture=false;picture.Invalidate();
            double sx=(double)bitmap.Width/Math.Max(1,picture.Width),sy=(double)bitmap.Height/Math.Max(1,picture.Height);
            Selection=new((int)(Math.Min(start.X,end.X)*sx),(int)(Math.Min(start.Y,end.Y)*sy),(int)(Math.Abs(end.X-start.X)*sx),(int)(Math.Abs(end.Y-start.Y)*sy));
            if(Selection.Width>30&&Selection.Height>30)Confirmed?.Invoke();
        };
    }
}
