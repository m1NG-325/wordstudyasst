namespace WordStudyDesktop;

sealed partial class MainForm
{
    readonly System.ComponentModel.Container menuComponents=new();
    readonly Dictionary<Control,ContextMenuStrip> ownedMenus=new();

    ContextMenuStrip MenuFor(Control anchor){
        if(!ownedMenus.TryGetValue(anchor,out var menu)){
            menu=new ContextMenuStrip(menuComponents){ShowImageMargin=false,Renderer=new ChatMenuRenderer(),Padding=new(6),MinimumSize=new(220,0)};
            menu.ItemAdded+=(_,e)=>{e.Item!.AutoSize=false;e.Item.Size=new(220,e.Item is ToolStripSeparator?9:36);e.Item.Padding=new(10,4,10,4);};
            menu.SizeChanged+=(_,_)=>{
                if(menu.Width<4||menu.Height<4)return;
                using var shape=SoftPanel.Shape(new RectangleF(0,0,menu.Width,menu.Height),10);var old=menu.Region;menu.Region=new Region(shape);old?.Dispose();
            };
            ownedMenus.Add(anchor,menu);
        }
        // A closed drop-down is still used by WinForms' modal message filter.
        // Retain one menu per anchor until the form is disposed; rebuild only
        // its items between openings, after the previous close has returned.
        foreach(var item in menu.Items.Cast<ToolStripItem>().ToArray())item.Dispose();
        menu.BackColor=DesktopTheme.Card;menu.ForeColor=Ink;menu.Font=Font;
        return menu;
    }

    protected override void Dispose(bool disposing){
        if(disposing)menuComponents.Dispose();
        base.Dispose(disposing);
    }
}
