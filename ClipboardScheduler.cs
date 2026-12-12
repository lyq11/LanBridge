using System;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LanBridge {
sealed class ClipboardCursor {
    uint sequence;
    public void Reset(uint baseline) { sequence=baseline; }
    public bool Changed(uint value) { return value!=sequence; }
}

sealed class ClipboardScheduler : IDisposable {
    readonly Func<SharingPolicy> getPolicy;
    SharingPolicy sharing { get { return getPolicy(); } }
    TransferPipe armed,pendingOwner;
    readonly Func<TransferPipe> current;
    readonly Action<TransferPipe,Action> RunTransfer;
    readonly Action<string> ReportClipboard;
    readonly StaWorker worker;
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    readonly ClipboardCursor cursor=new ClipboardCursor();
    Action pendingClipboard; int clipboardRetries,clipboardSending; string clipboardMessage;

    TransferPipe transfer { get { return current(); } }

    public ClipboardScheduler(Func<SharingPolicy> policy,Func<TransferPipe> getPipe,
                              Action<TransferPipe,Action> run,Action<string> report) {
        getPolicy=policy; current=getPipe; RunTransfer=run; ReportClipboard=report;
        worker=new StaWorker("LanBridge clipboard",tick:PollClipboard,
            failed:e=> { Diagnostic.Error("clipboard.worker",e); report("剪贴板处理失败："+e.Message); });
    }
    public void Receive(TransferPipe pipe,byte type,object value) {
        worker.Post(()=> {
            if(transfer!=pipe) return;
            try { pendingOwner=pipe; ReceiveAsset(type,value); }
            catch(Exception e) { Diagnostic.Error("clipboard.receive",e); ReportClipboard("接收内容无效："+e.Message); }
        });
    }
    public void Clear() { worker.Post(()=> { pendingClipboard=null; armed=null; pendingOwner=null; }); }
    public void Dispose() { worker.Dispose(); }
    void QueueClipboard(TransferPipe pipe,Action action) { Interlocked.Exchange(ref clipboardSending,1); Task.Run(()=> { try { RunTransfer(pipe,action); } finally { Interlocked.Exchange(ref clipboardSending,0); } }); }
    public void Reset(TransferPipe pipe) {
        uint baseline=GetClipboardSequenceNumber();
        worker.Post(()=> {
            if(transfer!=pipe) return;
            cursor.Reset(baseline);
            armed=sharing.Ready?pipe:null;
        });
    }
    void PollClipboard() {
        if(pendingOwner!=transfer) pendingClipboard=null;
        if(pendingClipboard!=null) {
            try { pendingClipboard(); cursor.Reset(GetClipboardSequenceNumber()); pendingClipboard=null; ReportClipboard(clipboardMessage); }
            catch(ExternalException ex) { if(++clipboardRetries>8) { Diagnostic.Error("clipboard.retry",ex); pendingClipboard=null; ReportClipboard("剪贴板被其他程序占用；文件仍保存在接收目录。"); } } catch(Exception e) { Diagnostic.Error("clipboard.apply",e); pendingClipboard=null; ReportClipboard("剪贴板应用失败："+e.Message); }
            return;
        }
        TransferPipe pipe=transfer;
        if(pipe==null||pipe!=armed||Volatile.Read(ref clipboardSending)!=0||(!sharing.Clipboard&&!sharing.Files)) return;
        uint sequence=GetClipboardSequenceNumber(); if(!cursor.Changed(sequence)) return;
        try {
            if(Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing")) { cursor.Reset(sequence); return; }
            if(sharing.Files&&Clipboard.ContainsFileDropList()) { var files=Clipboard.GetFileDropList().Cast<string>().ToArray(); cursor.Reset(sequence); QueueClipboard(pipe,()=> { if(sharing.Files) pipe.SendFiles(files); }); }
            else if(sharing.Clipboard&&Clipboard.ContainsImage()) {
                Image image=Clipboard.GetImage(); if(image==null) return; if((long)image.Width*image.Height>25000000) { image.Dispose(); cursor.Reset(sequence); ReportClipboard("图片超过 2500 万像素，未同步。"); return; }
                cursor.Reset(sequence); QueueClipboard(pipe,()=> { using(image) using(var m=new MemoryStream()) { if(!sharing.Clipboard) return; image.Save(m,ImageFormat.Png); pipe.SendMemory(2,m.ToArray()); } });
            } else if(sharing.Clipboard&&Clipboard.ContainsText(TextDataFormat.UnicodeText)) { byte[] text=Encoding.UTF8.GetBytes(Clipboard.GetText(TextDataFormat.UnicodeText)); cursor.Reset(sequence); QueueClipboard(pipe,()=> { if(sharing.Clipboard) pipe.SendMemory(1,text); }); }
            else cursor.Reset(sequence);
        } catch(ExternalException ex) { Diagnostic.Error("clipboard.busy",ex); } catch(Exception e) { Diagnostic.Error("clipboard.read",e); cursor.Reset(sequence); ReportClipboard("无法读取剪贴板："+e.Message); }
    }
    void ReceiveAsset(byte type,object value) {
        if(type==3) {
            if(!sharing.Files) return; string[] paths=(string[])value;
            clipboardMessage="文件接收完成，可在资源管理器粘贴；也可打开接收目录。";
            pendingClipboard=()=> { if(!sharing.Files) return; var list=new StringCollection(); list.AddRange(paths); Clipboard.SetFileDropList(list); };
        } else {
            if(!sharing.Clipboard) return; byte[] bytes=(byte[])value;
            if(type==1) { string text=new UTF8Encoding(false,true).GetString(bytes); clipboardMessage="文本剪贴板已同步。"; pendingClipboard=()=> { if(!sharing.Clipboard) return; if(text.Length==0) Clipboard.Clear(); else Clipboard.SetText(text,TextDataFormat.UnicodeText); }; }
            else {
                ValidatePng(bytes); clipboardMessage="图片剪贴板已同步。";
                pendingClipboard=()=> { if(!sharing.Clipboard) return; using(var m=new MemoryStream(bytes)) using(var image=Image.FromStream(m)) using(var bitmap=new Bitmap(image)) Clipboard.SetImage(bitmap); };
            }
        }
        clipboardRetries=0;
    }
    internal static void ValidatePng(byte[] b) {
        byte[] sig={137,80,78,71,13,10,26,10}; if(b.Length<33||!b.Take(8).SequenceEqual(sig)||Encoding.ASCII.GetString(b,12,4)!="IHDR") throw new IOException("无效 PNG 图片。");
        long width=((long)b[16]<<24)|((long)b[17]<<16)|((long)b[18]<<8)|b[19]; long height=((long)b[20]<<24)|((long)b[21]<<16)|((long)b[22]<<8)|b[23];
        if(width<1||height<1||width*height>25000000) throw new IOException("图片像素超过限制。");
    }
}
}
