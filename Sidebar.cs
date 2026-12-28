namespace WordStudyDesktop;

sealed partial class MainForm
{
    TableLayoutPanel shellLayout=null!,sidebarLayout=null!;
    Panel sidebarHeading=null!;
    Label sidebarBrand=null!;
    QuietButton sidebarToggle=null!;
    readonly ToolTip sidebarTips=new(){ShowAlways=true};
    bool sidebarCollapsed;
    void SetSidebarCollapsed(bool collapsed,bool save=true){
        sidebarCollapsed=collapsed;
        shellLayout.SuspendLayout();sidebarLayout.SuspendLayout();
        shellLayout.ColumnStyles[0].Width=collapsed?64:232;
        sidebarLayout.Padding=collapsed?new Padding(8,14,8,14):new Padding(12,14,12,14);
        sidebarBrand.Visible=!collapsed;
        sidebarToggle.Location=collapsed?new(3,3):new(166,3);
        sidebarToggle.AccessibleName=collapsed?"展开侧栏":"收起侧栏";sidebarTips.SetToolTip(sidebarToggle,sidebarToggle.AccessibleName);
        foreach(var item in navigation){
            item.Button.IconOnly=collapsed;item.Button.Width=collapsed?48:208;
            item.Button.AccessibleName=item.Button.Text;sidebarTips.SetToolTip(item.Button,collapsed?item.Button.Text:"");item.Button.Invalidate();
        }
        sidebarLayout.ResumeLayout(true);shellLayout.ResumeLayout(true);
        if(save)preferences.Set("sidebarCollapsed",System.Text.Json.Nodes.JsonValue.Create(collapsed));
    }
}
