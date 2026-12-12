using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace LanBridge {
sealed class TransferPipe : IDisposable {
    public const long MaxBatch=10L*1024*1024*1024;
    public const int MaxItems=10000;
    readonly Action<byte[],CancellationToken> send; readonly CancellationTokenSource cancel=new CancellationTokenSource();
    readonly SemaphoreSlim sendLock=new SemaphoreSlim(1,1); readonly object gate=new object();
    readonly SharingPolicy policy;
    void RequireAllowed(byte type) {
        cancel.Token.ThrowIfCancellationRequested();
        if(policy!=null&&!policy.Allows(type)) throw new IOException("此类共享已关闭。");
    }
    readonly string inbox; readonly Action<byte,object> completed; readonly Action<string> progress;
    string stage,filePath,tempFile; Stream output; SHA256 digest; long remaining,total; int items; byte kind; bool batch;
    readonly HashSet<string> roots=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public TransferPipe(string inbox,Action<byte[],CancellationToken> send,Action<byte,object> completed,Action<string> progress,SharingPolicy policy=null) {
        this.policy=policy;
        this.inbox=Path.GetFullPath(inbox); this.send=send; this.completed=completed; this.progress=progress;
    }
    static byte[] Frame(byte op,Action<BinaryWriter> body) { using(var m=new MemoryStream()) using(var w=new BinaryWriter(m,Encoding.UTF8)) { w.Write(op); if(body!=null) body(w); return m.ToArray(); } }
    void Send(byte op,Action<BinaryWriter> body=null) { send(Frame(op,body),cancel.Token); }
    public void SendMemory(byte type,byte[] bytes) {
        RequireAllowed(type);
        if(type!=1&&type!=2) throw new IOException("无效剪贴板类型。");
        if(bytes.Length>(type==1?2*1024*1024:32*1024*1024)) throw new IOException("剪贴板内容过大（文本 2 MB、图片 32 MB）。");
        sendLock.Wait(cancel.Token); try { RequireAllowed(type); Send((byte)'Q',w=>w.Write(type)); using(var m=new MemoryStream(bytes)) SendStream("",m,type); Send((byte)'F'); } finally { sendLock.Release(); }
    }
    sealed class Item { public string Source,Relative; public bool Directory; public long Length; }
    public void SendFiles(string[] paths) {
        RequireAllowed(3);
        var plan=new List<Item>(); var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase); long bytes=0;
        foreach(string source in paths) {
            string full=Path.GetFullPath(source); if(String.Equals(full.TrimEnd(Path.DirectorySeparatorChar),Path.GetPathRoot(full).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase)) throw new IOException("请选择具体文件夹，不传输整个磁盘根目录。"); full=full.TrimEnd(Path.DirectorySeparatorChar); string name=Path.GetFileName(full);
            if(!names.Add(name)) throw new IOException("选择的文件包含重名项，请分开传输。");
            Plan(full,name,plan,ref bytes);
        }
        if(plan.Count==0) throw new IOException("没有可发送的文件。");
        sendLock.Wait(cancel.Token);
        try {
            RequireAllowed(3);
            Send((byte)'Q',w=>w.Write((byte)3));
            foreach(var item in plan) {
                RequireAllowed(3);
                if(item.Directory) Send((byte)'I',w=>w.Write(item.Relative));
                else { progress("发送："+item.Relative); using(var f=new FileStream(item.Source,FileMode.Open,FileAccess.Read,FileShare.Read)) { if(f.Length!=item.Length) throw new IOException("文件在传输前发生变化，请重试。"); SendStream(item.Relative,f,3); } }
            }
            Send((byte)'F'); progress("文件已发出，等待对方校验完成。");
        } finally { sendLock.Release(); }
    }
    void Plan(string source,string relative,List<Item> plan,ref long bytes) {
        RequireAllowed(3); SafePath(Path.GetTempPath(),relative);
        FileAttributes attr=File.GetAttributes(source); if((attr&FileAttributes.ReparsePoint)!=0) throw new IOException("不传输符号链接或联接点："+source);
        bool dir=(attr&FileAttributes.Directory)!=0; long len=dir?0:new FileInfo(source).Length;
        bytes=checked(bytes+len); if(bytes>MaxBatch||plan.Count>=MaxItems) throw new IOException("一次最多 10 GB / 10000 个文件和目录。");
        plan.Add(new Item { Source=source,Relative=relative,Directory=dir,Length=len });
        if(dir) foreach(string p in Directory.EnumerateFileSystemEntries(source)) Plan(p,relative+"/"+Path.GetFileName(p),plan,ref bytes);
    }
    void SendStream(string name,Stream stream,byte type) {
        long length=stream.Length; Send((byte)'H',w=> { w.Write(name); w.Write(length); });
        using(var sha=SHA256.Create()) {
            byte[] buffer=new byte[65536]; long sent=0,reported=0; int n;
            while((n=stream.Read(buffer,0,buffer.Length))>0) { RequireAllowed(type); if(sent+n>length) throw new IOException("源文件大小发生变化。"); sha.TransformBlock(buffer,0,n,null,0); int count=n; Send((byte)'D',w=>w.Write(buffer,0,count)); sent+=n; if(sent-reported>=1024*1024||sent==length) { reported=sent; progress("发送进度："+(length==0?100:sent*100/length)+"% · "+(String.IsNullOrEmpty(name)?"剪贴板":name)+"（入发送队列，完成以对方确认为准）"); } }
            if(sent!=length) throw new IOException("源文件大小发生变化。"); sha.TransformFinalBlock(new byte[0],0,0); Send((byte)'Z',w=>w.Write(sha.Hash));
        }
    }
    public static string SafePath(string root,string relative) {
        if(String.IsNullOrEmpty(relative)||relative.Length>2000||Path.IsPathRooted(relative)) throw new IOException("拒绝无效文件路径。");
        foreach(string segment in relative.Replace('\\','/').Split('/')) {
            if(segment.Length==0||segment=="."||segment==".."||segment.EndsWith(".")||segment.EndsWith(" ")||segment.IndexOfAny(Path.GetInvalidFileNameChars())>=0) throw new IOException("拒绝不安全文件路径。");
            string stem=segment.Split('.')[0].ToUpperInvariant();
            if(new[]{"CON","PRN","AUX","NUL","CONIN$","CONOUT$"}.Contains(stem)||(stem.Length==4&&(stem.StartsWith("COM")||stem.StartsWith("LPT"))&&stem[3]>='0'&&stem[3]<='9')) throw new IOException("拒绝设备名路径。");
        }
        string basePath=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        string full=Path.GetFullPath(Path.Combine(basePath,relative.Replace('/',Path.DirectorySeparatorChar)));
        if(!full.StartsWith(basePath,StringComparison.OrdinalIgnoreCase)) throw new IOException("拒绝越界文件路径。");
        NoReparse(Path.GetDirectoryName(full)); return full;
    }
    static void NoReparse(string path) { for(string p=path;!String.IsNullOrEmpty(p);p=Path.GetDirectoryName(p)) if(Directory.Exists(p)&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0) throw new IOException("接收路径不能经过符号链接或联接点。"); }
    public void Receive(byte[] b) {
        lock(gate) {
            cancel.Token.ThrowIfCancellationRequested();
            using(var m=new MemoryStream(b)) using(var r=new BinaryReader(m,Encoding.UTF8)) {
                byte op=r.ReadByte();
                if(op=='P') { if(b.Length!=1) throw new IOException("无效心跳。"); return; }
                if(op=='A') { if(b.Length!=1) throw new IOException("无效确认。"); progress("对方已校验并接收完成。"); return; }
                if(batch) RequireAllowed(kind);
                if(op=='Q') {
                    if(batch) throw new IOException("重复的传输开始。"); kind=r.ReadByte(); if(kind<1||kind>3) throw new IOException("无效内容类型。");
                    RequireAllowed(kind);
                    batch=true; items=0; total=0; roots.Clear();
                    if(kind==3) { NoReparse(inbox); Directory.CreateDirectory(inbox); stage=Path.Combine(inbox,".接收中-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(stage); }
                } else if(op=='H') {
                    if(!batch||output!=null||++items>MaxItems||(kind!=3&&items>1)) throw new IOException("无效文件头。");
                    string name=r.ReadString(); long length=r.ReadInt64(); long limit=kind==1?2*1024*1024:kind==2?32*1024*1024:MaxBatch;
                    if(length<0||length>limit||total>MaxBatch-length) throw new IOException("传输超过大小限制。"); total+=length; remaining=length;
                    if(kind==3) {
                        filePath=SafePath(stage,name); roots.Add(name.Replace('\\','/').Split('/')[0]);
                        Directory.CreateDirectory(Path.GetDirectoryName(filePath));
                        if(File.Exists(filePath)||Directory.Exists(filePath)) throw new IOException("重复文件路径。");
                        if(new DriveInfo(Path.GetPathRoot(stage)).AvailableFreeSpace<length+16*1024*1024) throw new IOException("接收磁盘剩余空间不足。");
                        tempFile=filePath+".partial-"+Guid.NewGuid().ToString("N"); output=new FileStream(tempFile,FileMode.CreateNew,FileAccess.Write,FileShare.None); progress("接收："+name);
                    } else { if(name!="") throw new IOException("无效剪贴板名称。"); output=new MemoryStream(); }
                    digest=SHA256.Create();
                } else if(op=='I') {
                    if(!batch||kind!=3||output!=null||++items>MaxItems) throw new IOException("无效目录。"); string name=r.ReadString(); string path=SafePath(stage,name);
                    if(Directory.Exists(path)||File.Exists(path)) throw new IOException("重复目录。"); Directory.CreateDirectory(path); roots.Add(name.Replace('\\','/').Split('/')[0]);
                } else if(op=='D') {
                    int count=(int)(m.Length-m.Position); if(output==null||count>65536||count<=0||count>remaining) throw new IOException("无效数据块。");
                    byte[] bytes=r.ReadBytes(count); output.Write(bytes,0,count); digest.TransformBlock(bytes,0,count,null,0); remaining-=count;
                } else if(op=='Z') {
                    if(output==null||remaining!=0) throw new IOException("文件不完整。"); byte[] expected=r.ReadBytes(32); if(expected.Length!=32) throw new IOException("缺少校验值。");
                    digest.TransformFinalBlock(new byte[0],0,0); if(!digest.Hash.SequenceEqual(expected)) throw new IOException("文件 SHA-256 校验失败。"); digest.Dispose(); digest=null;
                    if(kind==3) { output.Dispose(); output=null; File.Move(tempFile,filePath); tempFile=null; }
                    // Memory payload stays alive until the batch terminator arrives.
                } else if(op=='F') {
                    if(!batch||digest!=null||(kind==3?output!=null:output==null)||items==0) throw new IOException("传输未完成。");
                    if(kind==3) { string destination=Path.Combine(inbox,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)); RequireAllowed(kind); Directory.Move(stage,destination); stage=null; completed(kind,roots.Select(n=>SafePath(destination,n)).ToArray()); }
                    else { byte[] bytes=((MemoryStream)output).ToArray(); output.Dispose(); output=null; completed(kind,bytes); }
                    batch=false; Send((byte)'A');
                } else throw new IOException("未知传输消息。");
                if(m.Position!=m.Length) throw new IOException("消息包含多余数据。");
            }
        }
    }
    public void Dispose() {
        cancel.Cancel(); lock(gate) { if(output!=null) output.Dispose(); output=null; if(digest!=null) digest.Dispose(); digest=null;
            if(stage!=null) { string full=Path.GetFullPath(stage); string prefix=inbox.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar+".接收中-"; try { if(full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)&&Directory.Exists(full)) Directory.Delete(full,true); } catch(Exception err) { Diagnostic.Error("transfer.staging",err); } stage=null; }
        }
    }
}
}
