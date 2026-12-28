using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace WordStudyDesktop;

sealed partial class MainForm
{
    DesktopPreferences preferences=null!;
    ModelCatalog catalog=null!;
    DesktopUpdates updater=null!;
    SessionStore? sessionStore;
    string sessionDirectory="";
    readonly ListView recordsList=new(){View=View.Details,FullRowSelect=true,CheckBoxes=true,Dock=DockStyle.Fill,MultiSelect=true};
    readonly Label recordPolicy=new(){AutoSize=true,MaximumSize=new(730,0)};
    readonly ListBox modelsList=new(){Width=720,Height=160,IntegralHeight=false};
    readonly Label modelsStatus=new(){AutoSize=true,MaximumSize=new(730,0)};
    readonly ListBox inboxList=new(){Dock=DockStyle.Fill,IntegralHeight=false};
    readonly TextBox inboxBody=new(){Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical};
    readonly Label inboxStatus=new(){AutoSize=true};
    readonly List<JsonObject> messageItems=new();
    readonly List<JsonObject> noticeItems=new();
    bool inboxNotices=true;
    string preparedUpdate="";
    readonly Label updateStatus=new(){AutoSize=true,MaximumSize=new(720,0)};
    CancellationTokenSource? updateDownload;
    CancellationTokenSource? modelDownload;
    Task? warming;
    int selectionConfirmations;
    bool resumeFence;
    SessionStore Sessions {get{if(sessionDirectory!=data){sessionDirectory=data;sessionStore=new(data);}return sessionStore!;}}
    void InitializeFeatures(){
        preferences=new(rootData);
        catalog=new(rootData,AppContext.BaseDirectory);
        updater=new(rootData,AppContext.BaseDirectory);
        DesktopTheme.Select(preferences.Text("theme","system"));
    }
    async Task Startup(){
        RefreshWindows();
        Say("准备开始");
        await StartupAuthorized();
        try{await RefreshNotices(true);}catch(Exception e){if(!IsDisposed)Say("公告暂未加载："+Friendly(e));}
    }
    async Task StartupAuthorized(){
        warming=WarmBackground();
        if(preferences.Flag("floatingControls"))ShowMiniBar();
        if(preferences.Text("checkUpdates","true")=="true")try{await CheckUpdates(true);}catch(Exception e){updateStatus.Text=Friendly(e);}
    }
    async Task PreloadSpeech(){
        if(!preferences.Flag(QuietListeningPreference)&&!preferences.Flag(ListeningPlaybackPreference))return;
        var timer=Stopwatch.StartNew();
        try{
            await worker.Call(new{op="warm_speech"});
            if(!IsDisposed&&!practicing)Say($"听力模型已就绪（{timer.ElapsedMilliseconds} ms）");
        }catch(Exception){
            // Audio is optional. The first actual request retries on the live worker.
            if(!IsDisposed&&!practicing)Say("听力模型暂未就绪，使用时将重试");
        }
    }
    async Task WarmBackground(){try{Say("正在检查模型保存位置…");await Task.Run(()=>catalog.MigrateLegacy(preferences));worker.SpeechModelPath=preferences.Text("speechModel");RefreshModels();await Task.WhenAll(PreloadSpeech(),StartModel(false));}catch(OperationCanceledException){}catch(Exception e){Say("模型迁移或预热暂未完成："+Friendly(e));}}
    static string Friendly(Exception e)=>e is OperationCanceledException?"操作已取消，本地数据保留":e is ApiFailure api?api.Message+(api.RetryAfter>0?$"（约 {api.RetryAfter} 秒后重试）":""):e is HttpRequestException?"服务连接暂不可用，请检查网络后重试":e.Message;
    static void OpenLink(string url)=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    void BeginSession(){
        if(updater.Blocks)throw new Exception("当前版本需要更新，请到设置完成电脑版更新");
        bool resuming=Sessions.Active!=null;Sessions.BeginOrResume();resumeFence=resuming&&pending==null&&Sessions.Active?["awaitingFeedback"]?.GetValue<bool>()==true;
        Sessions.Append(resuming?"session_resumed":"practice_started");RefreshRecords();
    }
    async Task CheckResumeFence(){
        if(!resumeFence)return;await Read(false);
        string old=Sessions.Active?["pageHash"]?.ToString()??Sessions.Active?["questionHash"]?.ToString()??"";
        if(SessionStore.PageHash(rows!)==old){
            bool correct=rows!.Any(row=>row?["feedback"]?.GetValue<int>()==1||Regex.IsMatch(row?["text"]?.ToString()??"","回答正确|答对了"));
            if(!correct)throw new Exception("上次提交的结果尚未确认，请先核对当前页面或手动进入下一题，再继续这一轮；未重复提交");
            observedCorrect=true;Sessions.Feedback("correct");
        }else Sessions.ResolveCheckpoint();
        resumeFence=false;
    }
    async Task AnswerOne(){
        Bind();BeginSession();practicing=true;
        try{await FocusTarget();await CheckResumeFence();memberStatus.Text=worker.Account.Description;await PracticeRetry(async()=>{Bind();await FocusTarget();await ConfirmPending();await Analyze(true);});}finally{practicing=false;Sessions.Pause();}
    }
    bool SelectionPage()=>rows!=null&&rows.Any(row=>row?["text"]?.ToString().Trim() is "选择单词" or "开始选词" or "开始练习");
    async Task<bool> CompleteOnSelection(){
        if(!SelectionPage()||(Sessions.Active?["submitted"]?.GetValue<int>()??0)==0){selectionConfirmations=0;return false;}
        if(++selectionConfirmations<2){await Task.Delay(180,Token);await Read(false);if(!SelectionPage()){selectionConfirmations=0;return false;}}
        Sessions.Complete("page_confirmed");Stop();Say("已确认返回选词界面，本轮记录已完成");RefreshRecords();return true;
    }
    void RefreshRecords(){
        recordsList.Items.Clear();
        foreach(var item in Sessions.Records()){
            string completion=item["completion"]?.ToString()??"",receipt=item["receipt"]?.ToString()??"";
            var row=new ListViewItem(DateTimeOffset.FromUnixTimeMilliseconds(item["startedAt"]!.GetValue<long>()).ToLocalTime().ToString("MM-dd HH:mm")){Tag=item["id"]!.ToString()};
            row.SubItems.Add(receipt.Length>0?"已上传":completion.Length>0?"已完成":"未结束");row.SubItems.Add(item["submitted"]?.ToString()??"0");row.SubItems.Add(TimeSpan.FromMilliseconds(item["activeDurationMs"]?.GetValue<long>()??0).ToString(@"hh\:mm\:ss"));row.SubItems.Add(receipt.Length>0?receipt:item["snapshotReceipt"]?.ToString()??"");recordsList.Items.Add(row);
        }
        recordPolicy.Text="记录保存在这台电脑上，可导出为 JSON 文件。";
    }
    string SelectedRecord(){if(recordsList.SelectedItems.Count!=1)throw new Exception("请先选择一条记录");return recordsList.SelectedItems[0].Tag!.ToString()!;}
    async void DeleteRecords(){
        try{
        if(busy){Say("请先暂停并等待当前操作结束");return;}
        var ids=recordsList.CheckedItems.Cast<ListViewItem>().Select(item=>item.Tag!.ToString()!).ToArray();
        if(ids.Length==0&&recordsList.SelectedItems.Count>0)ids=recordsList.SelectedItems.Cast<ListViewItem>().Select(item=>item.Tag!.ToString()!).ToArray();
        if(ids.Length==0){Say("请先勾选要删除的记录");return;}
        if(!await ConfirmInline("删除记录",$"删除所选 {ids.Length} 条本地记录？未结束会话也会清除，服务器已上传记录不受影响。"))return;
        foreach(string id in ids)Sessions.Delete(id);pending=null;pendingRows=null;resumeFence=false;RefreshRecords();Say("所选本地记录已删除");
            }catch(Exception error){Say(Friendly(error));}
    }
    async void ConfirmComplete(){
        try{
        if(busy){Say("请先暂停并等待当前操作结束");return;}
        if(Sessions.Active==null){Say("没有未结束会话");return;}
        if(!await ConfirmInline("确认结束当前一轮","仅在本轮已全部答完时确认。暂时休息或出错请保留会话。"))return;
        CompleteCurrentSession();RefreshRecords();Say("本轮已按用户确认结束");
            }catch(Exception error){Say(Friendly(error));}
    }
    internal static string Redact(string text)=>ReportPrivacy.Redact(text);
    static JsonNode? RedactNode(JsonNode? node)=>ReportPrivacy.Node(node);
    void ExportRecord(){
        try{string id=SelectedRecord();using var dialog=new SaveFileDialog{Filter="JSON 记录|*.json",FileName="词学助手-"+id+".json"};if(dialog.ShowDialog(this)==DialogResult.OK)File.WriteAllText(dialog.FileName,RedactNode(Sessions.Report(id))!.ToJsonString(new(){WriteIndented=true}),Encoding.UTF8);}catch(Exception e){Say(Friendly(e));}
    }
    void ExportDiagnostics(){
        using var dialog=new SaveFileDialog{Filter="JSON 诊断文件|*.json",FileName="词学助手-PC诊断.json"};if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        var report=new JsonObject{["platform"]="Windows",["version"]=Application.ProductVersion,["system"]=Environment.OSVersion.VersionString,["localProfileScoped"]=true,["events"]=Redact(log.Text),["screenshotsIncluded"]=false,["audioIncluded"]=false};
        File.WriteAllText(dialog.FileName,report.ToJsonString(new(){WriteIndented=true}),Encoding.UTF8);Say("当前本机诊断已导出，不包含截图或音频");
    }
    static FlowLayoutPanel DialogStack(InlinePage form){
        var host=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};
        host.ColumnStyles.Add(new(SizeType.Percent,50));host.ColumnStyles.Add(new(SizeType.Absolute,730));host.ColumnStyles.Add(new(SizeType.Percent,50));
        var frame=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};host.Controls.Add(frame,1,0);
        var panel=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Padding=new(24,0,24,24)};
        panel.ControlAdded+=(_,e)=>{if(e.Control is Label label)label.MaximumSize=new(650,0);};frame.Controls.Add(panel);var bar=new ModernScrollBar(panel);frame.Controls.Add(bar);form.Content.Controls.Add(host);bar.RefreshBar();return panel;
    }
    static TextBox Field(FlowLayoutPanel panel,string hint,bool password=false){panel.Controls.Add(Copy(hint,10));var box=new TextBox{UseSystemPasswordChar=password,MaxLength=128};var input=Input(box,610,hint);input.Margin=new(0,0,0,14);panel.Controls.Add(input);return box;}
    void ShowText(string title,string text)=>_=ShowTextPage(title,text);
    async Task ShowTextPage(string title,string text){
        using var form=Dialog(title,850,660);var panel=DialogStack(form);panel.AutoScroll=false;
        var body=new TextBox{Text=text,Multiline=true,ReadOnly=true,Width=650,ScrollBars=ScrollBars.Vertical,WordWrap=true,Margin=Padding.Empty};panel.Controls.Add(body);
        void ResizeBody()=>body.Height=Math.Max(180,form.Content.ClientSize.Height-24);
        form.Content.SizeChanged+=(_,_)=>ResizeBody();ResizeBody();DesktopTheme.Apply(form);await ShowInline(form);
    }
    void ShowLegal(string name){
        string path=Path.Combine(AppContext.BaseDirectory,"assets","legal",name);
        if(!File.Exists(path))path=Path.Combine(AppContext.BaseDirectory,"..","..","..","..","assets","legal",name);
        try{ShowText(name=="privacy.md"?"隐私政策":"用户协议",File.ReadAllText(path,Encoding.UTF8));}catch{Say("文档未找到，请使用完整发布包");}
    }
}
