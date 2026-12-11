using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LanBridge {
static class Program {
    [STAThread] static int Main(string[] args) {
        if(args.Length==2&&args[0]=="--export-icon") { using(var icon=BrandMark.CreateIcon()) using(var file=File.Create(args[1])) icon.Save(file); return 0; }
        if (args.Contains("--self-test")) { try { Tests.Run(); return 0; } catch(Exception e) { Console.WriteLine(e); return 1; } }
        if(args.Contains("--service")) { System.ServiceProcess.ServiceBase.Run(new ResidentService()); return 0; }
        if(args.Contains("--preview")) {
            Native.SetProcessDPIAware(); Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            var preview=new BridgeForm(false,true); preview.EnablePreview(); Application.Run(preview); return 0;
        }
        bool fresh;
        using(var instance=new Mutex(true,"Local\\LanBridge-v2-"+System.Security.Principal.WindowsIdentity.GetCurrent().User.Value,out fresh)) {
        if(!fresh) { if(!args.Contains("--background")) MessageBox.Show("邻屏已经在运行，请从任务栏托盘图标打开。", "邻屏"); return 0; }
        Native.SetProcessDPIAware();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new BridgeForm(args.Contains("--background"))); return 0;
        }
    }
}

// Every connection uses mutual proof of the random pairing key, fresh nonces,
// directional session keys, AES-CBC + encrypt-then-HMAC, and ordered sequence numbers.
sealed class SecureWire : IDisposable {
    readonly TcpClient client; readonly NetworkStream stream;
    readonly byte[] encOut, macOut, encIn, macIn;
    readonly BlockingCollection<byte[]> queue;
    readonly ConcurrentQueue<byte[]> urgent=new ConcurrentQueue<byte[]>();
    readonly ManualResetEventSlim finished=new ManualResetEventSlim();
    public TransferGovernor Governor;
    internal int BufferedPackets { get { return queue.Count; } }
    long sendSequence, receiveSequence; int closed;
    public Action<byte[]> Message; public Action<string> Ended;
    public readonly string Binding;
    readonly bool bulk;
    public SecureWire(TcpClient c, string pairing, bool server, bool dataChannel=false) {
        bulk=dataChannel;
        queue=new BlockingCollection<byte[]>(bulk?2:1024);
        if(bulk) c.SendBufferSize=65536;
        client=c; client.NoDelay=true; client.ReceiveTimeout=5000; client.SendTimeout=3000; stream=c.GetStream();
        byte[] root=ParseKey(pairing), local=Random(32), peer;
        if(server) { WriteRaw(local); peer=ReadRaw(32); } else { peer=ReadRaw(32); WriteRaw(local); }
        byte[] sn=server?local:peer, cn=server?peer:local;
        byte[] transcript=Join(Encoding.ASCII.GetBytes(bulk?"LanBridge-v2.7-data":"LanBridge-v2.7-control"),sn,cn);
        if(server) {
            Verify(ReadRaw(32),Mac(root,Join(transcript,new byte[]{1})));
            WriteRaw(Mac(root,Join(transcript,new byte[]{2})));
        } else {
            WriteRaw(Mac(root,Join(transcript,new byte[]{1})));
            Verify(ReadRaw(32),Mac(root,Join(transcript,new byte[]{2})));
        }
        byte[] master=Mac(root,transcript); Binding=Convert.ToBase64String(Derive(master,"data-binding"));
        encOut=Derive(master,server?"s-e":"c-e"); macOut=Derive(master,server?"s-m":"c-m");
        encIn=Derive(master,server?"c-e":"s-e"); macIn=Derive(master,server?"c-m":"s-m");
        Array.Clear(root,0,root.Length); client.ReceiveTimeout=bulk?15000:4000;
    }
    public static byte[] ParseKey(string key) {
        byte[] b; try { b=Convert.FromBase64String(key.Trim()); } catch { throw new IOException("配对口令格式错误，请复制接收端生成的完整口令。"); }
        if(b.Length!=32) throw new IOException("配对口令长度错误，请使用工具生成的口令。"); return b;
    }
    public static string NewKey() { return Convert.ToBase64String(Random(32)); }
    static byte[] Random(int n) { byte[] b=new byte[n]; using(var r=RandomNumberGenerator.Create()) r.GetBytes(b); return b; }
    static byte[] Join(params byte[][] parts) { return parts.SelectMany(x=>x).ToArray(); }
    static byte[] Mac(byte[] key,byte[] data) { using(var h=new HMACSHA256(key)) return h.ComputeHash(data); }
    static byte[] Derive(byte[] master,string label) { return Mac(master,Encoding.ASCII.GetBytes(label)); }
    static void Verify(byte[] a,byte[] b) { int diff=a.Length^b.Length; for(int i=0;i<Math.Min(a.Length,b.Length);i++) diff|=a[i]^b[i]; if(diff!=0) throw new IOException("口令不一致，或数据校验失败。"); }
    void WriteRaw(byte[] b) { stream.Write(b,0,b.Length); }
    byte[] ReadRaw(int n) { byte[] b=new byte[n]; int pos=0; while(pos<n) { int r=stream.Read(b,pos,n-pos); if(r==0) throw new EndOfStreamException("对方已断开。"); pos+=r; } return b; }
    internal static byte[] Seal(byte[] key,byte[] mac,long seq,byte[] data) {
        byte[] iv=Random(16), cipher;
        using(var aes=Aes.Create()) { aes.Key=key; aes.IV=iv; using(var tr=aes.CreateEncryptor()) cipher=tr.TransformFinalBlock(Join(BitConverter.GetBytes(seq),data),0,8+data.Length); }
        byte[] body=Join(iv,cipher); return Join(body,Mac(mac,body));
    }
    internal static byte[] Open(byte[] key,byte[] mac,long seq,byte[] frame) {
        if(frame.Length<64 || frame.Length>262144 || (frame.Length-48)%16!=0) throw new IOException("无效数据帧。");
        byte[] body=frame.Take(frame.Length-32).ToArray(); Verify(frame.Skip(frame.Length-32).ToArray(),Mac(mac,body));
        byte[] plain;
        using(var aes=Aes.Create()) { aes.Key=key; aes.IV=body.Take(16).ToArray(); using(var tr=aes.CreateDecryptor()) plain=tr.TransformFinalBlock(body,16,body.Length-16); }
        if(plain.Length<9 || BitConverter.ToInt64(plain,0)!=seq) throw new IOException("数据顺序校验失败。"); return plain.Skip(8).ToArray();
    }
    public void Start() {
        Task.Run(()=>WriteLoop());
        Task.Run(()=> { try { while(Volatile.Read(ref closed)==0) { int n=BitConverter.ToInt32(ReadRaw(4),0); if(n<64||n>(bulk?262144:4096)) throw new IOException("无效帧长度。"); byte[] b=Open(encIn,macIn,receiveSequence++,ReadRaw(n)); if(Message!=null) Message(b); } } catch(Exception e) { Fail(e); } });
    }
    void WritePacket(byte[] b) { byte[] f=Seal(encOut,macOut,sendSequence++,b); WriteRaw(BitConverter.GetBytes(f.Length)); WriteRaw(f); }
    void DrainUrgent() { byte[] b; while(urgent.TryDequeue(out b)) WritePacket(b); }
    void WriteLoop() {
        try {
            while(Volatile.Read(ref closed)==0) {
                DrainUrgent(); byte[] b; if(!queue.TryTake(out b,50)) continue;
                if(bulk&&b.Length>0&&b[0]=='D'&&Governor!=null) {
                    int delay;
                    while((delay=Governor.DelayMilliseconds(b.Length))>0) { DrainUrgent(); if(finished.Wait(delay)) return; }
                }
                if(Volatile.Read(ref closed)!=0) return; DrainUrgent(); WritePacket(b);
            }
        } catch(Exception e) { Fail(e); }
    }
    public bool Send(byte[] data) {
        if(Volatile.Read(ref closed)!=0) return false;
        if(bulk&&data.Length>0&&(data[0]=='P'||data[0]=='S'||data[0]=='A'||data[0]=='V')) { if(urgent.Count>64) { Fail(new IOException("控制消息拥堵。")); return false; } urgent.Enqueue(data); return true; }
        try { if(queue.TryAdd(data)) return true; Fail(new IOException("网络拥堵，已释放控制。")); } catch(InvalidOperationException) {} return false;
    }
    public void SendBulk(byte[] data,CancellationToken token) { while(Volatile.Read(ref closed)==0) { token.ThrowIfCancellationRequested(); try { if(queue.TryAdd(data,100,token)) return; } catch(InvalidOperationException) { break; } } throw new IOException("文件连接已关闭。"); }
    void Fail(Exception e) { if(Interlocked.Exchange(ref closed,1)!=0) return; finished.Set(); client.Close(); queue.CompleteAdding(); if(Ended!=null) Ended(e.Message); }
    public void Dispose() { Fail(new IOException("连接已停止。")); }
}

static class Native {
    public delegate IntPtr Hook(int code,IntPtr w,IntPtr l);
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int x,y; }
    [StructLayout(LayoutKind.Sequential)] public struct Mouse { public POINT pt; public uint data,flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct Key { public uint vk,scan,flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct MInput { public int dx,dy; public uint data,flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KInput { public ushort vk,scan; public uint flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] public struct Union { [FieldOffset(0)] public MInput mouse; [FieldOffset(0)] public KInput key; }
    [StructLayout(LayoutKind.Sequential)] public struct INPUT { public uint type; public Union u; }
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll",SetLastError=true)] public static extern IntPtr SetWindowsHookEx(int id,Hook proc,IntPtr module,uint thread);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] public static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr w,IntPtr l);
    [DllImport("kernel32.dll",CharSet=CharSet.Auto)] public static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll",SetLastError=true)] public static extern uint SendInput(uint count,INPUT[] inputs,int size);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int key);
    public static void Keyboard(int vk,int scan,bool extended,bool up) {
        INPUT i=new INPUT(); i.type=1; i.u.key.vk=(ushort)vk; i.u.key.scan=(ushort)scan;
        i.u.key.flags=(extended?1u:0u)|(up?2u:0u); Inject(i);
    }
    public static void MouseInput(uint flags,uint data,int x,int y) { INPUT i=new INPUT(); i.u.mouse.flags=flags; i.u.mouse.data=data; i.u.mouse.dx=x; i.u.mouse.dy=y; Inject(i); }
    public static void Position(int x,int y) {
        Rectangle r=SystemInformation.VirtualScreen;
        MouseInput(0x8000|0x4000|1,0,(int)((x-r.Left)*65535L/Math.Max(1,r.Width-1)),(int)((y-r.Top)*65535L/Math.Max(1,r.Height-1)));
    }
    static void Inject(INPUT i) { if(SendInput(1,new INPUT[]{i},Marshal.SizeOf(typeof(INPUT)))!=1) throw new IOException("Windows 拒绝模拟输入；如目标是管理员窗口，请用相同权限运行接收端。"); }
}

sealed partial class BridgeForm : Form {
    readonly FluentDropdown role=new FluentDropdown(), side=new FluentDropdown(), addresses=new FluentDropdown();
    readonly TextBox target=new TextBox(), secret=new TextBox();
    readonly Button start=new FluentButton(), stop=new FluentButton(), generate=new FluentButton();
    readonly Label status=new Label();
    readonly System.Windows.Forms.Timer heartbeat=new System.Windows.Forms.Timer();
    readonly bool testMode;
    System.Threading.Timer networkHeartbeat;
    InputPump receiverPump;
    readonly TransferGovernor governor=new TransferGovernor();
    long probeStamp,probeSentAt;
    HookWorker hookWorker; StaWorker clipboardWorker;
    TcpListener listener; TcpClient pending; SecureWire wire;
    readonly object networkGate=new object();
    volatile bool running,controller,remote; int generation,direction=1; long cooldown;
    Point anchor; int returnY=5000;
    readonly HashSet<int> physicalKeys=new HashSet<int>();
    public BridgeForm(bool background=false,bool testMode=false) {
        this.testMode=testMode;
        Text="邻屏 2.7 · 局域网共享"; ClientSize=new Size(1060,780); MinimumSize=new Size(1040,800); FormBorderStyle=FormBorderStyle.Sizable; MaximizeBox=true;
        Font=new Font("Microsoft YaHei UI",10); BackColor=Color.FromArgb(246,248,251); Padding=new Padding(22);
        var title=new Label { Text="邻屏  LanBridge",Font=new Font(Font.FontFamily,20,FontStyle.Bold),Location=new Point(24,18),AutoSize=true }; Controls.Add(title);
        AddLabel("一套鼠标键盘，在两台 Windows 之间移动。",24,61,600);
        AddLabel("本机角色",24,108,100); role.DropDownStyle=ComboBoxStyle.DropDownList; role.Items.AddRange(new object[]{"主控端（插着鼠标键盘的电脑）","接收端（另一台电脑）"}); role.SelectedIndex=0; Place(role,140,104,470);
        AddLabel("接收端位置",24,152,110); side.DropDownStyle=ComboBoxStyle.DropDownList; side.Items.AddRange(new object[]{"在主控电脑右边","在主控电脑左边"}); side.SelectedIndex=0; Place(side,140,148,470);
        AddLabel("接收端 IP",24,196,100); target.Text="192.168.1.8"; Place(target,140,192,470);
        AddLabel("本机监听 IP",24,240,110); addresses.DropDownStyle=ComboBoxStyle.DropDownList;
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up)) foreach(var a in nic.GetIPProperties().UnicastAddresses.Where(a=>a.Address.AddressFamily==AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address) && !a.Address.ToString().StartsWith("169.254."))) addresses.Items.Add(a.Address.ToString());
        if(addresses.Items.Count>0) { addresses.SelectedIndex=0; for(int i=0;i<addresses.Items.Count;i++) if(addresses.Items[i].ToString().StartsWith("192.168.")) { addresses.SelectedIndex=i; break; } }
        Place(addresses,140,236,470);
        AddLabel("配对口令",24,284,100); secret.UseSystemPasswordChar=true; Place(secret,140,280,360); generate.Text="生成 / 显示"; Place(generate,508,279,102);
        start.Text="开始连接"; Place(start,140,330,224); stop.Text="停止 / 释放控制"; stop.Enabled=false; Place(stop,376,330,234);
        status.Location=new Point(24,383); status.Size=new Size(600,48); status.ForeColor=Color.FromArgb(30,80,130); Controls.Add(status);
        AddLabel("紧急返回：Ctrl + Alt + Esc　 ·　关闭窗口进入托盘，托盘菜单可退出",24,693,610);
        role.SelectedIndexChanged+=(s,e)=>RefreshRole(); generate.Click+=(s,e)=> { secret.Text=SecureWire.NewKey(); secret.UseSystemPasswordChar=false; };
        start.Click+=(s,e)=>StartSession(); stop.Click+=(s,e)=>StopSession("已停止，控制在本机。");
        heartbeat.Interval=500; heartbeat.Tick+=(s,e)=> { if(!testMode) { RetryConnection(); RetryDataChannel(); } }; heartbeat.Start();
        networkHeartbeat=new System.Threading.Timer(s=> {
            try {
                SecureWire input=Volatile.Read(ref wire),data=Volatile.Read(ref dataWire); if(input!=null) input.Send(Packet('P')); if(data!=null) data.Send(new byte[]{(byte)'P'});
                if(input!=null) {
                    long now=System.Diagnostics.Stopwatch.GetTimestamp(); long last=Interlocked.Read(ref probeSentAt);
                    if(now-last>System.Diagnostics.Stopwatch.Frequency) { Interlocked.Exchange(ref probeSentAt,now); if(Interlocked.Read(ref probeStamp)==0||now-Interlocked.Read(ref probeStamp)>System.Diagnostics.Stopwatch.Frequency*3) { Interlocked.Exchange(ref probeStamp,now); byte[] ping=new byte[9]; ping[0]=(byte)'T'; Buffer.BlockCopy(BitConverter.GetBytes(now),0,ping,1,8); input.Send(ping); } }
                }
                InputPump pump=Volatile.Read(ref receiverPump); if(pump!=null&&pump.ClaimStall()) { Diagnostic.Write("receiver input worker stalled"); UI(()=> { if(receiverPump==pump) StopSession("接收输入线程无响应，已暂停连接；请退出并重新启动被控端。",false); }); }
            } catch(Exception e) { Diagnostic.Write("heartbeat-error "+e.GetType().Name); }
        },null,500,500);
        InitializeFeatures(background); BuildAppearance(); RefreshRole();
        if(!testMode) clipboardWorker=new StaWorker("LanBridge clipboard",tick:PollClipboard,failed:e=>ReportClipboard("剪贴板处理失败："+e.Message));
    }
    void AddLabel(string text,int x,int y,int width) { Controls.Add(new Label { Text=text,Location=new Point(x,y),Size=new Size(width,26) }); }
    void Place(Control c,int x,int y,int w) { c.Location=new Point(x,y); c.Size=new Size(w,31); Controls.Add(c); }
    void RefreshRole() { bool main=role.SelectedIndex==0; target.Enabled=main; side.Enabled=main; addresses.Enabled=!main; status.Text=main?"先在另一台电脑启动接收端，再填 IP 和相同口令。":"生成口令，点击开始监听，再把 IP 和口令填入主控端。"; start.Text=main?"开始连接":"开始监听"; ApplySharingDisplay(); }
    void UI(Action a) { try { if(!IsDisposed&&IsHandleCreated) BeginInvoke(a); } catch(InvalidOperationException) {} }
    static byte[] Packet(char op,params int[] values) { using(var m=new MemoryStream()) using(var w=new BinaryWriter(m)) { w.Write((byte)op); foreach(int v in values) w.Write(v); return m.ToArray(); } }
    static int V(byte[] b,int index) { return BitConverter.ToInt32(b,1+index*4); }
    void Send(char op,params int[] values) { if(wire!=null) wire.Send(Packet(op,values)); }
    void StartSession() {
        if(previewMode) { status.Text="这是界面预览。正式使用请直接运行 LanBridge.exe。"; return; }
        try { SecureWire.ParseKey(secret.Text); } catch(Exception e) { status.Text=e.Message; return; }
        controller=role.SelectedIndex==0; direction=side.SelectedIndex==0?1:-1;
        IPAddress ip;
        if(!IPAddress.TryParse(controller?target.Text.Trim():addresses.Text,out ip) || ip.AddressFamily!=AddressFamily.InterNetwork) { status.Text="请输入有效的 IPv4 地址。"; return; }
        try { SaveOptions(); } catch(Exception e) { status.Text="配置保存失败："+e.Message; return; }
        retryAt=0; int epoch; lock(networkGate) { running=true; epoch=++generation; } string key=secret.Text.Trim(); bool isController=controller;
        governor.Reset(); Interlocked.Exchange(ref probeStamp,0); dataConnectedOnce=false;
        role.Enabled=side.Enabled=target.Enabled=addresses.Enabled=secret.Enabled=generate.Enabled=start.Enabled=false; stop.Enabled=true;
        status.Text=controller?"正在连接接收端…":"正在监听 "+ip+":24872，等待主控端…";
        try {
            InstallHooks();
            if(!controller) { listener=new TcpListener(ip,24872); listener.Start(1); }
            TcpListener currentListener=listener;
            Task.Run(()=> {
                TcpClient tcp=null; SecureWire session=null;
                try {
                    if(isController) { tcp=new TcpClient(AddressFamily.InterNetwork); RegisterPending(tcp,epoch,false); var task=tcp.ConnectAsync(ip,24872); if(!task.Wait(5000)) throw new IOException("连接超时，请检查接收端 IP、监听状态和防火墙。"); }
                    else tcp=currentListener.AcceptTcpClient();
                    RegisterPending(tcp,epoch,false); session=new SecureWire(tcp,key,!isController);
                    SecureWire ready=session;
                    UI(()=> {
                        if(epoch!=generation||!running) { ready.Dispose(); return; }
                        wire=ready; pending=null; if(listener!=null) { listener.Stop(); listener=null; }
                        if(!isController) PrepareReceiver(ready);
                        ready.Message=b=>DispatchInput(ready,b,isController);
                        ready.Ended=message=>UI(()=> { if(wire==ready) StopSession("连接断开："+message,true); });
                        ready.Start(); status.Text=controller?"已连接。把鼠标移到屏幕"+(direction==1?"右":"左")+"边缘，即可控制另一台。":"已配对，等待主控端移入鼠标。";
                        cooldown=Environment.TickCount; StartDataChannel(ip,ready.Binding,epoch,isController);
                    });
                } catch(Exception e) { if(session!=null) session.Dispose(); else if(tcp!=null) tcp.Close(); UI(()=> { if(epoch==generation) StopSession("连接失败："+e.GetBaseException().Message,true); }); }
            });
        } catch(Exception e) { StopSession("启动失败："+e.Message,true); }
    }
    void InstallHooks() { hookWorker=new HookWorker(controller,KeyHook,MouseHook,()=>physicalKeys.Clear()); }
    void StopSession(string message,bool retry=false) {
        Diagnostic.Write("stop role="+(controller?"controller":"receiver")+" reason="+message);
        lock(networkGate) { running=false; ++generation; if(pending!=null) { pending.Close(); pending=null; } }
        StopDataChannel(); retryAt=retry&&automatic.Checked?DateTime.UtcNow.Ticks+TimeSpan.FromSeconds(5).Ticks:0;
        if(remote) { Send('L'); ReturnLocal(); } HookWorker hooks=hookWorker; hookWorker=null; if(hooks!=null) hooks.Dispose(); remote=false;
        InputPump input=Interlocked.Exchange(ref receiverPump,null); if(input!=null) input.Dispose();
        SecureWire old=wire; wire=null; if(old!=null) old.Dispose();
        if(listener!=null) { listener.Stop(); listener=null; } if(pending!=null) { pending.Close(); pending=null; }
        role.Enabled=secret.Enabled=generate.Enabled=start.Enabled=true; stop.Enabled=false; RefreshRole(); status.Text=message;
    }
    void ReturnLocal() {
        remote=false; Rectangle r=SystemInformation.VirtualScreen;
        Native.SetCursorPos(direction==1?r.Right-12:r.Left+11,r.Top+(int)((r.Height-1)*(returnY/10000.0)));
        cooldown=Environment.TickCount; UI(()=>status.Text="已返回本机。");
    }
    void EnterRemote(Native.POINT p) {
        Rectangle r=SystemInformation.VirtualScreen; returnY=(int)((p.y-r.Top)*10000L/Math.Max(1,r.Height-1));
        remote=true; anchor=new Point(r.Left+r.Width/2,r.Top+r.Height/2);
        Send('E',direction,returnY); Native.SetCursorPos(anchor.X,anchor.Y); UI(()=>status.Text="正在控制另一台电脑 · Ctrl + Alt + Esc 返回");
    }
    IntPtr MouseHook(int code,IntPtr w,IntPtr l) {
        if(code<0||!running||!controller||wire==null) return Native.CallNextHookEx(IntPtr.Zero,code,w,l);
        Native.Mouse m=(Native.Mouse)Marshal.PtrToStructure(l,typeof(Native.Mouse));
        if((m.flags&1)!=0) return Native.CallNextHookEx(IntPtr.Zero,code,w,l);
        int msg=w.ToInt32();
        governor.Activity();
        if(!remote) {
            Rectangle r=SystemInformation.VirtualScreen;
            if(msg==0x200 && unchecked((uint)(Environment.TickCount-(int)cooldown))>700 && physicalKeys.Count==0 && !AnyButtonDown() && (direction==1?m.pt.x>=r.Right-1:m.pt.x<=r.Left)) { EnterRemote(m.pt); return new IntPtr(1); }
            return Native.CallNextHookEx(IntPtr.Zero,code,w,l);
        }
        if(msg==0x200) {
            int dx=m.pt.x-anchor.X,dy=m.pt.y-anchor.Y;
            if(dx!=0||dy!=0) { Send('M',dx,dy); Native.SetCursorPos(anchor.X,anchor.Y); }
        } else Send('B',msg,unchecked((int)m.data));
        return new IntPtr(1);
    }
    static bool AnyButtonDown() { return new int[]{1,2,4,5,6}.Any(v=>(Native.GetAsyncKeyState(v)&0x8000)!=0); }
    IntPtr KeyHook(int code,IntPtr w,IntPtr l) {
        if(code<0||!running) return Native.CallNextHookEx(IntPtr.Zero,code,w,l);
        Native.Key k=(Native.Key)Marshal.PtrToStructure(l,typeof(Native.Key));
        if((k.flags&0x10)!=0) return Native.CallNextHookEx(IntPtr.Zero,code,w,l);
        governor.Activity();
        bool up=(k.flags&0x80)!=0; int vk=(int)k.vk;
        if(up) physicalKeys.Remove(vk); else physicalKeys.Add(vk);
        bool ctrl=physicalKeys.Contains(0xA2)||physicalKeys.Contains(0xA3)||physicalKeys.Contains(0x11);
        bool alt=physicalKeys.Contains(0xA4)||physicalKeys.Contains(0xA5)||physicalKeys.Contains(0x12);
        if(!up&&vk==27&&ctrl&&alt) { if(controller&&remote) { Send('L'); ReturnLocal(); } else UI(()=>StopSession("已紧急停止，控制在本机。")); return new IntPtr(1); }
        if(controller&&remote) { Send('K',vk,(int)k.scan,(int)k.flags); return new IntPtr(1); }
        return Native.CallNextHookEx(IntPtr.Zero,code,w,l);
    }
    void Receive(byte[] b) {
        if(b.Length==0) throw new IOException("空消息。"); char op=(char)b[0];
        int expected=op=='P'||op=='L'?1:op=='R'?5:op=='E'||op=='M'||op=='B'?9:op=='K'?13:0;
        if(expected==0||b.Length!=expected) throw new IOException("无效消息。");
        if(op=='P') return;
        if(controller) { if(op!='R') throw new IOException("对方发送了角色不允许的消息。"); if(remote) { returnY=Math.Max(0,Math.Min(10000,V(b,0))); ReturnLocal(); } return; }
        throw new IOException("被控端输入必须由独立线程处理。");
    }
    void PrepareReceiver(SecureWire channel,IReceiverSink sink=null) {
        var engine=new ReceiverInput(sink??new WindowsReceiverSink(),y=>channel.Send(Packet('R',y)),message=>UI(()=> { if(wire==channel) status.Text=message; }));
        receiverPump=new InputPump(engine.Process,engine.Release,error=>UI(()=> { if(wire==channel) StopSession("接收输入失败："+error.Message,true); }),channel);
    }
    void DispatchInput(SecureWire channel,byte[] b,bool main) {
        if(!Object.ReferenceEquals(Volatile.Read(ref wire),channel)) return;
        if(b.Length==9&&(b[0]=='T'||b[0]=='U')) {
            if(b[0]=='T') { byte[] pong=(byte[])b.Clone(); pong[0]=(byte)'U'; channel.Send(pong); }
            else { long stamp=BitConverter.ToInt64(b,1); if(stamp==Interlocked.Read(ref probeStamp)&&stamp!=0) { governor.Latency((System.Diagnostics.Stopwatch.GetTimestamp()-stamp)*1000.0/System.Diagnostics.Stopwatch.Frequency); Interlocked.CompareExchange(ref probeStamp,0,stamp); } }
            return;
        }
        if(b.Length==1&&b[0]=='P') return;
        if(b.Length>0&&(b[0]=='M'||b[0]=='B'||b[0]=='K')) governor.Activity();
        if(main) { HookWorker hooks=hookWorker; if(hooks!=null) hooks.Post(()=> { if(wire==channel) { try { Receive(b); } catch(Exception e) { UI(()=>StopSession(e.Message,true)); } } }); return; }
        InputPump input=Volatile.Read(ref receiverPump);
        if(input!=null&&!Object.ReferenceEquals(input.Owner,channel)) return;
        if(input==null||!input.Post(b)) throw new IOException("输入线程已停止或队列拥堵。");
    }
}

static class Tests {
    static void Check(bool v,string name) { if(!v) throw new Exception("FAIL: "+name); Console.WriteLine("PASS: "+name); }
    public static void Run() {
        Check(Marshal.SizeOf(typeof(Native.INPUT))==(IntPtr.Size==8?40:28),"Win32 INPUT layout");
        byte[] k=SecureWire.ParseKey(SecureWire.NewKey()),m=SecureWire.ParseKey(SecureWire.NewKey()),payload=Encoding.UTF8.GetBytes("keyboard+mouse");
        byte[] f=SecureWire.Seal(k,m,7,payload); Check(SecureWire.Open(k,m,7,f).SequenceEqual(payload),"encrypted packet round trip");
        bool rejected=false; try { SecureWire.Open(k,m,8,f); } catch(IOException) { rejected=true; } Check(rejected,"reject replay / wrong sequence");
        f[20]^=1; rejected=false; try { SecureWire.Open(k,m,7,f); } catch(IOException) { rejected=true; } Check(rejected,"reject tampered ciphertext");
        TestNetwork(false); TestNetwork(true); FeatureTests.Run();
    }
    static void TestNetwork(bool wrongKey) {
        var listener=new TcpListener(IPAddress.Loopback,0); listener.Start(); int port=((IPEndPoint)listener.LocalEndpoint).Port;
        string key=SecureWire.NewKey(); var got=new ManualResetEventSlim(); SecureWire server=null,client=null;
        var task=Task.Run(()=> { TcpClient accepted=listener.AcceptTcpClient(); try { server=new SecureWire(accepted,key,true); server.Message=b=> { if(b.SequenceEqual(new byte[]{75,1,2,3})) got.Set(); }; server.Start(); } catch(IOException) { accepted.Close(); if(!wrongKey) throw; } });
        try {
            var tcp=new TcpClient(); tcp.Connect(IPAddress.Loopback,port);
            bool denied=false; try { client=new SecureWire(tcp,wrongKey?SecureWire.NewKey():key,false); } catch(IOException) { denied=true; tcp.Close(); }
            if(wrongKey) Check(denied,"reject wrong pairing key");
            else { client.Start(); client.Send(new byte[]{75,1,2,3}); Check(got.Wait(3000),"authenticated TCP message delivery"); }
            Check(task.Wait(6000),"handshake worker terminates");
        } finally { if(client!=null) client.Dispose(); if(server!=null) server.Dispose(); listener.Stop(); }
    }
}
}
