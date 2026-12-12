using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace LanBridge {
static class GovernorTests {
    static void Check(bool ok,string text) { if(!ok) throw new Exception("FAIL: "+text); Console.WriteLine("PASS: "+text); }
    public static void Run() {
        double time=0; var g=new TransferGovernor(()=>time); g.SetLimit(2*1024*1024); g.Latency(2);
        Check(g.DelayMilliseconds(65537)>0,"bulk limiter does not allow an unbounded initial burst");
        time=.032; Check(g.DelayMilliseconds(65537)==0,"default 2 MiB/s budget releases a 64 KiB chunk");
        g.Activity(); time+=.04; Check(g.DelayMilliseconds(65537)>0,"input activity reduces bulk rate");
        time+=.22; Check(g.DelayMilliseconds(65537)==0,"active-input budget releases a chunk at reduced speed");
        g.Latency(180); time+=.4; Check(g.DelayMilliseconds(100)>0,"high input RTT pauses bulk transfer");
        time+=1; g.Latency(3); Check(g.DelayMilliseconds(100)==0,"bulk transfer resumes after latency recovers");
        g.Paused=true; time+=1; Check(g.DelayMilliseconds(100)>0,"manual pause blocks bulk data");
        g.Paused=false; time+=3; Check(g.DelayMilliseconds(100)>0,"missing input latency replies pause bulk data");
        TestWire();
    }
    static void TestWire() {
        var listener=new TcpListener(IPAddress.Loopback,0); listener.Start(); string key=SecureWire.NewKey();
        SecureWire server=null,client=null; var heartbeat=new ManualResetEventSlim(); var received=new ManualResetEventSlim(); var ack=new ManualResetEventSlim(); int chunks=0; Task producer=null;
        var cancellation=new CancellationTokenSource();
        try {
            int port=((IPEndPoint)listener.LocalEndpoint).Port;
            var accept=Task.Run(()=> { var tcp=listener.AcceptTcpClient(); server=new SecureWire(tcp,key,true,true); server.Message=b=> { if(b[0]=='A') ack.Set(); else if(b[0]=='P') heartbeat.Set(); else if(b[0]=='D'&&Interlocked.Increment(ref chunks)>=4) received.Set(); }; server.Start(); });
            var connection=new TcpClient(); connection.Connect(IPAddress.Loopback,port); client=new SecureWire(connection,key,false,true);
            var governor=new TransferGovernor { Paused=true }; client.Governor=governor; client.Start(); Check(accept.Wait(2000),"paced data channel establishes");
            byte[] payload=new byte[65537]; payload[0]=(byte)'D';
            producer=Task.Run(()=> { try { for(int i=0;i<20;i++) client.SendBulk(payload,cancellation.Token); } catch(OperationCanceledException) { return; } catch(IOException) { if(!cancellation.IsCancellationRequested) throw; } });
            Check(SpinWait.SpinUntil(()=>client.BufferedPackets==2,1000)&&!producer.IsCompleted,"bulk backpressure limits queued data to two chunks");
            client.Send(new byte[]{(byte)'P'});
            Check(heartbeat.Wait(1000)&&Volatile.Read(ref chunks)==0,"heartbeat bypasses paused data without breaking wire ordering");
            var confirm=Task.Run(()=>client.SendBulk(new byte[]{(byte)'A'},cancellation.Token));
            Check(confirm.Wait(1000)&&ack.Wait(1000)&&Volatile.Read(ref chunks)==0,
                "receipt bypasses full paused outbound queue");
            governor.Paused=false; governor.Latency(1); Check(received.Wait(2000),"paused data resumes on the same encrypted connection");
            governor.Paused=true; cancellation.Cancel(); client.Dispose(); Check(producer.Wait(2000),"cancellation unblocks a producer behind a paused transfer");
        } finally { cancellation.Cancel(); if(client!=null) client.Dispose(); if(server!=null) server.Dispose(); listener.Stop(); if(producer!=null) producer.Wait(2000); }
    }
}
sealed partial class BridgeForm {
    internal void TestFileFaultIsolation() {
        if(!testMode) throw new InvalidOperationException();
        SecureWire before=wire; InputPump input=receiverPump;
        DataFault("test file channel failure");
        if(wire!=before||receiverPump!=input||!running) throw new Exception("file failure terminated the input session");
        Console.WriteLine("PASS: file channel failure keeps the live input connection and receiver worker");
    }
}
}
