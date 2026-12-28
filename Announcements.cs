using System.Text.Json.Nodes;
namespace WordStudyDesktop;

sealed partial class MainForm
{
    Panel? announcementOverlay;
    QuietButton? announcementClose;
    Task ShowAnnouncement(IReadOnlyList<JsonObject> items){
        if(items.Count==0||announcementOverlay!=null||IsDisposed)return Task.CompletedTask;
        var finished=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var overlay=new Panel{Dock=DockStyle.Fill,Tag="page",AccessibleName="公告弹窗"};announcementOverlay=overlay;
        var card=new SoftPanel{Radius=20,Padding=new(24),AccessibleName="公告内容"};
        var content=new TableLayoutPanel{Dock=DockStyle.Fill,RowCount=2,ColumnCount=2,Margin=Padding.Empty};
        content.ColumnStyles.Add(new(SizeType.Percent,100));content.ColumnStyles.Add(new(SizeType.Absolute,38));content.RowStyles.Add(new(SizeType.Absolute,56));content.RowStyles.Add(new(SizeType.Percent,100));
        var title=Copy(items.Count==1?items[0]["title"]?.ToString()??"公告":"公告",18,bold:true);title.Dock=DockStyle.Fill;title.AutoSize=false;title.AutoEllipsis=true;content.Controls.Add(title,0,0);
        var close=new QuietButton{IconKey="close",IconOnly=true,Navigation=true,Size=new(36,36),AccessibleName="关闭公告",Margin=Padding.Empty};announcementClose=close;content.Controls.Add(close,1,0);
        var body=new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.Vertical,Font=new Font("Microsoft YaHei UI",11),Text=string.Join("\r\n\r\n",items.Select(item=>(items.Count>1?item["title"]+"\r\n\r\n":"")+item["body"]?.ToString()))};
        content.Controls.Add(body,0,1);content.SetColumnSpan(body,2);card.Controls.Add(content);overlay.Controls.Add(card);
        AcceptButton=null;
        shellLayout.Enabled=false;floatingBar?.Hide();Controls.Add(overlay);overlay.BringToFront();DesktopTheme.Apply(overlay);
        void Position(){
            int width=Math.Max(240,Math.Min(660,overlay.ClientSize.Width-64));
            int textHeight=TextRenderer.MeasureText(body.Text,body.Font,new Size(width-80,int.MaxValue),TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl).Height;
            int height=Math.Clamp(textHeight+150,220,Math.Max(220,Math.Min(560,overlay.ClientSize.Height-80)));
            card.Size=new(width,height);card.Location=new((overlay.ClientSize.Width-width)/2,(overlay.ClientSize.Height-height)/2);
            body.ScrollBars=textHeight>height-112?ScrollBars.Vertical:ScrollBars.None;
        }
        overlay.SizeChanged+=(_,_)=>Position();Position();
        overlay.BackColor=DesktopTheme.Dark?Color.FromArgb(15,15,15):Color.FromArgb(228,228,228);body.BackColor=DesktopTheme.Card;
        close.Click+=(_,_)=>{
            Controls.Remove(overlay);announcementOverlay=null;announcementClose=null;overlay.Dispose();
            if(!IsDisposed){shellLayout.Enabled=inlinePages.Count==0;AcceptButton=inlinePages.Count>0?inlinePages[^1].AcceptButton:null;}
            finished.TrySetResult();
        };
        overlay.Disposed+=(_,_)=>finished.TrySetResult();close.Focus();
        return finished.Task;
    }
    async Task ShowUnseenAnnouncements(){
        var unseen=AnnouncementState.Unseen(noticeItems,preferences.Text("seenNotices"));
        if(unseen.Count==0)return;
        var shown=ShowAnnouncement(unseen);
        if(announcementOverlay!=null)preferences.Set("seenNotices",JsonValue.Create(AnnouncementState.Remember(preferences.Text("seenNotices"),unseen)));
        await shown;
    }
}
