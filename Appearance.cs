using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace LanBridge {
static class Fluent {
    public static readonly Color Accent=Color.FromArgb(0,103,192),Ink=Color.FromArgb(32,32,32),Muted=Color.FromArgb(104,104,104),Line=Color.FromArgb(228,228,228),Canvas=Color.FromArgb(250,250,250);
    public static GraphicsPath Round(RectangleF r,float radius) {
        float d=radius*2; var p=new GraphicsPath(); p.AddArc(r.X,r.Y,d,d,180,90); p.AddArc(r.Right-d,r.Y,d,d,270,90); p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90); p.AddArc(r.X,r.Bottom-d,d,d,90,90); p.CloseFigure(); return p;
    }
    public static void Monitor(Graphics g,Rectangle r,Color ink,bool accent) {
        using(var p=new Pen(ink,1.6f)) using(var fill=new SolidBrush(accent?Color.FromArgb(231,242,252):Color.FromArgb(248,248,248))) using(var path=Round(new Rectangle(r.X,r.Y,r.Width,r.Height-9),3)) {
            g.FillPath(fill,path); g.DrawPath(p,path); g.DrawLine(p,r.X+r.Width/2,r.Bottom-9,r.X+r.Width/2,r.Bottom-3); g.DrawLine(p,r.X+r.Width/2-9,r.Bottom-2,r.X+r.Width/2+9,r.Bottom-2);
        }
    }
}
sealed class FluentCard : Panel {
    public FluentCard() { SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true); BackColor=Fluent.Canvas; Padding=new Padding(20); }
    protected override void OnPaintBackground(PaintEventArgs e) {
        e.Graphics.Clear(Parent==null?Fluent.Canvas:Parent.BackColor); e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=Fluent.Round(new RectangleF(.5f,.5f,Width-1,Height-1),7)) using(var brush=new SolidBrush(Color.White)) using(var pen=new Pen(Fluent.Line)) { e.Graphics.FillPath(brush,path); e.Graphics.DrawPath(pen,path); }
    }
}
sealed class InputSurface : Panel {
    readonly Control editor;
    public InputSurface(Control editor) {
        this.editor=editor; Padding=new Padding(9,5,7,4); BackColor=Color.White; SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
        editor.Parent=this; editor.Dock=DockStyle.Fill; editor.Margin=Padding.Empty;
        var text=editor as TextBox; if(text!=null) text.BorderStyle=BorderStyle.None;
        var combo=editor as ComboBox; if(combo!=null) combo.FlatStyle=FlatStyle.Flat;
        editor.Enter+=(s,e)=>Invalidate(); editor.Leave+=(s,e)=>Invalidate(); editor.EnabledChanged+=(s,e)=> { editor.BackColor=editor.Enabled?Color.White:Color.FromArgb(247,247,247); Invalidate(); };
    }
    protected override void OnPaintBackground(PaintEventArgs e) {
        var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias; g.Clear(Parent==null?Color.White:Parent.BackColor);
        using(var path=Fluent.Round(new RectangleF(.5f,.5f,Width-1,Height-1),4)) using(var b=new SolidBrush(editor.Enabled?Color.White:Color.FromArgb(247,247,247))) using(var p=new Pen(editor.ContainsFocus?Fluent.Accent:Color.FromArgb(214,214,214))) { g.FillPath(b,path); g.DrawPath(p,path); }
    }
}
sealed class BrandMark : Control {
    public BrandMark() { SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true); }
    static void Draw(Graphics g) {
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var path=Fluent.Round(new RectangleF(0,0,32,32),7)) using(var b=new SolidBrush(Fluent.Accent)) g.FillPath(b,path);
        using(var p=new Pen(Color.FromArgb(175,217,250),1.7f)) g.DrawRectangle(p,5,7,15,11);
        using(var b=new SolidBrush(Fluent.Accent)) g.FillRectangle(b,12,13,16,13);
        using(var p=new Pen(Color.White,1.7f)) { g.DrawRectangle(p,12,13,15,10); g.DrawLine(p,19,23,19,26); g.DrawLine(p,16,27,23,27); }
    }
    protected override void OnPaint(PaintEventArgs e) { e.Graphics.Clear(Parent.BackColor); Draw(e.Graphics); }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    public static Icon CreateIcon() { using(var bitmap=new Bitmap(32,32)) { using(var g=Graphics.FromImage(bitmap)) Draw(g); IntPtr handle=bitmap.GetHicon(); try { using(var icon=Icon.FromHandle(handle)) return (Icon)icon.Clone(); } finally { DestroyIcon(handle); } } }
}
sealed class FluentButton : Button {
    bool hover,pressed;
    public FluentButton() { FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0; Cursor=Cursors.Hand; SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true); }
    protected override void OnMouseEnter(EventArgs e) { hover=true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover=pressed=false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed=true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed=false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnPaint(PaintEventArgs e) {
        bool primary=Object.Equals(Tag,"primary"); var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias;
        Color bg=!Enabled?Color.FromArgb(244,244,244):primary?(pressed?Color.FromArgb(0,75,145):hover?Color.FromArgb(0,92,174):Fluent.Accent):(pressed?Color.FromArgb(237,237,237):hover?Color.FromArgb(247,247,247):Color.White);
        g.Clear(Parent==null?Fluent.Canvas:Parent.BackColor);
        using(var path=Fluent.Round(new RectangleF(.5f,.5f,Width-1,Height-1),5)) using(var b=new SolidBrush(bg)) using(var p=new Pen(primary&&Enabled?bg:Fluent.Line)) { g.FillPath(b,path); g.DrawPath(p,path); }
        TextRenderer.DrawText(g,Text,Font,ClientRectangle,!Enabled?Color.FromArgb(160,160,160):primary?Color.White:Fluent.Ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        if(Focused&&ShowFocusCues) ControlPaint.DrawFocusRectangle(g,new Rectangle(3,3,Width-6,Height-6));
    }
}
sealed class FluentSwitch : CheckBox {
    public FluentSwitch() { AutoSize=false; Size=new Size(86,30); Cursor=Cursors.Hand; BackColor=Color.White; SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true); }
    protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias; g.Clear(BackColor);
        TextRenderer.DrawText(g,Checked?"开":"关",Font,new Rectangle(0,0,25,Height),Enabled?Fluent.Muted:Color.Gray,TextFormatFlags.VerticalCenter);
        using(var path=Fluent.Round(new RectangleF(32,4,43,21),10.5f)) using(var b=new SolidBrush(!Enabled?Color.FromArgb(225,225,225):Checked?Fluent.Accent:Color.White)) using(var p=new Pen(Checked?Fluent.Accent:Color.FromArgb(130,130,130))) { g.FillPath(b,path); g.DrawPath(p,path); }
        using(var b=new SolidBrush(Checked?Color.White:Fluent.Muted)) g.FillEllipse(b,Checked?57:36,8,13,13);
        if(Focused&&ShowFocusCues) ControlPaint.DrawFocusRectangle(g,new Rectangle(29,1,49,28));
    }
}
sealed class NavButton : Button {
    public int Kind; public bool Selected; bool hover;
    public NavButton() { Cursor=Cursors.Hand; FlatStyle=FlatStyle.Flat; FlatAppearance.BorderSize=0; TextAlign=ContentAlignment.MiddleLeft; SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true); }
    protected override void OnMouseEnter(EventArgs e) { hover=true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover=false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias; g.Clear(Parent.BackColor);
        if(Selected||hover) using(var path=Fluent.Round(new RectangleF(0,0,Width-1,Height-1),5)) using(var b=new SolidBrush(Selected?Color.FromArgb(227,235,243):Color.FromArgb(232,232,232))) g.FillPath(b,path);
        if(Selected) using(var b=new SolidBrush(Fluent.Accent)) g.FillRectangle(b,0,13,3,19);
        using(var p=new Pen(Selected?Fluent.Accent:Color.FromArgb(65,65,65),1.7f)) {
            if(Kind==0) { g.DrawRectangle(p,18,15,19,13); g.DrawLine(p,27,28,27,32); g.DrawLine(p,22,33,32,33); }
            else if(Kind==1) { g.DrawLine(p,18,19,37,19); g.DrawLine(p,33,15,37,19); g.DrawLine(p,33,23,37,19); g.DrawLine(p,18,29,37,29); g.DrawLine(p,18,29,22,25); g.DrawLine(p,18,29,22,33); }
            else { g.DrawEllipse(p,19,15,17,17); g.DrawEllipse(p,25,21,5,5); for(int i=0;i<8;i++) { double a=i*Math.PI/4; g.DrawLine(p,27.5f+(float)Math.Cos(a)*9,23.5f+(float)Math.Sin(a)*9,27.5f+(float)Math.Cos(a)*12,23.5f+(float)Math.Sin(a)*12); } }
        }
        TextRenderer.DrawText(g,Text,Font,new Rectangle(51,0,Width-58,Height),Fluent.Ink,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
    }
}
sealed class DeviceDiagram : Control {
    public bool Reverse;
    public DeviceDiagram() { Size=new Size(246,104); BackColor=Color.White; SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true); }
    protected override void OnPaint(PaintEventArgs e) {
        var g=e.Graphics; g.SmoothingMode=SmoothingMode.AntiAlias; g.Clear(BackColor);
        Fluent.Monitor(g,new Rectangle(10,14,65,51),Reverse?Color.FromArgb(107,123,138):Fluent.Accent,!Reverse); Fluent.Monitor(g,new Rectangle(164,14,65,51),Reverse?Fluent.Accent:Color.FromArgb(107,123,138),Reverse);
        using(var p=new Pen(Color.FromArgb(151,180,207),1.7f)) { p.DashStyle=DashStyle.Dot; g.DrawLine(p,91,36,148,36); p.DashStyle=DashStyle.Solid; int x=Reverse?91:148; g.DrawLine(p,x,36,x+(Reverse?5:-5),32); g.DrawLine(p,x,36,x+(Reverse?5:-5),40); }
        TextRenderer.DrawText(g,Reverse?"另一台":"本机",Font,new Rectangle(0,76,86,22),Fluent.Muted,TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g,Reverse?"本机":"另一台",Font,new Rectangle(153,76,86,22),Fluent.Muted,TextFormatFlags.HorizontalCenter);
    }
}

sealed partial class BridgeForm {
    Panel[] appearancePages; NavButton[] navigation;
    Label connectionHeading,connectionBadge,sidebarState,sharingNote; DeviceDiagram devices; bool previewMode;
    void BuildAppearance() {
        SuspendLayout(); Controls.Clear(); Padding=Padding.Empty; BackColor=Fluent.Canvas;
        Font=new Font("Microsoft YaHei UI",9.5f); StartPosition=FormStartPosition.CenterScreen;
        var main=new Panel { Dock=DockStyle.Fill,BackColor=Fluent.Canvas }; var sidebar=new Panel { Dock=DockStyle.Left,Width=220,BackColor=Color.FromArgb(243,243,243) }; Controls.Add(main); Controls.Add(sidebar);
        var brand=TextLabel(sidebar,"邻屏",70,34,120,35,19,true); brand.ForeColor=Fluent.Ink;
        sidebar.Controls.Add(new BrandMark { Location=new Point(24,39),Size=new Size(34,34) }); Icon=BrandMark.CreateIcon(); tray.Icon=Icon;
        TextLabel(sidebar,"LANBRIDGE",72,71,130,20,8,false).ForeColor=Fluent.Muted;
        TextLabel(sidebar,"设置",25,116,130,20,9,false).ForeColor=Fluent.Muted;
        var footer=new Panel { Dock=DockStyle.Bottom,Height=77,BackColor=Color.FromArgb(248,248,248) }; var host=new Panel { Dock=DockStyle.Fill,BackColor=Fluent.Canvas }; main.Controls.Add(host); main.Controls.Add(footer);
        footer.Paint+=(s,e)=> { using(var p=new Pen(Fluent.Line)) e.Graphics.DrawLine(p,0,0,footer.Width,0); };
        TextLabel(footer,"Ctrl + Alt + Esc  快速返回本机",30,29,330,23,9,false).ForeColor=Fluent.Muted;
        ReparentButton(save,footer,"保存配置",0,22,106); ReparentButton(start,footer,start.Text,0,22,112,true); ReparentButton(stop,footer,"停止连接",0,22,106);
        footer.Resize+=(s,e)=> { save.Left=footer.Width-362; start.Left=footer.Width-244; stop.Left=footer.Width-120; };
        appearancePages=new Panel[3]; navigation=new NavButton[3]; string[] labels={"设备连接","共享与传输","常规设置"};
        for(int i=0;i<3;i++) {
            int index=i; var page=new Panel { Dock=DockStyle.Fill,AutoScroll=true,BackColor=Fluent.Canvas }; host.Controls.Add(page); appearancePages[i]=page;
            var nav=new NavButton { Kind=i,Text=labels[i],Location=new Point(12,153+i*51),Size=new Size(196,45),Font=Font,AccessibleName=labels[i] }; sidebar.Controls.Add(nav); navigation[i]=nav; nav.Click+=(s,e)=>SelectPage(index);
        }
        var sideFoot=new Panel { Dock=DockStyle.Bottom,Height=113,BackColor=sidebar.BackColor }; sidebar.Controls.Add(sideFoot);
        TextLabel(sideFoot,Environment.MachineName,24,15,175,25,9.5f,true).AutoEllipsis=true;
        sidebarState=TextLabel(sideFoot,"● 未连接",24,43,178,23,9,false); sidebarState.ForeColor=Fluent.Muted;
        TextLabel(sideFoot,"版本 2.8  ·  Windows",24,77,184,23,8.5f,false).ForeColor=Fluent.Muted;
        BuildConnectionPage(appearancePages[0]); BuildSharingPage(appearancePages[1]); BuildGeneralPage(appearancePages[2]);
        status.TextChanged+=(s,e)=>UpdateConnectionAppearance(); role.SelectedIndexChanged+=(s,e)=>UpdateConnectionAppearance(); side.SelectedIndexChanged+=(s,e)=> { devices.Reverse=side.SelectedIndex==1; devices.Invalidate(); };
        SelectPage(0); UpdateConnectionAppearance(); ResumeLayout(true);
        footer.PerformLayout(); save.Left=footer.Width-362; start.Left=footer.Width-244; stop.Left=footer.Width-120;
    }
    Label TextLabel(Control parent,string text,int x,int y,int width,int height,float size,bool bold) {
        var l=new Label { Text=text,Location=new Point(x,y),Size=new Size(width,height),Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular),ForeColor=Fluent.Ink,BackColor=Color.Transparent }; parent.Controls.Add(l); return l;
    }
    Panel PageCanvas(Panel page,string heading,string description,int height) {
        var canvas=new Panel { Location=new Point(32,28),Size=new Size(744,height),BackColor=Fluent.Canvas }; page.Controls.Add(canvas);
        page.Resize+=(s,e)=>canvas.Width=Math.Max(680,page.ClientSize.Width-64);
        TextLabel(canvas,heading,0,0,650,42,22,true); TextLabel(canvas,description,0,49,700,30,9.5f,false).ForeColor=Fluent.Muted; return canvas;
    }
    FluentCard Card(Panel canvas,int y,int height) { var c=new FluentCard { Location=new Point(0,y),Size=new Size(canvas.Width,height),Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right }; canvas.Controls.Add(c); return c; }
    void ReparentButton(Button b,Control parent,string text,int x,int y,int width,bool primary=false) { b.Text=text; b.Parent=parent; b.Location=new Point(x,y); b.Size=new Size(width,34); b.Font=Font; b.Tag=primary?"primary":null; b.BackColor=Color.White; }
    Control Field(Control c,Control parent,int y,int width) { c.Font=Font; c.BackColor=c.Enabled?Color.White:Color.FromArgb(247,247,247); var surface=new InputSurface(c) { Parent=parent,Location=new Point(parent.Width-width-24,y),Size=new Size(width,34),Anchor=AnchorStyles.Top|AnchorStyles.Right }; return surface; }
    void BuildConnectionPage(Panel page) {
        var canvas=PageCanvas(page,"设备连接","一套鼠标键盘，自由穿行于两台电脑之间。",646);
        var summary=Card(canvas,103,172);
        connectionHeading=TextLabel(summary,"准备连接",24,23,400,28,12,true);
        status.Parent=summary; status.Location=new Point(24,67); status.Size=new Size(423,66); status.Font=new Font(Font.FontFamily,9.5f); status.ForeColor=Fluent.Muted; status.BackColor=Color.White; status.Anchor=AnchorStyles.Top|AnchorStyles.Left;
        connectionBadge=TextLabel(summary,"未连接",summary.Width-120,19,96,26,9,false); connectionBadge.Anchor=AnchorStyles.Top|AnchorStyles.Right; connectionBadge.TextAlign=ContentAlignment.MiddleCenter; connectionBadge.BackColor=Color.FromArgb(242,242,242); connectionBadge.ForeColor=Fluent.Muted;
        devices=new DeviceDiagram { Location=new Point(summary.Width-269,57),Anchor=AnchorStyles.Top|AnchorStyles.Right,Font=Font,Reverse=side.SelectedIndex==1 }; summary.Controls.Add(devices);
        var setup=Card(canvas,291,300); TextLabel(setup,"设备与布局",24,19,320,27,11,true);
        string[] names={"本机角色","另一台电脑的位置","另一台电脑的 IP","本机监听 IP","配对口令"}; Control[] fields={role,side,target,addresses,secret};
        Control keySurface=null;
        for(int i=0;i<names.Length;i++) { int y=61+i*44; TextLabel(setup,names[i],24,y+3,225,28,9.5f,false); fields[i].AccessibleName=names[i]; var surface=Field(fields[i],setup,y,408); if(i==4) keySurface=surface; }
        keySurface.Width=288; keySurface.Left=setup.Width-432; generate.Anchor=AnchorStyles.Top|AnchorStyles.Right; ReparentButton(generate,setup,"生成口令",setup.Width-132,237,108);
        TextLabel(canvas,"关闭窗口会继续在托盘运行；可从托盘菜单退出。",2,611,700,25,9,false).ForeColor=Fluent.Muted;
    }
    void ToggleCard(Panel canvas,int y,string title,string description,CheckBox toggle) {
        var card=Card(canvas,y,91); TextLabel(card,title,24,18,540,25,10.5f,false); TextLabel(card,description,24,48,540,25,9,false).ForeColor=Fluent.Muted;
        toggle.Parent=card; toggle.Location=new Point(card.Width-108,29); toggle.Size=new Size(84,31); toggle.Anchor=AnchorStyles.Top|AnchorStyles.Right; toggle.AccessibleName=title; toggle.BackColor=Color.White; toggle.Font=Font;
    }
    void BuildSharingPage(Panel page) {
        var canvas=PageCanvas(page,"共享与传输","让复制、粘贴和文件往来，像在同一台电脑上一样简单。",830);
        ToggleCard(canvas,103,"共享剪贴板","在两台电脑之间同步复制的文本和图片。",syncClipboard);
        var files=Card(canvas,207,143); TextLabel(files,"共享文件与文件夹",24,18,540,25,10.5f,false); TextLabel(files,"复制文件后自动发送，也可以手动选择文件。",24,48,540,25,9,false).ForeColor=Fluent.Muted;
        syncFiles.Parent=files; syncFiles.Location=new Point(files.Width-108,28); syncFiles.Size=new Size(84,31); syncFiles.Anchor=AnchorStyles.Top|AnchorStyles.Right; syncFiles.AccessibleName="共享文件与文件夹"; syncFiles.BackColor=Color.White;
        ReparentButton(sendFiles,files,"发送文件…",24,91,132); ReparentButton(sendFolder,files,"发送文件夹…",168,91,144);
        var bandwidth=Card(canvas,365,100); TextLabel(bandwidth,"传输速度上限",24,18,400,26,10.5f,false); TextLabel(bandwidth,"由主控设置；操作鼠标或延迟升高时自动降速。",24,53,500,26,9,false).ForeColor=Fluent.Muted;
        transferLimit.Parent=bandwidth; transferLimit.Location=new Point(bandwidth.Width-198,30); transferLimit.Size=new Size(100,28); transferLimit.Anchor=AnchorStyles.Top|AnchorStyles.Right; transferLimit.AccessibleName="传输速度上限 MiB/s";
        var unit=TextLabel(bandwidth,"MiB/s",bandwidth.Width-86,34,65,25,9,false); unit.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        var destination=Card(canvas,481,96); TextLabel(destination,"接收目录",24,17,400,26,10.5f,false); var path=TextLabel(destination,inbox,24,48,510,27,9,false); path.AutoEllipsis=true; path.ForeColor=Fluent.Muted; path.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right;
        ReparentButton(openInbox,destination,"打开文件夹",destination.Width-159,30,135); openInbox.Anchor=AnchorStyles.Top|AnchorStyles.Right;
        var activity=Card(canvas,593,116); TextLabel(activity,"传输动态",24,18,550,26,10.5f,false);
        transferStatus.Parent=activity; transferStatus.Location=new Point(24,51); transferStatus.Size=new Size(activity.Width-48,47); transferStatus.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right; transferStatus.Font=Font; transferStatus.ForeColor=Fluent.Muted; transferStatus.BackColor=Color.White;
        if(String.IsNullOrEmpty(transferStatus.Text)) transferStatus.Text="等待传输。连接成功后，即可共享剪贴板和文件。";
        ReparentButton(pauseTransfer,canvas,pauseTransfer.Text,0,725,128); ReparentButton(cancelTransfer,canvas,"取消当前传输",140,725,148);
        sharingNote=TextLabel(canvas,"这些设置同时应用于两台电脑，修改后立即生效。",2,777,700,25,9,false); sharingNote.ForeColor=Fluent.Muted;
    }
    void BuildGeneralPage(Panel page) {
        var canvas=PageCanvas(page,"常规设置","设置启动方式，让邻屏随时准备就绪。",655);
        ToggleCard(canvas,103,"自动连接与重连","启动时使用已保存的配置，连接中断后自动重试。",automatic);
        ToggleCard(canvas,207,"登录时启动","登录 Windows 后，在托盘中自动启动邻屏。",startup);
        var service=Card(canvas,323,171); TextLabel(service,"后台常驻服务",24,20,480,27,11,true);
        TextLabel(service,"登录后启动邻屏，并在程序异常退出后重新启动。",24,58,650,26,9.5f,false).ForeColor=Fluent.Muted;
        ReparentButton(install,service,"安装 / 更新服务…",24,112,178); ReparentButton(uninstall,service,"卸载服务…",214,112,139);
        TextLabel(service,"需要管理员权限",374,119,300,24,9,false).ForeColor=Fluent.Muted;
        var about=Card(canvas,510,100); TextLabel(about,"邻屏  2.8",24,18,500,28,12,true); TextLabel(about,"局域网直连  ·  无需账号  ·  Windows 鼠标键盘共享",24,55,660,25,9,false).ForeColor=Fluent.Muted;
    }
    void SelectPage(int index) {
        if(appearancePages==null) return;
        for(int i=0;i<3;i++) { appearancePages[i].Visible=i==index; navigation[i].Selected=i==index; navigation[i].Invalidate(); }
        appearancePages[index].BringToFront();
    }
    void UpdateConnectionAppearance() {
        if(connectionHeading==null) return; bool connected=wire!=null;
        string title=connected?(remote?"正在控制另一台电脑":controller?"设备已连接":"已连接主控端"):running?(controller?"正在连接…":"等待另一台电脑连接"):"准备连接";
        connectionHeading.Text=title; connectionBadge.Text=connected?"● 已连接":running?"● 连接中":"● 未连接";
        connectionBadge.BackColor=connected?Color.FromArgb(231,245,236):Color.FromArgb(241,241,241); connectionBadge.ForeColor=connected?Color.FromArgb(24,111,61):Fluent.Muted;
        sidebarState.Text=connected?"● 已连接":running?"● 连接中":"● 未连接"; sidebarState.ForeColor=connected?Color.FromArgb(24,111,61):Fluent.Muted;
    }
    internal void EnablePreview() {
        Text="邻屏 2.8 · 界面预览"; start.Enabled=stop.Enabled=save.Enabled=startup.Enabled=install.Enabled=uninstall.Enabled=false;
        previewMode=true; start.Enabled=true;
        target.Text="192.168.1.20"; automatic.Checked=true; status.Text="先在另一台电脑启动接收端，再填写 IP 和配对口令。";
    }
}
}
