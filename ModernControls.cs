using System.Drawing.Drawing2D;
namespace WordStudyDesktop;

// Keep native text editing, password masking, IME, selection and keyboard behavior.
sealed class RoundedInput : Panel
{
    internal TextBox Editor {get;}
    bool hover;
    internal RoundedInput(TextBox editor,int width){
        Editor=editor;Width=width;Height=44;Margin=new(0,0,10,0);TabStop=false;DoubleBuffered=true;
        editor.BorderStyle=BorderStyle.None;editor.Margin=Padding.Empty;editor.Dock=DockStyle.None;
        editor.Font=new Font("Microsoft YaHei UI",10);
        Controls.Add(editor);
        editor.Enter+=(_,_)=>Invalidate();editor.Leave+=(_,_)=>Invalidate();
        editor.FontChanged+=(_,_)=>PerformLayout();
        MouseEnter+=(_,_)=>{hover=true;Invalidate();};MouseLeave+=(_,_)=>{hover=false;Invalidate();};
        Click+=(_,_)=>editor.Focus();
    }
    protected override void OnLayout(LayoutEventArgs e){
        base.OnLayout(e);if(Editor==null)return;int inset=(int)(12*DeviceDpi/96f);
        Editor.Bounds=new(inset,Math.Max(0,(ClientSize.Height-Editor.PreferredHeight)/2),Math.Max(1,ClientSize.Width-inset*2),Editor.PreferredHeight);
    }
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.Clear(Parent?.BackColor??DesktopTheme.Page);
        using var path=SoftPanel.Shape(new RectangleF(.75f,.75f,Width-1.5f,Height-1.5f),10*DeviceDpi/96f);
        using var fill=new SolidBrush(DesktopTheme.Input);e.Graphics.FillPath(fill,path);
        using var pen=new Pen(Editor.Focused?DesktopTheme.Focus: hover?DesktopTheme.Muted:DesktopTheme.Line,Editor.Focused?1.5f:1);
        e.Graphics.DrawPath(pen,path);
    }
}

// Cover only the native scroll-bar gutter; keep the scroll owner's native behavior.
sealed class ModernScrollBar : Control
{
    [System.Runtime.InteropServices.DllImport("uxtheme.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
    static extern int SetWindowTheme(IntPtr window,string application,string? id);
    readonly ScrollableControl owner;
    int dragOffset;
    internal ModernScrollBar(ScrollableControl owner){
        this.owner=owner;TabStop=false;DoubleBuffered=true;Cursor=Cursors.Hand;AccessibleRole=AccessibleRole.ScrollBar;
        owner.Scroll+=(_,_)=>Invalidate();owner.Layout+=(_,_)=>RefreshBar();owner.VisibleChanged+=(_,_)=>RefreshBar();owner.SizeChanged+=(_,_)=>RefreshBar();
        owner.LocationChanged+=(_,_)=>RefreshBar();
    }
    internal void RefreshBar(){
        if(Parent==null)return;Bounds=new(owner.Right-SystemInformation.VerticalScrollBarWidth,owner.Top,SystemInformation.VerticalScrollBarWidth,owner.Height);
        Visible=owner.Visible&&owner.VerticalScroll.Visible;BringToFront();Invalidate();
    }
    internal void ApplyNativeTheme(){if(owner.IsHandleCreated)SetWindowTheme(owner.Handle,DesktopTheme.Dark?"DarkMode_Explorer":"Explorer",null);RefreshBar();}
    int Range=>Math.Max(0,owner.DisplayRectangle.Height-owner.ClientSize.Height);
    Rectangle Thumb{
        get{int height=Math.Min(Height,Math.Max(34,(int)((long)Height*owner.ClientSize.Height/Math.Max(1,owner.DisplayRectangle.Height))));int top=Range==0?0:(int)((long)Math.Clamp(-owner.AutoScrollPosition.Y,0,Range)*(Height-height)/Range);return new((Width-5)/2,top,5,height);}
    }
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.Clear(owner.Parent?.BackColor??DesktopTheme.Page);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        if(Thumb.Height<1)return;using var shape=SoftPanel.Shape(Thumb,2.5f);using var brush=new SolidBrush(DesktopTheme.Dark?Color.FromArgb(76,76,76):Color.FromArgb(185,185,185));e.Graphics.FillPath(brush,shape);
    }
    void MoveThumb(int y){int available=Height-Thumb.Height;if(available>0)owner.AutoScrollPosition=new(0,(int)((long)Math.Clamp(y-dragOffset,0,available)*Range/available));Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;dragOffset=e.Y>=Thumb.Top&&e.Y<=Thumb.Bottom?e.Y-Thumb.Top:Thumb.Height/2;Capture=true;MoveThumb(e.Y);}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture)MoveThumb(e.Y);}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);Capture=false;}
    protected override void OnMouseWheel(MouseEventArgs e){base.OnMouseWheel(e);int lines=SystemInformation.MouseWheelScrollLines;int step=lines<0?owner.ClientSize.Height:Math.Max(1,lines)*owner.Font.Height;owner.AutoScrollPosition=new(0,Math.Clamp(-owner.AutoScrollPosition.Y-e.Delta/120*step,0,Range));Invalidate();}
}

sealed class ModernCheckBox : CheckBox
{
    internal ModernCheckBox(){SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);Cursor=Cursors.Hand;}
    public override Size GetPreferredSize(Size proposedSize){var size=TextRenderer.MeasureText(Text,Font);return new(size.Width+30,Math.Max(26,size.Height+4));}
    protected override void OnCheckedChanged(EventArgs e){base.OnCheckedChanged(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.Clear(Parent?.BackColor??DesktopTheme.Page);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        int side=(int)(17*DeviceDpi/96f),top=(Height-side)/2;
        using var shape=SoftPanel.Shape(new RectangleF(1,top,side,side),4);
        using var fill=new SolidBrush(Checked?DesktopTheme.Ink:DesktopTheme.Input);e.Graphics.FillPath(fill,shape);
        using var edge=new Pen(Checked?DesktopTheme.Ink:DesktopTheme.Muted);e.Graphics.DrawPath(edge,shape);
        if(Checked){using var tick=new Pen(DesktopTheme.Page,1.8f){StartCap=LineCap.Round,EndCap=LineCap.Round};e.Graphics.DrawLines(tick,new[]{new PointF(4,top+side*.52f),new PointF(7,top+side*.72f),new PointF(side-2,top+side*.3f)});}
        var bounds=new Rectangle(side+10,0,Math.Max(1,Width-side-10),Height);
        TextRenderer.DrawText(e.Graphics,Text,Font,bounds,Enabled?DesktopTheme.Ink:DesktopTheme.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,bounds,DesktopTheme.Muted,Parent?.BackColor??DesktopTheme.Page);
    }
}

sealed class SwitchControl : CheckBox
{
    internal SwitchControl(){AutoSize=false;Size=new(44,26);Cursor=Cursors.Hand;SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);AccessibleRole=AccessibleRole.CheckButton;}
    protected override void OnCheckedChanged(EventArgs e){base.OnCheckedChanged(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        e.Graphics.Clear(Parent?.BackColor??DesktopTheme.Page);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        var track=new RectangleF(2,3,Width-4,Height-6);using var shape=SoftPanel.Shape(track,track.Height/2);
        using var fill=new SolidBrush(Checked?Color.FromArgb(67,132,242):DesktopTheme.Dark?Color.FromArgb(65,65,65):Color.FromArgb(195,195,195));e.Graphics.FillPath(fill,shape);
        float diameter=track.Height-6;using var knob=new SolidBrush(Color.White);e.Graphics.FillEllipse(knob,Checked?track.Right-diameter-3:track.X+3,track.Y+3,diameter,diameter);
        if(Focused&&ShowFocusCues){using var pen=new Pen(DesktopTheme.Focus);e.Graphics.DrawPath(pen,shape);}
    }
}

sealed class PreferenceRow : TableLayoutPanel
{
    internal bool Divider=true;
    internal PreferenceRow(){DoubleBuffered=true;ColumnCount=2;RowCount=1;Margin=Padding.Empty;Padding=new(0,8,0,8);Height=76;ColumnStyles.Add(new(SizeType.Percent,100));ColumnStyles.Add(new(SizeType.Absolute,330));RowStyles.Add(new(SizeType.Percent,100));}
    protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);if(Divider){using var pen=new Pen(DesktopTheme.Line);e.Graphics.DrawLine(pen,0,Height-1,Width,Height-1);}}
}

sealed partial class MainForm
{
    QuietButton? themeChoiceButton;
    void SelectTheme(string mode){
        preferences.Set("theme",System.Text.Json.Nodes.JsonValue.Create(mode));DesktopTheme.Select(mode);
        if(themeChoiceButton!=null)themeChoiceButton.Text=(mode=="light"?"浅色":mode=="dark"?"深色":"跟随系统")+"  ⌄";
        ApplyAppearance();
    }
    static RoundedInput Input(TextBox editor,int width,string name=""){
        if(name.Length>0)editor.AccessibleName=name;
        return new(editor,width);
    }
    static Control Preference(string title,string detail,Control action,int height=76){
        var row=new PreferenceRow{Height=height};
        if(detail.Length==0){
            var titleOnly=Copy(title,10);titleOnly.AutoSize=false;titleOnly.Dock=DockStyle.Fill;titleOnly.TextAlign=ContentAlignment.MiddleLeft;titleOnly.Margin=Padding.Empty;
            action.Anchor=AnchorStyles.Right;action.Margin=Padding.Empty;row.Controls.Add(titleOnly,0,0);row.Controls.Add(action,1,0);return row;
        }
        var description=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Margin=Padding.Empty,Padding=new(0,7,10,0)};
        var label=Copy(title,10);label.Margin=new(0,0,0,5);description.Controls.Add(label);
        if(detail.Length>0){var hint=Copy(detail,8.5f,Muted);hint.MaximumSize=new(330,0);description.Controls.Add(hint);}
        action.Anchor=AnchorStyles.Right;action.Margin=Padding.Empty;row.Controls.Add(description,0,0);row.Controls.Add(action,1,0);return row;
    }
    static Control PreferenceGroup(params Control[] rows){
        var card=new SoftPanel{Width=730,Height=rows.Sum(row=>row.Height)+32,Radius=13,Padding=new(16),Margin=new(0,0,0,22)};
        var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=rows.Length,Margin=Padding.Empty};
        for(int i=0;i<rows.Length;i++){body.RowStyles.Add(new(SizeType.Absolute,rows[i].Height));if(rows[i] is PreferenceRow preference)preference.Divider=i<rows.Length-1;rows[i].Dock=DockStyle.Fill;rows[i].Margin=Padding.Empty;body.Controls.Add(rows[i],0,i);}
        card.Controls.Add(body);return card;
    }
    static Label SectionLabel(string title){var label=Copy(title,11);label.Margin=new(0,12,0,12);return label;}
    static Control AlignedActions(Button[] leading,Button[] trailing){
        int rightWidth=trailing.Sum(button=>button.Width+8);
        var row=new TableLayoutPanel{Height=54,ColumnCount=2,RowCount=1,Margin=Padding.Empty,Padding=new(0,6,0,6)};
        row.ColumnStyles.Add(new(SizeType.Percent,100));row.ColumnStyles.Add(new(SizeType.Absolute,rightWidth));
        var left=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Margin=Padding.Empty};
        var right=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,FlowDirection=FlowDirection.RightToLeft,Margin=Padding.Empty};
        foreach(var button in leading){button.Height=36;button.Margin=new(0,0,8,0);left.Controls.Add(button);}
        foreach(var button in trailing){button.Height=36;button.Margin=new(8,0,0,0);right.Controls.Add(button);}
        row.Controls.Add(left,0,0);row.Controls.Add(right,1,0);return row;
    }
}
