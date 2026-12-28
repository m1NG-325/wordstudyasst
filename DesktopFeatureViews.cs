using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace WordStudyDesktop;

sealed partial class MainForm
{
    Control RecordsView(){
        var page=new TableLayoutPanel{RowCount=5,ColumnCount=1,Margin=Padding.Empty,Tag="page"};
        foreach(int h in new[]{55,56,54,48})page.RowStyles.Add(new(SizeType.Absolute,h));page.RowStyles.Add(new(SizeType.Percent,100));
        page.Controls.Add(Copy("练习记录",21),0,0);recordPolicy.Margin=new(0,0,0,10);recordPolicy.MaximumSize=new(730,0);page.Controls.Add(recordPolicy,0,1);
        var tools=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};
        tools.Controls.Add(ActionButton("继续这一轮",async()=>{string id=SelectedRecord();var item=Sessions.Read(id);if(item["completion"]?.ToString()!="")throw new Exception("这轮记录已经完成");if(Sessions.Active?["id"]?.ToString()!=id){Sessions.Activate(id);pending=null;pendingRows=null;navigationRows=null;fillEntry=null;}navigation[0].Button.PerformClick();await StartLoop();},width:120));
        tools.Controls.Add(PlainButton("导出记录",ExportRecord,120));tools.Controls.Add(PlainButton("刷新",RefreshRecords,80));
        var more=PlainButton("更多  ···",()=>{},100);more.Navigation=true;more.Click+=(_,_)=>{
            var menu=MenuFor(more);
            void Item(string label,Action action)=>menu.Items.Add(label,null,(_,_)=>{try{action();}catch(Exception e){Say(Friendly(e));}});
            Item("确认本轮完成",ConfirmComplete);Item("导出所选记录",ExportRecord);Item("全选 / 取消",()=>{bool all=recordsList.Items.Cast<ListViewItem>().All(i=>i.Checked);foreach(ListViewItem item in recordsList.Items)item.Checked=!all;});Item("删除所选记录",DeleteRecords);menu.Items.Add(new ToolStripSeparator());Item("导出应用诊断",ExportDiagnostics);menu.Show(more,new Point(0,more.Height));
        };tools.Controls.Add(more);page.Controls.Add(tools,0,2);
        var host=new Panel{Dock=DockStyle.Fill};recordsList.BorderStyle=BorderStyle.None;
        recordsList.Columns.Add("开始时间",145);recordsList.Columns.Add("状态",100);recordsList.Columns.Add("提交尝试",90);recordsList.Columns.Add("有效时间",100);recordsList.Columns.Add("反馈编号",320);
        recordsList.SizeChanged+=(_,_)=>recordsList.Columns[4].Width=Math.Max(200,recordsList.ClientSize.Width-438);
        recordsList.OwnerDraw=true;recordsList.DrawColumnHeader+=(_,e)=>{using var brush=new SolidBrush(DesktopTheme.Page);e.Graphics.FillRectangle(brush,e.Bounds);TextRenderer.DrawText(e.Graphics,e.Header?.Text,recordsList.Font,e.Bounds,DesktopTheme.Muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter);};recordsList.DrawItem+=(_,e)=>e.DrawDefault=true;recordsList.DrawSubItem+=(_,e)=>e.DrawDefault=true;
        log.BorderStyle=BorderStyle.None;host.Controls.Add(log);host.Controls.Add(recordsList);log.Visible=false;recordsList.BringToFront();
        var tabs=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false};var history=new QuietButton{Text="会话记录",Navigation=true,Active=true,Width=110};var running=new QuietButton{Text="运行日志",Navigation=true,Width=110};
        history.Click+=(_,_)=>{recordsList.Visible=true;log.Visible=false;history.Active=true;running.Active=false;tabs.Invalidate(true);};running.Click+=(_,_)=>{recordsList.Visible=false;log.Visible=true;history.Active=false;running.Active=true;tabs.Invalidate(true);};tabs.Controls.Add(history);tabs.Controls.Add(running);page.Controls.Add(tabs,0,3);page.Controls.Add(host,0,4);RefreshRecords();return page;
    }
    Control MessagesView(){
        var page=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=4,Margin=Padding.Empty};page.RowStyles.Add(new(SizeType.Absolute,52));page.RowStyles.Add(new(SizeType.Absolute,50));page.RowStyles.Add(new(SizeType.Absolute,40));page.RowStyles.Add(new(SizeType.Percent,100));
        page.Controls.Add(Copy("消息",21),0,0);var buttons=new FlowLayoutPanel{Dock=DockStyle.Fill};
        buttons.Controls.Add(ActionButton("刷新公告",async()=>{await RefreshNotices(false);RenderMessages(true);},width:130));page.Controls.Add(buttons,0,1);page.Controls.Add(inboxStatus,0,2);
        var split=new SplitContainer{Dock=DockStyle.Fill,Orientation=Orientation.Horizontal};split.SizeChanged+=(_,_)=>{if(split.Height>300)split.SplitterDistance=split.Height*2/5;};split.Panel1.Controls.Add(inboxList);split.Panel2.Controls.Add(inboxBody);page.Controls.Add(split,0,3);
        inboxList.SelectedIndexChanged+=(_,_)=>{
            int i=inboxList.SelectedIndex;var items=inboxNotices?noticeItems:messageItems;if(i<0||i>=items.Count)return;
            var item=items[i];inboxBody.Text=(item["title"]?.ToString()??"")+Environment.NewLine+Environment.NewLine+(item["body"]?.ToString()??"");
        };
        return page;
    }
    void RenderMessages(bool notices){
        inboxNotices=notices;inboxList.Items.Clear();inboxBody.Clear();
        foreach(var item in notices?noticeItems:messageItems)inboxList.Items.Add((!notices&&item["readAt"]==null?"● ":"")+(item["title"]?.ToString()??""));
        if(notices)inboxStatus.Text=$"公告与版本记录 {noticeItems.Count} 条";
    }
    async Task RefreshNotices(bool popup){
        JsonObject result;
        try{result=await worker.Account.Get("/v1/desktop/notices",CancellationToken.None);}
        catch(ApiFailure e) when(e.Status==404){var common=await worker.Account.Get("/v1/notices",CancellationToken.None);result=new JsonObject{["items"]=new JsonArray(common["items"]!.AsArray().Where(n=>n?["kind"]?.ToString()=="announcement").Select(n=>n!.DeepClone()).ToArray())};}
        noticeItems.Clear();foreach(var item in result["items"]!.AsArray().Take(100))noticeItems.Add(item!.DeepClone().AsObject());
        string cache=Path.Combine(rootData,"notice-cache.json");File.WriteAllText(cache,result.ToJsonString());
        if(inboxNotices)RenderMessages(true);
        if(popup)await ShowUnseenAnnouncements();
    }
    const string QuietListeningPreference="quietProcessListening";
    const string ListeningPlaybackPreference="listeningPlaybackFallback";
    const string ListeningExtendedWaitPreference="listeningExtendedWait";
    SwitchControl? listeningPlaybackSwitch;
    void ModelControls(FlowLayoutPanel page){
        page.Controls.Add(Copy("离线模型管理",13,bold:true));
        var quiet=new SwitchControl{Checked=preferences.Flag(QuietListeningPreference),AccessibleName="静默听力"};
        quiet.CheckedChanged+=(_,_)=>preferences.Set(QuietListeningPreference,JsonValue.Create(quiet.Checked));
        page.Controls.Add(PreferenceGroup(Preference("静默听力","快速匹配失败时才听音频。请保持系统静音、微信保留音量。无法静默或答案不确定时，继续免播放核对。",quiet,88)));
        var playback=new SwitchControl{Checked=preferences.Flag(ListeningPlaybackPreference),AccessibleName="播放录音备用"};
        listeningPlaybackSwitch=playback;
        playback.CheckedChanged+=(_,_)=>preferences.Set(ListeningPlaybackPreference,JsonValue.Create(playback.Checked));
        page.Controls.Add(PreferenceGroup(Preference("播放录音备用","默认关闭。开启后，仅在免播放未匹配时使用听力模型。",playback,70)));
        var extendedWait=new SwitchControl{Checked=preferences.Flag(ListeningExtendedWaitPreference),AccessibleName="延长免播放等待"};
        extendedWait.CheckedChanged+=(_,_)=>preferences.Set(ListeningExtendedWaitPreference,JsonValue.Create(extendedWait.Checked));
        page.Controls.Add(PreferenceGroup(Preference("延长免播放等待","默认最多核对 8 秒。开启后，题目数据延迟时允许等待至 70 秒。",extendedWait,70)));
        page.Controls.Add(Copy("首次使用请下载语言模型。静默听力和播放录音备用需要听力模型。",9,Muted));page.Controls.Add(modelsList);page.Controls.Add(modelsStatus);
        page.Controls.Add(Copy("模型保存在软件目录的 models 文件夹中。",9,Muted));
        var tools=new FlowLayoutPanel{Width=730,Height=140,WrapContents=true};
        tools.Controls.Add(PlainButton("打开模型文件夹",()=>{Directory.CreateDirectory(catalog.Folder);OpenLink(catalog.Folder);},140));
        tools.Controls.Add(PlainButton("刷新模型",RefreshModels,100));tools.Controls.Add(ActionButton("导入模型",ImportModel,width:110));tools.Controls.Add(ActionButton("使用所选模型",SelectModel,width:130));tools.Controls.Add(PlainButton("删除所选模型",DeleteModel,130));
        tools.Controls.Add(ActionButton("下载语言模型",()=>DownloadModel(ModelDownload.Language()),width:130));tools.Controls.Add(ActionButton("语言模型备用站",()=>DownloadModel(ModelDownload.Language(true)),width:140));tools.Controls.Add(ActionButton("下载听力模型",()=>DownloadModel(ModelDownload.Speech),width:130));tools.Controls.Add(PlainButton("取消模型下载",()=>modelDownload?.Cancel(),130));
        foreach(Control button in tools.Controls)button.Margin=new Padding(button.Margin.Left,button.Margin.Top,button.Margin.Right,14);
        page.Controls.Add(tools);RefreshModels();
    }
    async Task DownloadModel(ModelDownloadSpec spec){
        
        if(modelDownload!=null){Say("已有模型正在下载，请等待或取消后重试");return;}
        modelDownload=new CancellationTokenSource();var cancellation=modelDownload.Token;
        var progress=new Progress<string>(message=>{if(!IsDisposed)modelsStatus.Text=message;});
        try{
            await WaitModelWarm();
            modelsStatus.Text="正在连接模型下载服务…";
            string downloaded=await ModelDownload.Fetch(spec,spec.Kind=="language"?catalog.Folder:catalog.DownloadFolder,progress,cancellation);
            cancellation.ThrowIfCancellationRequested();
            string selected=spec.Kind=="language"?downloaded:await catalog.Import(downloaded,progress,cancellation);
            cancellation.ThrowIfCancellationRequested();
            if(spec.Kind=="language"){localModel.Dispose();preferences.Set("languageModel",JsonValue.Create(selected));}
            else{worker.Dispose();preferences.Set("speechModel",JsonValue.Create(selected));worker.SpeechModelPath=selected;}
            RefreshModels();modelsStatus.Text=spec.Kind=="language"?"语言模型已下载、校验并选用":"听力模型已下载并校验；播放录音备用开关不变";Say(modelsStatus.Text);
        }catch(OperationCanceledException){modelsStatus.Text="模型下载已取消，可重新下载";}
        catch(Exception error){modelsStatus.Text="模型下载失败："+Friendly(error);Say(modelsStatus.Text);}
        finally{modelDownload.Dispose();modelDownload=null;}
    }
    void RefreshModels(){
        modelsList.Items.Clear();foreach(var item in catalog.Choices())modelsList.Items.Add(item);
        string downloaded=preferences.Text("languageModel");if(File.Exists(downloaded)&&!catalog.Choices().Any(item=>item.Path==downloaded))modelsList.Items.Add(new ModelChoice(downloaded,"language",false));
        modelsStatus.Text="语言模型："+Path.GetFileName(preferences.Text("languageModel","qwen2.5-3b-instruct-q4_k_m.gguf"))+"；听力模型："+Path.GetFileName(preferences.Text("speechModel","vosk-model-small-en-us-0.15"));
    }
    async Task WaitModelWarm(){if(warming!=null&&!warming.IsCompleted){Say("等待当前模型预热结束后处理模型文件…");await warming;}}
    async Task ImportModel(){
        await WaitModelWarm();using var dialog=new OpenFileDialog{Filter="模型文件|*.gguf;*.zip",Title="导入语言 GGUF 或听力 Vosk ZIP"};if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        var progress=new Progress<string>(message=>modelsStatus.Text=message);string imported=await catalog.Import(dialog.FileName,progress,Token);RefreshModels();modelsStatus.Text="导入完成："+Path.GetFileName(imported);Say("模型已导入，可选中后点击使用");
    }
    async Task SelectModel(){
        if(modelsList.SelectedItem is not ModelChoice item)throw new Exception("请先选择模型");await WaitModelWarm();Token.ThrowIfCancellationRequested();
        if(item.Kind=="language"){localModel.Dispose();preferences.Set("languageModel",JsonValue.Create(item.Path));await StartModel();}
        else{worker.Dispose();preferences.Set("speechModel",JsonValue.Create(item.Path));worker.SpeechModelPath=item.Path;Say("听力模型已切换；播放录音备用开关不变");}
        RefreshModels();
    }
    async void DeleteModel(){
        try{
        if(modelDownload!=null){Say("请先等待模型下载完成");return;}if(busy){Say("请先暂停并等待当前操作结束");return;}if(modelsList.SelectedItem is not ModelChoice item){Say("请先选择模型");return;}
        if(warming is {IsCompleted:false}){Say("模型正在预热，请稍候再删除");return;}
        if(!await ConfirmInline("删除模型","删除模型 "+Path.GetFileName(item.Path)+"？之后需要重新导入或下载才能使用。"))return;
        try{localModel.Dispose();worker.Dispose();catalog.Delete(item);if(preferences.Text(item.Kind=="language"?"languageModel":"speechModel")==item.Path)preferences.Set(item.Kind=="language"?"languageModel":"speechModel",null);worker.SpeechModelPath=preferences.Text("speechModel");RefreshModels();Say("所选模型已删除");}catch(Exception e){Say(Friendly(e));}
            }catch(Exception error){Say(Friendly(error));}
    }
    void UpdateControls(FlowLayoutPanel page){
        page.Controls.Add(SectionLabel("外观"));
        string mode=preferences.Text("theme","system");string ModeName()=>mode=="light"?"浅色":mode=="dark"?"深色":"跟随系统";
        var theme=new QuietButton{Text=ModeName()+"  ⌄",Width=150,Height=36,AccessibleName="选择主题"};themeChoiceButton=theme;
        theme.Click+=(_,_)=>{var menu=MenuFor(theme);foreach(var (key,label) in new[]{("system","跟随系统"),("light","浅色"),("dark","深色")}){var item=new ToolStripMenuItem(label){Checked=key==preferences.Text("theme","system")};item.Click+=(_,_)=>{SelectTheme(key);};menu.Items.Add(item);}menu.Show(theme,new Point(0,theme.Height));};
        var floating=new SwitchControl{Checked=preferences.Flag("floatingControls"),AccessibleName="显示快捷控制条"};floating.CheckedChanged+=(_,_)=>{preferences.Set("floatingControls",JsonValue.Create(floating.Checked));if(floating.Checked)ShowMiniBar();else floatingBar?.Hide();};
        page.Controls.Add(PreferenceGroup(Preference("主题","",theme,64),Preference("快捷控制条","",floating,64)));
        page.Controls.Add(SectionLabel("应用更新"));updateStatus.Text="当前版本 "+Application.ProductVersion;updateStatus.Margin=new(0,0,0,12);page.Controls.Add(updateStatus);
        var automatic=new SwitchControl{Checked=preferences.Text("checkUpdates","true")=="true",AccessibleName="启动时检查更新"};automatic.CheckedChanged+=(_,_)=>preferences.Set("checkUpdates",JsonValue.Create(automatic.Checked));
        var check=ActionButton("检查更新",()=>CheckUpdates(false),width:110);check.Height=36;
        page.Controls.Add(PreferenceGroup(Preference("启动时检查更新","",automatic,64),Preference("手动检查","",check,64)));
        var actions=new FlowLayoutPanel{Width=730,Height=48};actions.Controls.Add(ActionButton("更新软件",PrepareUpdate,width:110));page.Controls.Add(actions);

    }
    async Task CheckUpdates(bool automatic){
        var result=await worker.Account.Get("/v1/desktop/releases/latest",automatic?CancellationToken.None:Token);var release=DesktopRelease.Parse(result);
        var current=System.Reflection.Assembly.GetExecutingAssembly().GetName().Version!;
        if(release.Version<=new Version(current.Major,current.Minor,current.Build)){updateStatus.Text="当前已经是最新电脑版";return;}
        updater.Available=release;updateStatus.Text=$"发现电脑版 {release.Version.ToString(3)}"+(release.Mandatory?"（需要更新）":"")+"\n"+release.Notes;
        if(automatic&&!busy)ShowText("发现电脑版新版本",updateStatus.Text+"\n可在设置中点击「更新软件」。");
    }
    async Task PrepareUpdate(){
        if(preparedUpdate.Length==0||!File.Exists(preparedUpdate))await PrepareUpdateCore(false);
        if(preparedUpdate.Length>0&&File.Exists(preparedUpdate)&&await ConfirmInline("更新已就绪","新版已下载并校验。是否现在切换？当前程序会关闭，个人数据保留。"))BeginInvoke(new Action(LaunchUpdate));
    }
    async Task PrepareUpdateCore(bool forceFull){
        if(updater.Available==null)await CheckUpdates(false);if(updater.Available==null)return;
        var release=updater.Available;bool full=forceFull||!updater.CanUsePatch(release);
        if(!await ConfirmInline("准备电脑版更新",(full?"当前运行库不匹配，将下载软件安装包。已下载的模型保留。":"将下载小体积更新包，复用已有模型与运行库。")+"\n新版会准备在相邻目录，当前版本及个人数据保留。是否继续？"))return;
        updateDownload?.Dispose();updateDownload=CancellationTokenSource.CreateLinkedTokenSource(Token);var progress=new Progress<string>(text=>updateStatus.Text=text);
        string archive=await updater.Download(release,full,progress,updateDownload.Token);preparedUpdate=await updater.Prepare(archive,release,full,progress,updateDownload.Token);updateStatus.Text="新版已下载并校验。可点击「更新软件」继续切换，当前版可作回退。";
    }
    void LaunchUpdate(){
        if(busy){Say("请先暂停并等待当前操作结束");return;}if(preparedUpdate.Length==0||!File.Exists(preparedUpdate)){Say("请先下载并准备新版");return;}
        Stop();worker.Dispose();localModel.Dispose();Process.Start(new ProcessStartInfo(preparedUpdate){UseShellExecute=true});Close();
    }
    async Task Diagnostics(){
        string audio;
        try{var result=await worker.Call(new{op="device_status"},Token);audio=result["audio"]?.ToString()??"待检查";}catch(Exception e){audio=Friendly(e);}
        var drive=new DriveInfo(Path.GetPathRoot(rootData)!);
        ShowText("设备兼容性与准备检查",$"电脑版 {Application.ProductVersion}\n系统 {Environment.OSVersion.VersionString}\n架构 {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}\n可用 GC 内存上限 {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes/1048576} MB\n磁盘可用 {drive.AvailableFreeSpace/1073741824.0:F1} GB\n语言模型：{Path.GetFileName(preferences.Text("languageModel","qwen2.5-3b-instruct-q4_k_m.gguf"))}\n听力模型：{Path.GetFileName(preferences.Text("speechModel","vosk-model-small-en-us-0.15"))}\n默认内部音频：{audio}\n\nWindows 版选择目标练习窗口即可，不需要安卓无障碍或输入法授权。听力请使用可正常播放的默认扬声器/耳机，不要将微信静音。");
    }
    Control HelpView(){
        var page=Stack();page.Controls.Add(Copy("帮助",21));page.Controls.Add(Copy("先打开微信中的词达人练习页，选择窗口；点击开始答题，Esc 暂停。",10,Muted));
        var legal=new FlowLayoutPanel{Width=730,Height=48};legal.Controls.Add(PlainButton("导出应用诊断",ExportDiagnostics,145));page.Controls.Add(legal);
        page.Controls.Add(Copy("识别、内部录音和语言推理在本机运行。练习记录和诊断可导出为文件。",10,Muted));
        page.Controls.Add(Copy("历史记录保存在本机数据目录中。",10,Muted));page.Controls.Add(PlainButton("打开本机数据目录",()=>OpenLink(rootData),170));return page;
    }
}
