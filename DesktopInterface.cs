using System.Drawing.Drawing2D;
using System.Diagnostics;

namespace WordStudyDesktop;

// Native controls keep the app offline and self-contained, with no web runtime.
sealed class SoftPanel : Panel
{
    internal int Radius=18;
    internal Color Line=Color.FromArgb(230,230,230);
    internal SoftPanel(){DoubleBuffered=true;BackColor=DesktopTheme.Card;Padding=new(18);}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        e.Graphics.Clear(Parent?.BackColor??DesktopTheme.Page);
        using var path=Shape(new RectangleF(.5f,.5f,Width-1,Height-1),Radius);
        using var fill=new SolidBrush(DesktopTheme.Card);e.Graphics.FillPath(fill,path);
        using var pen=new Pen(Line);e.Graphics.DrawPath(pen,path);
    }
    internal static GraphicsPath Shape(RectangleF r,float radius){
        var p=new GraphicsPath();float d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
        p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);
        p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;
    }
}

sealed class QuietButton : Button
{
    internal bool Primary,Navigation,Active,IconOnly;
    internal string IconKey="";
    bool hover;
    internal QuietButton(){
        FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;
        Height=42;Width=110;Font=new Font("Microsoft YaHei UI",9.5f);
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
    }
    protected override void OnMouseEnter(EventArgs e){hover=true;Invalidate();base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e){hover=false;Invalidate();base.OnMouseLeave(e);}
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.Clear(Parent?.BackColor??DesktopTheme.Page);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        var background=Primary?(Enabled?(hover?DesktopTheme.Muted:DesktopTheme.Ink):DesktopTheme.Muted):
            Active?DesktopTheme.Selected:hover?DesktopTheme.Hover:Navigation?(Parent?.BackColor??DesktopTheme.Side):DesktopTheme.Card;
        using var path=SoftPanel.Shape(new RectangleF(1,1,Width-2,Height-2),Primary?20:Navigation?10:8);
        using var brush=new SolidBrush(background);e.Graphics.FillPath(brush,path);
        if(!Navigation&&!Primary){using var pen=new Pen(DesktopTheme.Line);e.Graphics.DrawPath(pen,path);}
        int inset=IconKey.Length>0?44:Navigation?14:8;
        if(IconKey.Length>0)DrawIcon(e.Graphics,IconKey,new Rectangle(IconOnly?(Width-18)/2:14,(Height-18)/2,18,18),Enabled?DesktopTheme.Ink:DesktopTheme.Muted);
        var bounds=new Rectangle(inset,0,Width-inset-8,Height);
        if(!IconOnly)TextRenderer.DrawText(e.Graphics,Text,Font,bounds,Primary?DesktopTheme.Page:Enabled?DesktopTheme.Ink:DesktopTheme.Muted,
            TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|(Navigation?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter));
        if(Focused&&ShowFocusCues){using var pen=new Pen(Color.FromArgb(140,140,140)){DashStyle=DashStyle.Dot};e.Graphics.DrawRectangle(pen,5,5,Width-11,Height-11);}
    }
    static void DrawIcon(Graphics graphics,string key,Rectangle box,Color color){
        using var pen=new Pen(color,1.5f){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round};
        float x=box.X,y=box.Y;
        if(key=="sidebar"){graphics.DrawRectangle(pen,x+1,y+2,16,14);graphics.DrawLine(pen,x+6,y+2,x+6,y+16);return;}
        if(key=="close"){graphics.DrawLine(pen,x+3,y+3,x+15,y+15);graphics.DrawLine(pen,x+15,y+3,x+3,y+15);return;}
        if(key=="practice"){graphics.DrawRectangle(pen,x+2,y+3,13,13);graphics.DrawLine(pen,x+6,y+11,x+15,y+2);return;}
        if(key=="records"){graphics.DrawEllipse(pen,x+1,y+1,16,16);graphics.DrawLine(pen,x+9,y+4,x+9,y+9);graphics.DrawLine(pen,x+9,y+9,x+13,y+11);return;}
        if(key=="messages"){graphics.DrawRectangle(pen,x+1,y+2,16,12);graphics.DrawLine(pen,x+4,y+14,x+4,y+17);graphics.DrawLine(pen,x+4,y+17,x+8,y+14);return;}
        if(key=="account"){graphics.DrawEllipse(pen,x+6,y+1,6,6);graphics.DrawArc(pen,x+2,y+9,14,12,180,180);return;}
        if(key=="settings"){graphics.DrawEllipse(pen,x+5,y+5,8,8);for(int i=0;i<8;i++){double a=i*Math.PI/4;graphics.DrawLine(pen,x+9+(float)Math.Cos(a)*7,y+9+(float)Math.Sin(a)*7,x+9+(float)Math.Cos(a)*9,y+9+(float)Math.Sin(a)*9);}return;}
        graphics.DrawEllipse(pen,x+1,y+1,16,16);TextRenderer.DrawText(graphics,"?",SystemFonts.MessageBoxFont,box,color,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
    }
}

sealed partial class MainForm
{
    static Color Ink=>DesktopTheme.Ink;
    static Color Muted=>DesktopTheme.Muted;
    static Color Side=>DesktopTheme.Side;
    QuietButton startButton=null!,pauseButton=null!;
    readonly List<(QuietButton Button,Control Page)> navigation=new();

    static Label Copy(string text,float size=10,Color? color=null,bool bold=false)=>new(){
        Text=text,AutoSize=true,ForeColor=color??Ink,Tag=color==Muted?"muted":"ink",Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular),Margin=new(0,0,0,10)};
    QuietButton ActionButton(string text,Func<Task> action,bool primary=false,int width=116){
        var b=new QuietButton{Text=text,Primary=primary,Width=width,Margin=new(0,0,10,0)};
        b.Click+=(_,_)=>_=Guard(action);return b;
    }
    QuietButton PlainButton(string text,Action action,int width=104){
        var b=new QuietButton{Text=text,Width=width,Margin=new(0,0,10,0)};b.Click+=(_,_)=>{try{action();}catch(Exception e){Say(Friendly(e));}};return b;
    }
    static FlowLayoutPanel Row()=>new(){Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty,Padding=Padding.Empty};
    static FlowLayoutPanel Stack()=>new(){Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true,Margin=Padding.Empty};
    void SetWorking(bool working){startButton.Enabled=!working;startButton.Text=working?"正在处理…":"开始答题  ↑";pauseButton.Enabled=working;pauseButton.Visible=working;if(listeningPlaybackSwitch!=null)listeningPlaybackSwitch.Enabled=!working;floatingBar?.Working(working);}

    Control Centered(Control content,int maximum=780){
        var host=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty,Tag="page"};content.Dock=DockStyle.None;host.Controls.Add(content);
        void LayoutContent(){int width=Math.Min(maximum,Math.Max(0,host.ClientSize.Width-48));content.Bounds=new((host.ClientSize.Width-width)/2,0,width,host.ClientSize.Height);}
        host.SizeChanged+=(_,_)=>LayoutContent();LayoutContent();
        if(content is FlowLayoutPanel scroll){var bar=new ModernScrollBar(scroll);host.Controls.Add(bar);bar.RefreshBar();}
        return host;
    }
    void InitializeInterface(){
        Text="词学助手";ClientSize=new(1240,850);MinimumSize=new(1120,740);StartPosition=FormStartPosition.CenterScreen;
        Font=new Font("Microsoft YaHei UI",10);BackColor=DesktopTheme.Page;ForeColor=Ink;
        var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};shellLayout=shell;
        shell.ColumnStyles.Add(new(SizeType.Absolute,232));shell.ColumnStyles.Add(new(SizeType.Percent,100));Controls.Add(shell);
        var sidebar=new TableLayoutPanel{Dock=DockStyle.Fill,Tag="sidebar",Padding=new(12,14,12,14),RowCount=4,ColumnCount=1,Margin=Padding.Empty};sidebarLayout=sidebar;
        sidebar.RowStyles.Add(new(SizeType.Absolute,70));sidebar.RowStyles.Add(new(SizeType.Absolute,180));sidebar.RowStyles.Add(new(SizeType.Percent,100));sidebar.RowStyles.Add(new(SizeType.Absolute,148));shell.Controls.Add(sidebar,0,0);
        sidebarHeading=new Panel{Dock=DockStyle.Fill,Tag="sidebar",Margin=Padding.Empty};sidebarBrand=Copy("词学助手",15);sidebarBrand.Location=new(12,10);sidebarHeading.Controls.Add(sidebarBrand);
        sidebarToggle=new QuietButton{IconKey="sidebar",IconOnly=true,Navigation=true,Width=40,Height=40,AccessibleName="收起侧栏"};sidebarToggle.Click+=(_,_)=>SetSidebarCollapsed(!sidebarCollapsed);sidebarHeading.Controls.Add(sidebarToggle);sidebar.Controls.Add(sidebarHeading,0,0);
        var nav=Stack();nav.Tag="sidebar";sidebar.Controls.Add(nav,0,1);
        var footer=Stack();footer.Tag="sidebar";sidebar.Controls.Add(footer,0,3);
        var main=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new(0,14,0,20),RowCount=2,ColumnCount=1,Margin=Padding.Empty,Tag="page"};
        main.RowStyles.Add(new(SizeType.Absolute,55));main.RowStyles.Add(new(SizeType.Percent,100));shell.Controls.Add(main,1,0);
        var header=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Padding=new(24,3,24,0),Margin=Padding.Empty};header.ColumnStyles.Add(new(SizeType.Percent,100));header.ColumnStyles.Add(new(SizeType.Absolute,95));
        var brand=new FlowLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,WrapContents=false,Margin=Padding.Empty,Anchor=AnchorStyles.Top|AnchorStyles.Left};
        var title=Copy("词学助手",13);title.Margin=Padding.Empty;brand.Controls.Add(title);
        var version=Copy(typeof(MainForm).Assembly.GetName().Version!.ToString(3),9,Muted);version.AccessibleName="应用版本";version.Margin=new(8,4,0,0);brand.Controls.Add(version);
        header.Controls.Add(brand,0,0);var desktop=Copy("电脑版",9,Muted);desktop.Anchor=AnchorStyles.Top|AnchorStyles.Right;header.Controls.Add(desktop,1,0);main.Controls.Add(header,0,0);
        var pages=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty,Tag="page"};main.Controls.Add(pages,0,1);
        void Page(string name,string icon,Control view,bool bottom=false){
            var wrapped=Centered(view);pages.Controls.Add(wrapped);
            var button=new QuietButton{Text=name,IconKey=icon,Navigation=true,Width=208,Height=43,Margin=new(0,0,0,3)};
            (bottom?footer:nav).Controls.Add(button);navigation.Add((button,wrapped));
            button.Click+=(_,_)=>{foreach(var item in navigation){item.Page.Visible=item.Button==button;item.Button.Active=item.Button==button;item.Button.Invalidate();}wrapped.BringToFront();if(icon=="records")RefreshRecords();};
        }
        Page("开始答题","practice",PracticeView());Page("练习记录","records",RecordsView());Page("消息","messages",MessagesView());Page("设置","settings",SettingsView(),true);Page("帮助","help",HelpView(),true);
        foreach(var item in navigation){item.Page.Visible=item==navigation[0];item.Button.Active=item==navigation[0];}
        navigation[0].Page.BringToFront();SetSidebarCollapsed(preferences.Flag("sidebarCollapsed"),false);SetWorking(false);DesktopTheme.Apply(this);
    }
    Control PracticeView(){
        var page=new TableLayoutPanel{ColumnCount=1,RowCount=6,Margin=Padding.Empty,Tag="page"};
        page.RowStyles.Add(new(SizeType.Percent,42));page.RowStyles.Add(new(SizeType.Absolute,96));page.RowStyles.Add(new(SizeType.Absolute,156));page.RowStyles.Add(new(SizeType.Absolute,48));page.RowStyles.Add(new(SizeType.Absolute,38));page.RowStyles.Add(new(SizeType.Percent,58));
        var title=Copy("今天，从哪一题开始？",25);title.AutoSize=false;title.Dock=DockStyle.Fill;title.TextAlign=ContentAlignment.MiddleCenter;title.Margin=new(0,0,0,18);page.Controls.Add(title,0,1);
        var composer=new SoftPanel{Dock=DockStyle.Fill,Padding=new(20,17,20,16),Radius=25,Margin=Padding.Empty};
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty};body.RowStyles.Add(new(SizeType.Absolute,38));body.RowStyles.Add(new(SizeType.Percent,100));body.RowStyles.Add(new(SizeType.Absolute,42));
        var targetRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};targetRow.ColumnStyles.Add(new(SizeType.Percent,100));targetRow.ColumnStyles.Add(new(SizeType.Absolute,76));var windowPicker=new QuietButton{Text="选择微信练习窗口  ⌄",Navigation=true,Dock=DockStyle.Fill,Margin=new(0,0,8,0),AccessibleName="选择微信练习窗口"};
        windows.SelectedIndexChanged+=(_,_)=>windowPicker.Text=(windows.SelectedItem?.ToString()??"选择微信练习窗口")+"  ⌄";
        windowPicker.Click+=(_,_)=>{var menu=MenuFor(windowPicker);foreach(WindowItem candidate in windows.Items){var item=new ToolStripMenuItem(candidate.Title){Checked=Equals(windows.SelectedItem,candidate)};item.Click+=(_,_)=>windows.SelectedItem=candidate;menu.Items.Add(item);}if(menu.Items.Count==0)menu.Items.Add(new ToolStripMenuItem("未找到窗口，请先打开微信"){Enabled=false});menu.Show(windowPicker,new Point(0,windowPicker.Height));};targetRow.Controls.Add(windowPicker,0,0);var refresh=PlainButton("刷新",RefreshWindows,70);refresh.Height=32;refresh.Navigation=true;targetRow.Controls.Add(refresh,1,0);body.Controls.Add(targetRow,0,0);
        status.AutoSize=false;status.AutoEllipsis=true;status.Dock=DockStyle.Fill;status.Tag="muted";status.Font=new Font(Font.FontFamily,9);status.Text="选择微信中的词达人窗口，准备好后开始。";status.Margin=new(0,4,0,0);body.Controls.Add(status,0,1);
        var toolbar=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};toolbar.ColumnStyles.Add(new(SizeType.Percent,100));toolbar.ColumnStyles.Add(new(SizeType.Absolute,254));
        var runButtons=Row();runButtons.FlowDirection=FlowDirection.RightToLeft;pauseButton=PlainButton("暂停  Esc",Stop,100);startButton=ActionButton("开始答题  ↑",StartLoop,true,144);startButton.Margin=Padding.Empty;runButtons.Controls.Add(startButton);runButtons.Controls.Add(pauseButton);toolbar.Controls.Add(runButtons,1,0);body.Controls.Add(toolbar,0,2);composer.Controls.Add(body);page.Controls.Add(composer,0,2);
        var shortcuts=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.LeftToRight,WrapContents=false,Padding=new(0,9,0,0),Margin=Padding.Empty};
        foreach(var button in new[]{PlainButton("查看当前题目",ShowQuestionDetails,135),PlainButton("模型设置",OpenModelSettings,110)}){button.Height=32;shortcuts.Controls.Add(button);}page.Controls.Add(shortcuts,0,3);
        var hint=Copy("识别不确定时会暂停，你可以随时按 Esc 停止。",8.5f,Muted);hint.AutoSize=false;hint.Dock=DockStyle.Fill;hint.TextAlign=ContentAlignment.MiddleCenter;page.Controls.Add(hint,0,4);
        texts.BorderStyle=BorderStyle.None;texts.Font=new Font(Font.FontFamily,11);texts.IntegralHeight=false;texts.ItemHeight=34;
        return page;
    }
    void OpenModelSettings(){
        var settings=navigation.Single(item=>item.Button.Text=="设置");settings.Button.PerformClick();
        var scroll=Descendants(settings.Page).OfType<FlowLayoutPanel>().First(view=>view.Tag?.ToString()=="page-scroll");
        scroll.AutoScrollPosition=Point.Empty;
    }
    async void ShowQuestionDetails(){
        if(rows==null){Say("尚未读取题目，开始答题后可在这里查看。");return;}
        using var form=Dialog("当前题目",860,640);var split=new SplitContainer{Dock=DockStyle.Fill,SplitterDistance=300,Size=new(860,640)};var preview=new Panel{Dock=DockStyle.Fill,Padding=new(12)};var question=new Panel{Dock=DockStyle.Fill,Padding=new(18)};
        split.Panel1.Controls.Add(preview);split.Panel2.Controls.Add(question);preview.Controls.Add(picture);question.Controls.Add(texts);form.Content.Controls.Add(split);DesktopTheme.Apply(form);
        form.FormClosing+=(_,_)=>{preview.Controls.Remove(picture);question.Controls.Remove(texts);};await ShowInline(form);
    }

    Control LogView(){
        var page=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=3,ColumnCount=1,Margin=Padding.Empty};page.RowStyles.Add(new(SizeType.Absolute,58));page.RowStyles.Add(new(SizeType.Absolute,46));page.RowStyles.Add(new(SizeType.Percent,100));page.Controls.Add(Copy("运行记录",27,bold:true),0,0);page.Controls.Add(Copy("查看识别、题库匹配和实际作答反馈。",10,Muted),0,1);
        var card=new SoftPanel{Dock=DockStyle.Fill,Margin=Padding.Empty};log.BorderStyle=BorderStyle.None;log.BackColor=Color.White;log.ForeColor=Color.FromArgb(85,85,85);log.Font=new Font("Microsoft YaHei UI",9);card.Controls.Add(log);page.Controls.Add(card,0,2);return page;
    }
    void FoldSection(FlowLayoutPanel page,string title,Action<FlowLayoutPanel> populate){
        var section=new FlowLayoutPanel{Width=730,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=new(0,12,0,0)};
        var toggle=new QuietButton{Text="›   "+title,Navigation=true,Width=730,Height=46,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty,Tag="fold-toggle"};
        var body=new FlowLayoutPanel{Width=730,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,FlowDirection=FlowDirection.TopDown,WrapContents=false,Visible=false,Padding=new(0,10,0,12),Margin=Padding.Empty,Tag="fold-body"};
        populate(body);toggle.Click+=(_,_)=>{body.Visible=!body.Visible;toggle.Text=(body.Visible?"⌄   ":"›   ")+title;section.PerformLayout();page.PerformLayout();};section.Controls.Add(toggle);section.Controls.Add(body);page.Controls.Add(section);
    }
    Control SettingsView(){
        var page=Stack();page.Tag="page-scroll";page.Controls.Add(Copy("设置",21));
        ModelControls(page);UpdateControls(page);
        FoldSection(page,"高级设置",advanced=>{
            advanced.Controls.Add(Copy("本地模型连接",12));advanced.Controls.Add(Copy("默认配置可直接使用，模型会在启动时自动预热。",9,Muted));
            var config=new FlowLayoutPanel{Width=720,Height=54,WrapContents=false};config.Controls.Add(Input(endpoint,330,"本地模型地址"));config.Controls.Add(Input(model,140,"模型名称"));config.Controls.Add(ActionButton("预热模型",StartModel,width:110));advanced.Controls.Add(config);
            advanced.Controls.Add(Copy("窗口识别",12));var regions=new FlowLayoutPanel{Width=720,Height=50};regions.Controls.Add(PlainButton("选择识别区域",ChooseRegion,144));regions.Controls.Add(PlainButton("恢复全窗口",()=>{region=null;Say("已恢复全窗口识别");},144));advanced.Controls.Add(regions);
            advanced.Controls.Add(Copy("兼容性与反馈",12));var checks=new FlowLayoutPanel{Width=730,Height=50};checks.Controls.Add(PlainButton("导出应用诊断",ExportDiagnostics,140));advanced.Controls.Add(checks);
        });return page;
    }
}
