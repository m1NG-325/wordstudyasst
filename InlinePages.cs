namespace WordStudyDesktop;

// Business pages stay inside the existing top-level window.
sealed class InlinePage : Panel
{
    internal readonly Panel Content=new(){Dock=DockStyle.Fill,Tag="page"};
    internal readonly QuietButton Back=new(){Text="‹  返回",Navigation=true,Width=90,Height=38};
    internal Button? AcceptButton;
    internal DialogResult Result=DialogResult.Cancel;
    internal event EventHandler? FormClosing,FormClosed;
    internal event Action? Finished;
    bool closed;
    internal InlinePage(string title){
        Dock=DockStyle.Fill;Tag="page";Text=title;
        var header=new Panel{Dock=DockStyle.Top,Height=76,Padding=new(24,18,24,12)};
        Back.Location=new(24,18);header.Controls.Add(Back);
        header.Controls.Add(new Label{Text=title,AutoSize=true,Font=new Font("Microsoft YaHei UI",18),Location=new(135,18)});
        Controls.Add(Content);Controls.Add(header);Back.Click+=(_,_)=>Close();
    }
    internal void Close(){if(closed)return;closed=true;FormClosing?.Invoke(this,EventArgs.Empty);Finished?.Invoke();FormClosed?.Invoke(this,EventArgs.Empty);}
    protected override void Dispose(bool disposing){if(disposing)Close();base.Dispose(disposing);}
}

sealed partial class MainForm
{
    static IEnumerable<Control> Descendants(Control root){
        foreach(Control child in root.Controls){
            yield return child;
            foreach(var nested in Descendants(child))yield return nested;
        }
    }
    readonly List<InlinePage> inlinePages=new();
    InlinePage Dialog(string title,int width=760,int height=620)=>new(title);
    Task<DialogResult> ShowInline(InlinePage page){
        var completion=new TaskCompletionSource<DialogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(inlinePages.Count>0)inlinePages[^1].Hide();
        shellLayout.Enabled=false;floatingBar?.Hide();
        inlinePages.Add(page);Controls.Add(page);page.BringToFront();DesktopTheme.Apply(page);AcceptButton=page.AcceptButton;page.Back.Focus();
        foreach(var button in Descendants(page).OfType<Button>().Where(button=>button.DialogResult!=DialogResult.None)){
            var result=button.DialogResult;button.DialogResult=DialogResult.None;button.Click+=(_,_)=>{page.Result=result;page.Close();};
        }
        page.Finished+=()=>{
            inlinePages.Remove(page);Controls.Remove(page);
            if(inlinePages.Count>0){inlinePages[^1].Show();inlinePages[^1].BringToFront();AcceptButton=inlinePages[^1].AcceptButton;}
            else{shellLayout.Enabled=true;AcceptButton=null;if(preferences.Flag("floatingControls"))ShowMiniBar();}
            completion.TrySetResult(page.Result);
        };
        return completion.Task;
    }
    void CloseInlinePages(){foreach(var page in inlinePages.ToArray().Reverse())page.Close();}
    protected override bool ProcessCmdKey(ref Message message,Keys keyData){
        if(keyData==Keys.Escape&&announcementClose!=null){announcementClose.PerformClick();return true;}
        if(keyData==Keys.Escape&&inlinePages.Count>0){inlinePages[^1].Close();return true;}
        return base.ProcessCmdKey(ref message,keyData);
    }
    async Task<bool> ConfirmInline(string title,string message){
        string owner=worker.Account.OwnerKey;
        using var page=Dialog(title);var panel=DialogStack(page);panel.Controls.Add(Copy(message,11));
        var confirm=new QuietButton{Text="确认",Primary=true,Width=130,DialogResult=DialogResult.Yes};panel.Controls.Add(confirm);page.AcceptButton=confirm;
        return await ShowInline(page)==DialogResult.Yes&&owner==worker.Account.OwnerKey;
    }
}
