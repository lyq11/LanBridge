using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LanBridge {
static class ReceiverThreadTests {
    sealed class FakeSink : IReceiverSink {
        public Action Click; public readonly ConcurrentQueue<int> Threads=new ConcurrentQueue<int>();
        public readonly ManualResetEventSlim KeyObserved=new ManualResetEventSlim(),Blocked=new ManualResetEventSlim(),Unblock=new ManualResetEventSlim();
        public bool BlockNext; public Rectangle Bounds { get { return new Rectangle(0,0,2000,1000); } }
        public void Position(int x,int y) { Threads.Enqueue(Thread.CurrentThread.ManagedThreadId); }
        public void Keyboard(int vk,int scan,bool extended,bool up) { Threads.Enqueue(Thread.CurrentThread.ManagedThreadId); if(BlockNext&&!up) { BlockNext=false; Blocked.Set(); if(!Unblock.Wait(5000)) throw new IOException("test unblock timeout"); } KeyObserved.Set(); }
        public void Mouse(uint flags,uint data) { Threads.Enqueue(Thread.CurrentThread.ManagedThreadId); if(flags==4&&Click!=null) Click(); }
    }
    static byte[] Packet(char op,params int[] values) { using(var m=new MemoryStream()) using(var w=new BinaryWriter(m)) { w.Write((byte)op); foreach(int v in values) w.Write(v); return m.ToArray(); } }
    static void Check(bool value,string name) { if(!value) throw new Exception("FAIL: "+name); Console.WriteLine("PASS: "+name); }
    public static void Run() { TestQueue(); TestRecovery(); TestOwnWindow(); }
    static void TestRecovery() {
        long now=0;
        var session=new SessionState(()=>now);
        var blocked=new ManualResetEventSlim();
        var release=new ManualResetEventSlim();
        bool cleaned=false;
        session.Begin();
        using(var pump=new InputPump(b=> { blocked.Set(); release.Wait(3000); },()=>cleaned=true,e=>{})) {
            pump.Post(new byte[]{1});
            Check(blocked.Wait(1000),"receiver enters stalled call");
            session.End(pump,true);
            pump.Dispose();
            now=6*System.Diagnostics.Stopwatch.Frequency;
            Check(!session.CanStart&&!session.TakeInputRetry(),"no overlapping receiver while old input is blocked");
            release.Set();
            Check(pump.Join(1000)&&cleaned&&session.TakeInputRetry()&&!session.TakeInputRetry(),
                "retry once after old input releases its keys");
            session.Begin(); session.End(null,false);
            now*=2;
            Check(!session.TakeInputRetry(),"manual stop disables recovery");
        }
    }
    static void TestQueue() {
        var started=new ManualResetEventSlim(); var unblock=new ManualResetEventSlim(); var done=new ManualResetEventSlim();
        var seen=new ConcurrentQueue<byte[]>(); Exception failure=null;
        var pump=new InputPump(b=> { if(b[0]=='P') { started.Set(); unblock.Wait(); } else { seen.Enqueue(b); if(b[0]=='K') done.Set(); } },()=>{},e=>failure=e);
        try {
            pump.Post(Packet('P')); Check(started.Wait(1000),"dedicated input worker starts");
            bool accepted=true; for(int i=0;i<20000;i++) accepted&=pump.Post(Packet('M',1,0));
            pump.Post(Packet('B',0x201,0)); pump.Post(Packet('M',-1,0)); pump.Post(Packet('K',65,30,0));
            Check(accepted&&pump.PendingCount<=5,"high-rate moves coalesce into bounded queue");
            unblock.Set(); Check(done.Wait(2000)&&failure==null,"input backlog drains without UI callbacks");
            byte[][] result=seen.ToArray(); Check(result.Length==4&&result[0][0]=='M'&&BitConverter.ToInt32(result[0],1)==20000&&result[1][0]=='B'&&BitConverter.ToInt32(result[2],1)==-1&&result[3][0]=='K',"coalescing preserves displacement, click order, and direction reversal");
        } finally { unblock.Set(); pump.Dispose(); pump.Join(2000); }
    }
    static void TestOwnWindow() {
        Diagnostic.Disabled=true;
        var listener=new TcpListener(IPAddress.Loopback,0); listener.Start(); int port=((IPEndPoint)listener.LocalEndpoint).Port;
        var shown=new ManualResetEventSlim(); var minimized=new ManualResetEventSlim(); var hidden=new ManualResetEventSlim(); var restored=new ManualResetEventSlim();
        var sink=new FakeSink(); Exception failure=null; BridgeForm form=null; SecureWire receiver=null,peer=null; Thread ui=null; System.Threading.Timer pulse=null; int uiId=0;
        try {
            string key=SecureWire.NewKey(); var client=Task.Run(()=> { var tcp=new TcpClient(); tcp.Connect(IPAddress.Loopback,port); return new SecureWire(tcp,key,false); });
            receiver=new SecureWire(listener.AcceptTcpClient(),key,true); peer=client.Result; peer.Start(); pulse=new System.Threading.Timer(s=>peer.Send(Packet('P')),null,50,200);
            ui=new Thread(()=> { try {
                uiId=Thread.CurrentThread.ManagedThreadId; form=new BridgeForm(false,true) { Opacity=0,ShowInTaskbar=false }; form.AttachTestReceiver(receiver,sink);
                form.Shown+=(s,e)=>shown.Set(); Application.Run(form);
            } catch(Exception ex) { failure=ex; shown.Set(); } }); ui.SetApartmentState(ApartmentState.STA); ui.IsBackground=true; ui.Start();
            Check(shown.Wait(3000)&&failure==null,"receiver window and encrypted input test initialize");
            sink.Click=()=>form.Invoke(new Action(()=> { form.WindowState=FormWindowState.Minimized; if(!form.Visible&&form.IsTestConnectionAlive) minimized.Set(); }));
            peer.Send(Packet('E',1,5000)); peer.Send(Packet('B',0x201,0)); peer.Send(Packet('B',0x202,0));
            Check(minimized.Wait(2000),"receiver input clicks its own minimize without blocking UI");
            form.BeginInvoke(new Action(()=> { form.TestRestore(); restored.Set(); })); Check(restored.Wait(1000),"receiver restores after input-triggered minimize");
            sink.Click=()=>form.Invoke(new Action(()=> { form.TestSystemClose(); if(!form.Visible&&form.IsTestConnectionAlive) hidden.Set(); }));
            peer.Send(Packet('B',0x201,0)); peer.Send(Packet('B',0x202,0));
            Check(hidden.Wait(2000),"receiver input clicks its own close without deadlocking");
            peer.Send(Packet('K',65,30,0)); peer.Send(Packet('K',65,30,128)); Check(sink.KeyObserved.Wait(1500),"receiver continues processing keys after its own close");
            Check(sink.Threads.Count>0&&sink.Threads.All(id=>id!=uiId),"every received input injection runs off the UI thread");
            sink.BlockNext=true; peer.Send(Packet('K',66,48,0)); Check(sink.Blocked.Wait(1000),"simulate blocked native input call");
            hidden.Reset(); form.BeginInvoke(new Action(()=> { form.TestRestore(); form.TestSystemClose(); hidden.Set(); }));
            Check(hidden.Wait(1000),"close remains responsive while native input is blocked"); sink.Unblock.Set();
            form.BeginInvoke(new Action(form.TestExplicitExit)); Check(ui.Join(3000),"receiver exits cleanly after input-thread test"); if(failure!=null) throw failure;
        } finally {
            sink.Unblock.Set(); if(form!=null&&ui!=null&&ui.IsAlive) try { form.BeginInvoke(new Action(form.TestExplicitExit)); ui.Join(2000); } catch(InvalidOperationException cleanupError) { Console.WriteLine(cleanupError.GetType().Name); }
            if(pulse!=null) pulse.Dispose(); if(peer!=null) peer.Dispose(); if(receiver!=null) receiver.Dispose(); listener.Stop(); Diagnostic.Disabled=false;
        }
    }
}
}
