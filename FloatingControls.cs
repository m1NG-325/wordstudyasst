namespace WordStudyDesktop;

sealed class FloatingControls : Panel
{
    internal readonly Label Message=new(){AutoEllipsis=true,Dock=DockStyle.Top,Height=30,Text="词学助手 · Esc 暂停"};
    readonly Button start=new QuietButton{Text="继续",Width=66,Height=34},pause=new QuietButton{Text="暂停",Width=66,Height=34};
    internal FloatingControls(Action resume,Action stop,Action open,Action hide){
        Size=new(350,88);Padding=new(10,6,10,6);Font=new Font("Microsoft YaHei UI",9);Tag="page";
        var row=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=38,WrapContents=false};start.Click+=(_,_)=>resume();pause.Click+=(_,_)=>stop();row.Controls.Add(start);row.Controls.Add(pause);
        var back=new QuietButton{Text="返回首页",Width=84,Height=34};back.Click+=(_,_)=>open();row.Controls.Add(back);var close=new QuietButton{Text="隐藏",Width=58,Height=34};close.Click+=(_,_)=>hide();row.Controls.Add(close);Controls.Add(row);Controls.Add(Message);
    }
    internal void Working(bool working){start.Enabled=!working;pause.Enabled=working;}
}

sealed partial class MainForm
{
    FloatingControls? floatingBar;
    void ShowMiniBar(bool hiddenCheck=false){
        if(floatingBar is null||floatingBar.IsDisposed){
            floatingBar=new(()=>_=Guard(StartLoop),()=>{Stop();Say("已从快捷条暂停");},()=>{Stop();navigation[0].Button.PerformClick();},()=>{floatingBar?.Hide();preferences.Set("floatingControls",System.Text.Json.Nodes.JsonValue.Create(false));});
            Controls.Add(floatingBar);
            void Position()=>floatingBar.Location=new(Math.Max(0,ClientSize.Width-floatingBar.Width-18),Math.Max(0,ClientSize.Height-floatingBar.Height-18));
            SizeChanged+=(_,_)=>Position();Position();
        }
        DesktopTheme.Apply(floatingBar);floatingBar.Working(busy);if(inlinePages.Count==0){floatingBar.Show();floatingBar.BringToFront();}
    }
    Bitmap CaptureTarget(Rectangle crop){
        bool show=floatingBar is {Visible:true};if(show)floatingBar!.Hide();
        try{return Native.Capture(target!.Handle,crop);}finally{if(show&&floatingBar is {IsDisposed:false}&&!IsDisposed)floatingBar.Show();}
    }
    void ClickTarget(Rectangle crop,int x,int y){
        bool show=floatingBar is {Visible:true};if(show)floatingBar!.Hide();
        try{Native.Click(target!.Handle,crop,x,y);}finally{if(show&&floatingBar is {IsDisposed:false}&&!IsDisposed)floatingBar.Show();}
    }
    void ApplyAppearance(){DesktopTheme.Apply(this);if(floatingBar is {IsDisposed:false})DesktopTheme.Apply(floatingBar);}
    void SystemThemeChanged(object? sender,Microsoft.Win32.UserPreferenceChangedEventArgs e){
        if(IsDisposed||preferences.Text("theme","system")!="system"||!IsHandleCreated)return;
        try{BeginInvoke(()=>{if(IsDisposed||preferences.Text("theme","system")!="system")return;DesktopTheme.Select("system");ApplyAppearance();});}catch(InvalidOperationException){}
    }
}
