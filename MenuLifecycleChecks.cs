using System.IO;
using System.Text.Json.Nodes;
namespace WordStudyDesktop;

sealed partial class MainForm
{
    void CheckMenuLifetimes(string folder){
        int outsideClicks=0,keyboardCloses=0,itemSelections=0;
        var identities=new Dictionary<Control,ContextMenuStrip>();
        foreach(bool dark in new[]{false,true}){
            SelectTheme(dark?"dark":"light");
            foreach(int page in new[]{0,2,4}){
                navigation[page].Button.PerformClick();Application.DoEvents();
                var buttons=Descendants(navigation[page].Page).OfType<Button>();
                var anchors=page==0?buttons.Where(button=>button.AccessibleName=="选择微信练习窗口").ToArray():
                    page==2?buttons.Where(button=>button.Text=="更多  ···").ToArray():
                    buttons.Where(button=>button.AccessibleName=="选择主题").ToArray();
                if(anchors.Length!=1)throw new Exception("Menu regression fixture did not find all anchors");
                var outside=page==4?themeChoiceButton!:buttons.Single(button=>button.Text=="刷新");
                foreach(var anchor in anchors){
                    for(int attempt=0;attempt<3;attempt++){
                        anchor.PerformClick();Application.DoEvents();var menu=ownedMenus[anchor];
                        if(!menu.Visible||menu.IsDisposed)throw new Exception("Menu did not open");
                        if(page==2&&attempt==0){using var preview=new Bitmap(menu.Width,menu.Height);menu.DrawToBitmap(preview,menu.ClientRectangle);preview.Save(Path.Combine(folder,(dark?"dark":"light")+"-records-menu.png"));}
                        if(identities.TryGetValue(anchor,out var original)&&!ReferenceEquals(original,menu))throw new Exception("Repeated openings leaked menu instances");
                        identities[anchor]=menu;
                        MenuCloseReproduction.OutsidePress(outside);
                        if(menu.Visible||menu.IsDisposed)throw new Exception("Outside click did not safely close menu");
                        if(page!=4)outside.PerformClick();Application.DoEvents();outsideClicks++;
                    }
                    anchor.PerformClick();Application.DoEvents();var active=ownedMenus[anchor];
                    var escapeMessage=Message.Create(active.Handle,0x0100,new IntPtr(27),IntPtr.Zero);
                    if(!Application.FilterMessage(ref escapeMessage))active.PreProcessMessage(ref escapeMessage);Application.DoEvents();
                    if(active.Visible||active.IsDisposed)throw new Exception("Escape did not safely close menu");keyboardCloses++;
                    if(page==2||page==4){
                        anchor.PerformClick();Application.DoEvents();var item=active.Items.Cast<ToolStripItem>().Single(entry=>entry.Text==(page==2?"全选 / 取消":dark?"深色":"浅色"));
                        item.PerformClick();Application.DoEvents();
                        if(active.Visible||active.IsDisposed)throw new Exception("Item selection did not safely close menu");itemSelections++;
                    }
                }
            }
        }
        if(ownedMenus.Count!=3||menuComponents.Components.Count!=3)throw new Exception("Menu ownership is not bounded to three anchors");
        navigation[0].Button.PerformClick();Application.DoEvents();
        File.WriteAllText(Path.Combine(folder,"menu-lifecycle-check.json"),new JsonObject{
            ["outsideClickCases"]=outsideClicks,["escapeCases"]=keyboardCloses,["selectionCases"]=itemSelections,
            ["ownedMenus"]=ownedMenus.Count,["darkAndLight"]=true,["nativeMessageFilterUsed"]=true,
            ["liveMouseOrKeyboardUsed"]=false,["liveAccountUsed"]=false
        }.ToJsonString(new(){WriteIndented=true}));
    }
}
