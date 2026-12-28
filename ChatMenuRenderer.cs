using System.Drawing.Drawing2D;
namespace WordStudyDesktop;

sealed class ChatMenuRenderer : ToolStripProfessionalRenderer
{
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(DesktopTheme.Card);}
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using var shape=SoftPanel.Shape(new RectangleF(.5f,.5f,e.ToolStrip.Width-1,e.ToolStrip.Height-1),10);
        using var pen=new Pen(DesktopTheme.Line);e.Graphics.DrawPath(pen,shape);
    }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
        if(!e.Item.Selected&&!e.Item.Pressed)return;
        e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using var shape=SoftPanel.Shape(new RectangleF(2,1,e.Item.Width-4,e.Item.Height-2),6);
        using var fill=new SolidBrush(DesktopTheme.Hover);e.Graphics.FillPath(fill,shape);
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){e.TextColor=e.Item.Enabled?DesktopTheme.Ink:DesktopTheme.Muted;base.OnRenderItemText(e);}
    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){using var pen=new Pen(DesktopTheme.Line);e.Graphics.DrawLine(pen,8,e.Item.Height/2,e.Item.Width-8,e.Item.Height/2);}
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e){e.ArrowColor=DesktopTheme.Muted;base.OnRenderArrow(e);}
}
