using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace LanBridge {
// Lifecycle changes run on the UI dispatcher. The worker owns the socket until
// handoff. A cancelled attempt can never replace a newer channel.
sealed class ConnectionSlot : IDisposable {
    sealed class Attempt : IDisposable {
        readonly object gate=new object();
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        TcpListener listener;
        TcpClient pending;

        public int Listen(IPAddress ip,int port) {
            listener=new TcpListener(ip,port);
            listener.Start(1);
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        TcpClient Track(TcpClient socket) {
            lock(gate) {
                if(stop.IsCancellationRequested) { socket.Close(); throw new OperationCanceledException(); }
                return pending=socket;
            }
        }
        public SecureWire Connect(IPAddress ip,string key,bool main,bool bulk,int port) {
            if(!main) return new SecureWire(Track(listener.AcceptTcpClient()),key,true,bulk);
            for(int retry=0;;retry++) {
                var socket=Track(new TcpClient(AddressFamily.InterNetwork));
                try {
                    if(!socket.ConnectAsync(ip,port).Wait(bulk?1500:5000))
                        throw new IOException("连接超时，请检查接收端 IP、监听状态和防火墙。");
                    break;
                } catch(Exception e) {
                    socket.Close();
                    if(!(e is IOException)&&!(e.GetBaseException() is SocketException)) throw;
                    if(!bulk||retry>=19) throw;
                    if(stop.Token.WaitHandle.WaitOne(250)) throw new OperationCanceledException();
                }
            }
            return new SecureWire(pending,key,false,bulk);
        }
        public void Handoff() { lock(gate) pending=null; Dispose(); }
        public void Dispose() {
            lock(gate) {
                stop.Cancel();
                if(listener!=null) listener.Stop();
                if(pending!=null) pending.Close();
            }
        }
    }

    readonly bool bulk;
    Attempt opening;
    public volatile SecureWire Current;
    readonly int port;
    internal int ListeningPort { get; private set; }
    public ConnectionSlot(bool bulk,int? port=null) { this.bulk=bulk; this.port=port??(bulk?24873:24872); }

    public void Open(IPAddress ip,string key,bool main,Action<Action> dispatch,
                     Action<SecureWire> connected,Action<string> failed) {
        Dispose();
        var attempt=opening=new Attempt();
        if(!main) ListeningPort=attempt.Listen(ip,port);
        Task.Run(()=> {
            try {
                SecureWire wire=attempt.Connect(ip,key,main,bulk,port);
                dispatch(()=> {
                    if(opening!=attempt) { wire.Dispose(); return; }
                    opening=null;
                    attempt.Handoff();
                    Current=wire;
                    wire.Ended=reason=>dispatch(()=> { if(Current==wire) failed(reason); });
                    try { connected(wire); }
                    catch(Exception e) { Diagnostic.Error("channel.init",e); failed(e.Message); }
                });
            } catch(Exception e) {
                dispatch(()=> {
                    if(opening!=attempt) return;
                    Diagnostic.Error(bulk?"data.connect":"input.connect",e);
                    failed(e.GetBaseException().Message);
                });
            }
        });
    }
    public void Dispose() {
        var attempt=opening; opening=null;
        if(attempt!=null) attempt.Dispose();
        var wire=Current; Current=null;
        if(wire!=null) wire.Dispose();
    }
}
}
