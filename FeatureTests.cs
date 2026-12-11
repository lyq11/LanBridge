using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LanBridge {
static class FeatureTests {
    static void Check(bool condition,string text) { if(!condition) throw new Exception("FAIL: "+text); Console.WriteLine("PASS: "+text); }
    static byte[] Message(char op,Action<BinaryWriter> body=null) { using(var m=new MemoryStream()) using(var w=new BinaryWriter(m)) { w.Write((byte)op); if(body!=null) body(w); return m.ToArray(); } }
    public static void Run() {
        string root=Path.Combine(Path.GetTempPath(),"LanBridgeTest-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try { TestPaths(root); TestTransfer(root); TestAbort(root); TestProtection(); TestBulkNetwork(); TestPng(); GovernorTests.Run(); WorkerTests.Run(); SharingTests.Run(); LifecycleTests.Run(); ReceiverThreadTests.Run(); }
        finally { string full=Path.GetFullPath(root); if(full.StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(full).StartsWith("LanBridgeTest-")) Directory.Delete(full,true); }
    }
    static void TestPaths(string root) {
        foreach(string path in new[]{"../escape","/absolute","C:\\outside","file:stream","folder/../../escape","NUL.txt","COM1","trailing. ","x//y"}) {
            bool denied=false; try { TransferPipe.SafePath(root,path); } catch(IOException) { denied=true; } Check(denied,"reject unsafe path: "+path);
        }
        Check(TransferPipe.SafePath(root,"文件夹/测试.txt").StartsWith(root),"allow nested Unicode path");
    }
    static void TestTransfer(string root) {
        string source=Path.Combine(root,"source"),inbox=Path.Combine(root,"inbox"); Directory.CreateDirectory(source); Directory.CreateDirectory(Path.Combine(source,"空目录"));
        byte[] bytes=new byte[180123]; using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(bytes); File.WriteAllBytes(Path.Combine(source,"测试.bin"),bytes); File.WriteAllText(Path.Combine(source,"文本.txt"),"跨屏文件校验");
        TransferPipe sender=null,receiver=null; byte receivedType=0; object result=null; bool acknowledged=false;
        receiver=new TransferPipe(inbox,(b,t)=> { if(b[0]=='A') acknowledged=true; },(type,value)=> { receivedType=type; result=value; },s=>{});
        sender=new TransferPipe(Path.Combine(root,"unused"),(b,t)=>receiver.Receive(b),(t,v)=>{},s=>{});
        try {
            bool denied=false; try { sender.SendFiles(new[]{Path.GetPathRoot(root)}); } catch(IOException) { denied=true; } Check(denied,"reject entire drive selection without changing source scope");
            byte[] text=Encoding.UTF8.GetBytes("双向剪贴板 🖱️"); sender.SendMemory(1,text); Check(receivedType==1&&((byte[])result).SequenceEqual(text),"Unicode clipboard payload and SHA-256");
            Check(acknowledged,"receiver completion acknowledgement");
            sender.SendMemory(2,new byte[]{1,2,3}); Check(receivedType==2&&((byte[])result).Length==3,"image binary transfer framing");
            sender.SendFiles(new[]{source}); string destination=((string[])result)[0];
            Check(receivedType==3&&File.ReadAllBytes(Path.Combine(destination,"测试.bin")).SequenceEqual(bytes),"multi-chunk binary file integrity");
            Check(Directory.Exists(Path.Combine(destination,"空目录")),"preserve empty directories");
            Check(File.ReadAllText(Path.Combine(destination,"文本.txt"))=="跨屏文件校验","Unicode filenames and file contents");
            sender.SendFiles(new[]{Path.Combine(source,"测试.bin"),Path.Combine(source,"文本.txt")}); Check(((string[])result).Length==2,"multiple file clipboard roots");
            sender.SendFiles(new[]{Path.Combine(source,"文本.txt")}); Check(File.Exists(((string[])result)[0]),"repeat transfer does not overwrite previous batch");
        } finally { sender.Dispose(); receiver.Dispose(); }
    }
    static void TestAbort(string root) {
        string inbox=Path.Combine(root,"abort"); var pipe=new TransferPipe(inbox,(b,t)=>{},(t,v)=>{},s=>{});
        pipe.Receive(Message('Q',w=>w.Write((byte)3))); pipe.Receive(Message('H',w=> { w.Write("partial.bin"); w.Write(20L); })); pipe.Receive(Message('D',w=>w.Write(new byte[]{1,2,3})));
        bool denied=false; try { pipe.Receive(Message('F')); } catch(IOException) { denied=true; } Check(denied,"reject truncated file batch"); pipe.Dispose();
        Check(!Directory.EnumerateFileSystemEntries(inbox).Any(),"remove partial files on disconnect");
        pipe=new TransferPipe(inbox,(b,t)=>{},(t,v)=>{},s=>{}); try {
            pipe.Receive(Message('Q',w=>w.Write((byte)3))); pipe.Receive(Message('H',w=> { w.Write("bad.bin"); w.Write(1L); })); pipe.Receive(Message('D',w=>w.Write((byte)42)));
            denied=false; try { pipe.Receive(Message('Z',w=>w.Write(new byte[32]))); } catch(IOException) { denied=true; } Check(denied,"reject wrong file SHA-256");
        } finally { pipe.Dispose(); }
        Check(!Directory.EnumerateFileSystemEntries(inbox).Any(),"do not publish corrupt files");
    }
    static void TestProtection() {
        string key=SecureWire.NewKey(); var options=new Options(); options.Protect(key);
        Check(options.ProtectedKey!=key&&options.Key==key,"DPAPI current-user pairing key round trip");
        using(var m=new MemoryStream()) { new System.Xml.Serialization.XmlSerializer(typeof(Options)).Serialize(m,options); Check(!Encoding.UTF8.GetString(m.ToArray()).Contains(key),"settings XML does not contain plaintext pairing key"); }
    }
    static void TestBulkNetwork() {
        var listener=new TcpListener(IPAddress.Loopback,0); listener.Start(); int port=((IPEndPoint)listener.LocalEndpoint).Port;
        string key=SecureWire.NewKey(); byte[] payload=new byte[65537]; payload[0]=68; payload[65536]=17;
        SecureWire server=null,client=null; var got=new ManualResetEventSlim(); var echoed=new ManualResetEventSlim();
        var worker=Task.Run(()=> { TcpClient accepted=listener.AcceptTcpClient(); try { server=new SecureWire(accepted,key,true,true); server.Message=b=> { if(b.SequenceEqual(payload)) { got.Set(); server.Send(new byte[]{65}); } }; server.Start(); } catch { accepted.Close(); throw; } });
        try {
            var tcp=new TcpClient(); tcp.Connect(IPAddress.Loopback,port); client=new SecureWire(tcp,key,false,true); client.Message=b=> { if(b.SequenceEqual(new byte[]{65})) echoed.Set(); }; client.Start(); client.SendBulk(payload,CancellationToken.None);
            Check(got.Wait(3000)&&echoed.Wait(3000),"bidirectional encrypted 64 KB data channel"); Check(worker.Wait(3000)&&server.Binding==client.Binding,"matching session-bound data keys");
        } finally { if(client!=null) client.Dispose(); if(server!=null) server.Dispose(); listener.Stop(); }
    }
    static void TestPng() {
        bool rejected=false; try { BridgeForm.ValidatePng(new byte[40]); } catch(IOException) { rejected=true; } Check(rejected,"reject malformed clipboard image");
        using(var bitmap=new System.Drawing.Bitmap(2,2)) using(var m=new MemoryStream()) { bitmap.Save(m,System.Drawing.Imaging.ImageFormat.Png); BridgeForm.ValidatePng(m.ToArray()); Check(true,"accept PNG clipboard image"); }
    }
}
}
