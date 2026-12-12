using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LanBridge {
sealed partial class BridgeForm {
    internal void AttachTestReceiver(SecureWire channel,IReceiverSink sink=null) {
        if(!testMode) throw new InvalidOperationException();
        controller=false; running=true; wire=channel;
        PrepareReceiver(channel,sink);
        channel.Message=b=>DispatchInput(channel,b,false);
        channel.Ended=s=>UI(()=> { if(wire==channel) StopSession(s); }); channel.Start();
    }
    internal bool IsTestConnectionAlive { get { return running&&wire!=null&&!IsDisposed&&tray.Visible; } }
    internal void TestSystemClose() { if(!testMode) throw new InvalidOperationException(); Message message=Message.Create(Handle,0x112,new IntPtr(0xf060),IntPtr.Zero); WndProc(ref message); }
    internal void TestExplicitExit() { if(!testMode) throw new InvalidOperationException(); exiting=true; Close(); }
    internal void TestRestore() { if(!testMode) throw new InvalidOperationException(); RestoreWindow(); }
}
static class LifecycleTests {
    static void Check(bool ok,string text) { if(!ok) throw new Exception("FAIL: "+text); Console.WriteLine("PASS: "+text); }
    public static void Run() {
        Diagnostic.Disabled=true;
        var listener=new TcpListener(IPAddress.Loopback,0); listener.Start(); int port=((IPEndPoint)listener.LocalEndpoint).Port;
        SecureWire receiver=null,peer=null; string key=SecureWire.NewKey(); int heartbeats=0; Exception failure=null; BridgeForm form=null;
        var closed=new ManualResetEventSlim(); var initialized=new ManualResetEventSlim(); var verified=new ManualResetEventSlim();
        System.Threading.Timer peerPulse=null; Thread ui=null;
        try {
            var connect=Task.Run(()=> { var tcp=new TcpClient(); tcp.Connect(IPAddress.Loopback,port); return new SecureWire(tcp,key,false); });
            receiver=new SecureWire(listener.AcceptTcpClient(),key,true); peer=connect.Result;
            peer.Message=b=> { if(b.Length==1&&b[0]=='P') Interlocked.Increment(ref heartbeats); }; peer.Ended=s=>closed.Set(); peer.Start();
            peerPulse=new System.Threading.Timer(s=>peer.Send(new byte[]{(byte)'P'}),null,100,250);
            ui=new Thread(()=> {
                try {
                    form=new BridgeForm(false,true) { Opacity=0,ShowInTaskbar=false };
                    form.AttachTestReceiver(receiver);
                    form.Shown+=(s,e)=> {
                        try {
                            form.TestSystemClose(); Check(!form.Visible&&form.IsTestConnectionAlive,"receiver title-bar close hides to tray and retains connection");
                            form.TestRestore(); form.Close(); Check(!form.Visible&&form.IsTestConnectionAlive,"receiver WM_CLOSE retains tray and connection");
                            // Exercise the FormClosing fallback independently of WM_CLOSE.
                            var args=new FormClosingEventArgs(CloseReason.UserClosing,false); form.InvokeClosingTest(args);
                            Check(args.Cancel&&form.IsTestConnectionAlive,"receiver FormClosing fallback cancels window disposal");
                            initialized.Set();
                            var timer=new System.Windows.Forms.Timer { Interval=6500 };
                            timer.Tick+=(sender,eventArgs)=> {
                                timer.Stop(); timer.Dispose();
                                try {
                                    Check(form.IsTestConnectionAlive&&!closed.IsSet&&Volatile.Read(ref heartbeats)>=8,"hidden receiver keeps encrypted heartbeats beyond disconnect timeout");
                                    form.TestFileFaultIsolation();
                                    form.TestRestore(); Check(form.Visible&&form.IsTestConnectionAlive,"restore receiver without reconnecting"); verified.Set();
                                } catch(Exception ex) { failure=ex; }
                                finally { form.TestExplicitExit(); }
                            }; timer.Start();
                        } catch(Exception ex) { failure=ex; initialized.Set(); form.TestExplicitExit(); }
                    };
                    Application.Run(form);
                } catch(Exception ex) { failure=ex; initialized.Set(); }
            });
            ui.SetApartmentState(ApartmentState.STA); ui.IsBackground=true; ui.Start();
            Check(initialized.Wait(5000),"receiver lifecycle test initializes");
            if(!ui.Join(12000)) throw new Exception("Receiver lifecycle test timed out.");
            if(failure!=null) throw failure;
            Check(verified.IsSet,"hidden receiver lifecycle verification completes");
            Check(closed.Wait(3000),"explicit tray Exit closes receiver connection");
        } finally {
            if(form!=null&&ui!=null&&ui.IsAlive) try { form.BeginInvoke(new Action(form.TestExplicitExit)); ui.Join(3000); } catch(InvalidOperationException cleanupError) { Console.WriteLine(cleanupError.GetType().Name); }
            if(peerPulse!=null) peerPulse.Dispose(); if(peer!=null) peer.Dispose(); if(receiver!=null) receiver.Dispose(); listener.Stop(); Diagnostic.Disabled=false;
        }
    }
}
sealed partial class BridgeForm {
    internal void InvokeClosingTest(FormClosingEventArgs e) { if(!testMode) throw new InvalidOperationException(); OnFormClosing(e); }
}
}
