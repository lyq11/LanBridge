using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace LanBridge {
// Entirely drawn here: no native combo-box frame, arrow button, or list window.
sealed class FluentDropdown : Control {
    public readonly List<object> Items=new List<object>();
    int selected=-1; ToolStripDropDown popup; DropdownList list;
    public event EventHandler SelectedIndexChanged;
    public ComboBoxStyle DropDownStyle { get; set; }
    public int SelectedIndex {
        get { return selected; }
        set { if(value < -1||value>=Items.Count) throw new ArgumentOutOfRangeException("value"); if(value==selected) return; selected=value; Text=value<0?"":Convert.ToString(Items[value]); Invalidate(); if(SelectedIndexChanged!=null) SelectedIndexChanged(this,EventArgs.Empty); }
    }
    public object SelectedItem { get { return selected<0?null:Items[selected]; } set { SelectedIndex=Items.IndexOf(value); } }
    public FluentDropdown() {
        SetStyle(ControlStyles.Selectable|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        TabStop=true; Cursor=Cursors.Hand; AccessibleRole=AccessibleRole.ComboBox; BackColor=Color.White;
    }
    protected override void OnPaint(PaintEventArgs e) {
        e.Graphics.Clear(BackColor); e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(0,0,Math.Max(0,Width-28),Height),Enabled?Fluent.Ink:Color.FromArgb(153,153,153),TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
        using(var p=new Pen(Enabled?Fluent.Muted:Color.FromArgb(175,175,175),1.5f)) { int x=Width-16,y=Height/2; bool open=popup!=null&&popup.Visible; int sign=open?-1:1; e.Graphics.DrawLines(p,new[]{new Point(x-4,y-sign*2),new Point(x,y+sign*2),new Point(x+4,y-sign*2)}); }
    }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if(e.Button==MouseButtons.Left&&Enabled) { Focus(); if(popup!=null&&popup.Visible) popup.Close(); else OpenPopup(); } }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if(Parent!=null) Parent.Invalidate(); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); if(Parent!=null) Parent.Invalidate(); Invalidate(); }
    protected override bool IsInputKey(Keys keyData) { Keys k=keyData&Keys.KeyCode; return k==Keys.Up||k==Keys.Down||k==Keys.Home||k==Keys.End||base.IsInputKey(keyData); }
    protected override void OnKeyDown(KeyEventArgs e) {
        if(e.KeyCode==Keys.Space||e.KeyCode==Keys.Enter||e.KeyCode==Keys.F4||(e.Alt&&e.KeyCode==Keys.Down)) { OpenPopup(); e.Handled=true; e.SuppressKeyPress=true; }
        else if(e.KeyCode==Keys.Down||e.KeyCode==Keys.Up) { if(Items.Count>0) SelectedIndex=Math.Max(0,Math.Min(Items.Count-1,selected+(e.KeyCode==Keys.Down?1:-1))); e.Handled=true; }
        else if(e.KeyCode==Keys.Home&&Items.Count>0) { SelectedIndex=0; e.Handled=true; }
        else if(e.KeyCode==Keys.End&&Items.Count>0) { SelectedIndex=Items.Count-1; e.Handled=true; }
        base.OnKeyDown(e);
    }
    protected override void OnEnabledChanged(EventArgs e) { if(!Enabled&&popup!=null) popup.Close(); Invalidate(); base.OnEnabledChanged(e); }
    void OpenPopup() {
        if(!Enabled||Items.Count==0||popup!=null&&popup.Visible) return;
        if(popup!=null) { popup.Dispose(); popup=null; }
        list=new DropdownList(this); int width=Math.Max(Width+18,240); list.Size=new Size(width,Math.Min(Items.Count,7)*42+12);
        var host=new ToolStripControlHost(list) { Margin=Padding.Empty,Padding=Padding.Empty,AutoSize=false,Size=list.Size };
        popup=new ToolStripDropDown { AutoSize=false,Padding=new Padding(1),Margin=Padding.Empty,BackColor=Color.White,DropShadowEnabled=true,Size=new Size(width+2,list.Height+2),Font=Font };
        popup.Items.Add(host);
        popup.Closed+=(s,e)=> { Invalidate(); if(Parent!=null) Parent.Invalidate(); };
        using(var path=Fluent.Round(new RectangleF(0,0,popup.Width,popup.Height),7)) popup.Region=new Region(path);
        popup.Show(this,new Point(-9,Height+9)); list.Focus(); Invalidate();
    }
    void Choose(int index) { if(index>=0&&index<Items.Count) SelectedIndex=index; if(popup!=null) popup.Close(); Focus(); }
    protected override void Dispose(bool disposing) { if(disposing&&popup!=null) popup.Dispose(); base.Dispose(disposing); }
    sealed class DropdownList : Control {
        readonly FluentDropdown owner; int hover,offset;
        public DropdownList(FluentDropdown owner) { this.owner=owner; Font=owner.Font; BackColor=Color.White; Cursor=Cursors.Hand; TabStop=true; hover=Math.Max(0,owner.SelectedIndex); offset=Math.Max(0,hover-6); SetStyle(ControlStyles.Selectable|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true); }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias; g.Clear(Color.White);
            for(int i=offset;i<Math.Min(owner.Items.Count,offset+7);i++) {
                int y=6+(i-offset)*42; bool chosen=i==owner.SelectedIndex;
                if(chosen||i==hover) using(var path=Fluent.Round(new RectangleF(5,y,Width-10,38),4)) using(var b=new SolidBrush(chosen?Color.FromArgb(231,241,251):Color.FromArgb(245,245,245))) g.FillPath(b,path);
                if(chosen) using(var pen=new Pen(Fluent.Accent,1.8f)) g.DrawLines(pen,new[]{new Point(16,y+19),new Point(20,y+23),new Point(27,y+15)});
                TextRenderer.DrawText(g,Convert.ToString(owner.Items[i]),Font,new Rectangle(38,y,Width-50,38),chosen?Fluent.Accent:Fluent.Ink,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPadding);
            }
        }
        protected override void OnMouseMove(MouseEventArgs e) { int index=offset+(e.Y-6)/42; if(e.Y>=6&&index<owner.Items.Count&&hover!=index) { hover=index; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if(e.Button==MouseButtons.Left&&e.Y>=6) owner.Choose(offset+(e.Y-6)/42); base.OnMouseDown(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { offset=Math.Max(0,Math.Min(Math.Max(0,owner.Items.Count-7),offset+(e.Delta>0?-1:1))); Invalidate(); base.OnMouseWheel(e); }
        protected override bool IsInputKey(Keys keyData) { Keys k=keyData&Keys.KeyCode; return k==Keys.Up||k==Keys.Down||k==Keys.Home||k==Keys.End||base.IsInputKey(keyData); }
        protected override void OnKeyDown(KeyEventArgs e) {
            if(e.KeyCode==Keys.Escape) owner.popup.Close();
            else if(e.KeyCode==Keys.Enter||e.KeyCode==Keys.Space) owner.Choose(hover);
            else { if(e.KeyCode==Keys.Down) hover=Math.Min(owner.Items.Count-1,hover+1); else if(e.KeyCode==Keys.Up) hover=Math.Max(0,hover-1); else if(e.KeyCode==Keys.Home) hover=0; else if(e.KeyCode==Keys.End) hover=owner.Items.Count-1; if(hover<offset) offset=hover; if(hover>=offset+7) offset=hover-6; Invalidate(); }
            e.Handled=true; e.SuppressKeyPress=true; base.OnKeyDown(e);
        }
    }
}
}
