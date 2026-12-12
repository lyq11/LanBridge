using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace LanBridge {
// Receiver input must never run on the UI thread: SendInput, foreground apps,
// and other applications' hooks can stall independently of our window's lifetime.
sealed class InputPump : IDisposable {
    readonly LinkedList<byte[]> queue=new LinkedList<byte[]>(); readonly object gate=new object();
    readonly AutoResetEvent signal=new AutoResetEvent(false); readonly Action<byte[]> consume; readonly Action cleanup; readonly Action<Exception> failed;
    public readonly SecureWire Owner;
    readonly Thread thread; bool closed; long busySince; int stallReported; public int ThreadId { get; private set; }
    public InputPump(Action<byte[]> consume,Action cleanup,Action<Exception> failed,SecureWire owner=null) {
        Owner=owner;
        this.consume=consume; this.cleanup=cleanup; this.failed=failed;
        thread=new Thread(Run) { IsBackground=true,Name="LanBridge receiver input" }; thread.Start();
    }
    public bool Post(byte[] b) {
        lock(gate) {
            if(closed) return false;
            if(b.Length==9&&b[0]=='M'&&queue.Last!=null&&queue.Last.Value.Length==9&&queue.Last.Value[0]=='M') {
                byte[] tail=queue.Last.Value;
                long dx=(long)BitConverter.ToInt32(tail,1)+BitConverter.ToInt32(b,1),dy=(long)BitConverter.ToInt32(tail,5)+BitConverter.ToInt32(b,5);
                bool sameDirection=(long)BitConverter.ToInt32(tail,1)*BitConverter.ToInt32(b,1)>=0&&(long)BitConverter.ToInt32(tail,5)*BitConverter.ToInt32(b,5)>=0;
                if(sameDirection&&Math.Abs(dx)<=32768&&Math.Abs(dy)<=32768) { Buffer.BlockCopy(BitConverter.GetBytes((int)dx),0,tail,1,4); Buffer.BlockCopy(BitConverter.GetBytes((int)dy),0,tail,5,4); return true; }
            }
            if(queue.Count>=2048) return false;
            queue.AddLast((byte[])b.Clone()); signal.Set(); return true;
        }
    }
    void Run() {
        ThreadId=Thread.CurrentThread.ManagedThreadId;
        try {
            while(true) {
                byte[] packet=null;
                lock(gate) { if(closed) break; if(queue.First!=null) { packet=queue.First.Value; queue.RemoveFirst(); } }
                if(packet==null) signal.WaitOne(); else { Interlocked.Exchange(ref busySince,System.Diagnostics.Stopwatch.GetTimestamp()); try { consume(packet); } finally { Interlocked.Exchange(ref busySince,0); } }
            }
        } catch(Exception e) { Diagnostic.Error("input.process",e); lock(gate) { closed=true; queue.Clear(); } failed(e); }
        finally { try { cleanup(); } catch(Exception err) { Diagnostic.Error("input.cleanup",err); } signal.Dispose(); }
    }
    public void Dispose() { lock(gate) { if(closed) return; closed=true; queue.Clear(); signal.Set(); } }
    public bool ClaimStall() { long since=Interlocked.Read(ref busySince); return since!=0&&System.Diagnostics.Stopwatch.GetTimestamp()-since>3*System.Diagnostics.Stopwatch.Frequency&&Interlocked.Exchange(ref stallReported,1)==0; }
    internal int PendingCount { get { lock(gate) return queue.Count; } }
    internal bool Join(int milliseconds) { return thread.Join(milliseconds); }
}

interface IReceiverSink {
    Rectangle Bounds { get; }
    void Position(int x,int y);
    void Keyboard(int vk,int scan,bool extended,bool up);
    void Mouse(uint flags,uint data);
}
sealed class WindowsReceiverSink : IReceiverSink {
    public Rectangle Bounds { get { return SystemInformation.VirtualScreen; } }
    public void Position(int x,int y) { Native.Position(x,y); }
    public void Keyboard(int vk,int scan,bool extended,bool up) { Native.Keyboard(vk,scan,extended,up); }
    public void Mouse(uint flags,uint data) { Native.MouseInput(flags,data,0,0); }
}
sealed class ReceiverInput {
    readonly IReceiverSink sink; readonly Action<int> returnToController; readonly Action<string> status;
    readonly Dictionary<int,bool> keys=new Dictionary<int,bool>(); readonly HashSet<int> buttons=new HashSet<int>();
    bool active; int direction=1,x,y;
    public ReceiverInput(IReceiverSink sink,Action<int> returnToController,Action<string> status) { this.sink=sink; this.returnToController=returnToController; this.status=status; }
    static int V(byte[] b,int n) { return BitConverter.ToInt32(b,1+4*n); }
    public void Process(byte[] b) {
        if(b.Length==0) throw new IOException("空输入消息。"); char op=(char)b[0];
        int length=op=='P'||op=='L'?1:op=='E'||op=='M'||op=='B'?9:op=='K'?13:0;
        if(length==0||b.Length!=length) throw new IOException("无效接收端输入消息。");
        if(op=='P') return;
        if(op=='L') { Release(); status("鼠标已返回主控端。"); return; }
        Rectangle r=sink.Bounds;
        if(op=='E') {
            Release(); direction=V(b,0); if(direction!=1&&direction!=-1) throw new IOException("无效屏幕方向。");
            x=direction==1?r.Left+5:r.Right-6; y=r.Top+(int)((r.Height-1)*(Math.Max(0,Math.Min(10000,V(b,1)))/10000.0));
            active=true; sink.Position(x,y); status("正在接收鼠标和键盘 · Ctrl + Alt + Esc 停止"); return;
        }
        if(!active) return;
        if(op=='M') {
            int dx=V(b,0),dy=V(b,1); if(Math.Abs((long)dx)>32768||Math.Abs((long)dy)>32768) throw new IOException("无效鼠标位移。");
            int nx=x+dx,ny=Math.Max(r.Top,Math.Min(r.Bottom-1,y+dy));
            if((direction==1&&nx<r.Left)||(direction==-1&&nx>=r.Right)) { int relative=(int)((ny-r.Top)*10000L/Math.Max(1,r.Height-1)); Release(); returnToController(relative); status("鼠标已返回主控端。"); }
            else { x=Math.Max(r.Left,Math.Min(r.Right-1,nx)); y=ny; sink.Position(x,y); }
        } else if(op=='K') {
            int vk=V(b,0),scan=V(b,1),flags=V(b,2); if(vk<1||vk>255||scan<0||scan>65535) throw new IOException("无效按键。");
            bool up=(flags&128)!=0; sink.Keyboard(vk,scan,(flags&1)!=0,up); if(up) keys.Remove(vk); else keys[vk]=(flags&1)!=0;
        } else if(op=='B') Button(V(b,0),V(b,1));
    }
    void Button(int msg,int data) {
        uint flags=0,d=0; int id=0; bool up=false;
        switch(msg) {
            case 0x201: flags=2; id=1; break; case 0x202: flags=4; id=1; up=true; break;
            case 0x204: flags=8; id=2; break; case 0x205: flags=16; id=2; up=true; break;
            case 0x207: flags=32; id=3; break; case 0x208: flags=64; id=3; up=true; break;
            case 0x20B: case 0x20C: d=(uint)((data>>16)&0xffff); if(d!=1&&d!=2) throw new IOException("无效鼠标侧键。"); flags=msg==0x20B?128u:256u; id=(int)d+3; up=msg==0x20C; break;
            case 0x20A: flags=0x800; d=unchecked((uint)(int)(short)(data>>16)); break;
            case 0x20E: flags=0x1000; d=unchecked((uint)(int)(short)(data>>16)); break;
            default: throw new IOException("无效鼠标消息。");
        }
        sink.Mouse(flags,d); if(id!=0) { if(up) buttons.Remove(id); else buttons.Add(id); }
    }
    public void Release() {
        active=false;
        foreach(var key in keys.ToArray()) try { sink.Keyboard(key.Key,0,key.Value,true); } catch(Exception err) { Diagnostic.Error("keyboard.release",err); } keys.Clear();
        foreach(int b in buttons.ToArray()) try { sink.Mouse(b==1?4u:b==2?16u:b==3?64u:256u,b>=4?(uint)(b-3):0); } catch(Exception err) { Diagnostic.Error("mouse.release",err); } buttons.Clear();
    }
}
}
