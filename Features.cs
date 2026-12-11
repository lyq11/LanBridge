using System;
using System.Collections.Specialized;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Serialization;
using Microsoft.Win32;

namespace LanBridge {
public sealed class Options {
    public int Role,Side; public string Target="",Listen="",ProtectedKey="";
    public bool Clipboard=true,Files=true,Automatic=true;
    public decimal TransferMiB=2;
    public static string Folder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LanBridge"); } }
    public static string Location { get { return Path.Combine(Folder,"settings.xml"); } }
    public string Key { get { if(String.IsNullOrEmpty(ProtectedKey)) return ""; return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(ProtectedKey),null,DataProtectionScope.CurrentUser)); } }
    public void Protect(string value) { ProtectedKey=String.IsNullOrEmpty(value)?"":Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value),null,DataProtectionScope.CurrentUser)); }
    public static Options Load() { if(!File.Exists(Location)) return new Options(); using(var f=File.OpenRead(Location)) using(var reader=System.Xml.XmlReader.Create(f,new System.Xml.XmlReaderSettings { DtdProcessing=System.Xml.DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=65536 })) return (Options)new XmlSerializer(typeof(Options)).Deserialize(reader); }
    public void Save() { Directory.CreateDirectory(Folder); string temp=Location+"."+Guid.NewGuid().ToString("N")+".tmp"; try { using(var f=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) new XmlSerializer(typeof(Options)).Serialize(f,this); if(File.Exists(Location)) File.Replace(temp,Location,null); else File.Move(temp,Location); } finally { if(File.Exists(temp)) File.Delete(temp); } }
}

sealed partial class BridgeForm {
    readonly CheckBox syncClipboard=new FluentSwitch(),syncFiles=new FluentSwitch(),automatic=new FluentSwitch(),startup=new FluentSwitch();
    readonly Label transferStatus=new Label(); readonly Button sendFiles=new FluentButton(),sendFolder=new FluentButton(),openInbox=new FluentButton(),save=new FluentButton();
    readonly Button install=new FluentButton(),uninstall=new FluentButton();
    NotifyIcon tray; bool exiting,loading; long retryAt; uint clipboardSequence;
    SecureWire dataWire; TcpListener dataListener; TcpClient dataPending; CancellationTokenSource dataCancel;
    volatile TransferPipe transfer; string inbox;
    Action pendingClipboard; int clipboardRetries,clipboardSending; string clipboardMessage;
    readonly SharingPolicy sharing=new SharingPolicy();
    bool applyingSharing; bool ownClipboard=true,ownFiles=true;
    readonly NumericUpDown transferLimit=new NumericUpDown { Minimum=.125M,Maximum=20,DecimalPlaces=3,Increment=.125M,Value=2 };
    readonly Button pauseTransfer=new FluentButton(),cancelTransfer=new FluentButton();
    IPAddress dataAddress; string dataBinding; bool dataMain,dataConnectedOnce; long dataRetryAt; int dataAttempt;
    decimal ownTransferMiB=2;
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();

    void InitializeFeatures(bool background) {
        loading=true;
        syncClipboard.Text="共享文本 / 图片剪贴板"; FeatureControl(syncClipboard,24,437,275);
        syncFiles.Text="共享复制的文件 / 文件夹"; FeatureControl(syncFiles,320,437,300);
        automatic.Text="启动自动连接 / 断线重连"; FeatureControl(automatic,24,471,275);
        startup.Text="登录 Windows 后自动启动"; FeatureControl(startup,320,471,300);
        sendFiles.Text="发送文件…"; FeatureControl(sendFiles,24,512,136);
        sendFolder.Text="发送文件夹…"; FeatureControl(sendFolder,170,512,136);
        openInbox.Text="打开接收目录"; FeatureControl(openInbox,316,512,146);
        save.Text="保存配置"; FeatureControl(save,472,512,140);
        transferStatus.Location=new Point(24,559); transferStatus.Size=new Size(600,65); Controls.Add(transferStatus);
        install.Text="安装 / 更新服务…"; FeatureControl(install,24,637,290);
        uninstall.Text="卸载服务…"; FeatureControl(uninstall,324,637,288);
        install.Click+=(s,e)=>LaunchServiceScript("安装常驻服务.ps1"); uninstall.Click+=(s,e)=>LaunchServiceScript("卸载常驻服务.ps1");
        inbox=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"邻屏接收");
        try {
            Options o=testMode?new Options { Automatic=false }:Options.Load(); role.SelectedIndex=o.Role==1?1:0; side.SelectedIndex=o.Side==1?1:0;
            target.Text=o.Target; if(addresses.Items.Contains(o.Listen)) addresses.SelectedItem=o.Listen;
            secret.Text=o.Key; syncClipboard.Checked=o.Clipboard; syncFiles.Checked=o.Files; automatic.Checked=o.Automatic;
            transferLimit.Value=Math.Max(.125M,Math.Min(20,o.TransferMiB)); governor.SetLimit((int)(transferLimit.Value*1024*1024));
            ownTransferMiB=transferLimit.Value;
        } catch(Exception e) { syncClipboard.Checked=syncFiles.Checked=automatic.Checked=true; transferStatus.Text="旧配置读取失败，请重新填写："+e.Message; }
        using(var k=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) startup.Checked=k!=null&&k.GetValue("LanBridge")!=null;
        save.Click+=(s,e)=> { try { SaveOptions(); transferStatus.Text="配置已保存；口令由当前 Windows 用户加密。"; } catch(Exception ex) { transferStatus.Text="保存失败："+ex.Message; } };
        startup.CheckedChanged+=(s,e)=> {
            if(loading) return;
            try { using(var k=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) { if(startup.Checked) k.SetValue("LanBridge","\""+Application.ExecutablePath+"\" --background"); else k.DeleteValue("LanBridge",false); } transferStatus.Text=startup.Checked?"已启用登录自启，请保持程序文件路径不变。":"已关闭当前用户的登录自启。"; }
            catch(Exception ex) { loading=true; startup.Checked=!startup.Checked; loading=false; transferStatus.Text="自启设置失败："+ex.Message; }
        };
        sendFiles.Click+=(s,e)=> { if(!CanTransfer()) return; using(var d=new OpenFileDialog { Multiselect=true,Title="选择要发送的文件" }) if(d.ShowDialog(this)==DialogResult.OK) QueueFiles(d.FileNames); };
        sendFolder.Click+=(s,e)=> { if(!CanTransfer()) return; using(var d=new FolderBrowserDialog { Description="选择要发送的文件夹" }) if(d.ShowDialog(this)==DialogResult.OK) QueueFiles(new[]{d.SelectedPath}); };
        openInbox.Click+=(s,e)=> { try { Directory.CreateDirectory(inbox); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(inbox) { UseShellExecute=true }); } catch(Exception ex) { transferStatus.Text=ex.Message; } };
        tray=new NotifyIcon { Icon=SystemIcons.Application,Text="邻屏 2 · 局域网共享",Visible=true };
        var menu=new ContextMenuStrip(); menu.Items.Add("打开邻屏",null,(s,e)=>RestoreWindow());
        menu.Items.Add("停止连接 / 释放控制",null,(s,e)=>StopSession("已手动停止。"));
        menu.Items.Add("打开接收目录",null,(s,e)=>openInbox.PerformClick()); menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("退出邻屏",null,(s,e)=> { exiting=true; Close(); }); tray.ContextMenuStrip=menu; tray.DoubleClick+=(s,e)=>RestoreWindow();
        Resize+=(s,e)=> { if(WindowState==FormWindowState.Minimized) HideToTray("minimize"); };
        Shown+=(s,e)=> { if(testMode) return; ResetClipboardSequence(); if(background) BeginInvoke(new Action(()=>HideToTray("background"))); if(automatic.Checked&&!String.IsNullOrEmpty(secret.Text)) BeginInvoke(new Action(StartSession)); };
        ownClipboard=syncClipboard.Checked; ownFiles=syncFiles.Checked;
        syncClipboard.CheckedChanged+=(s,e)=>SharingChanged(); syncFiles.CheckedChanged+=(s,e)=>SharingChanged();
        transferLimit.ValueChanged+=(s,e)=> { if(!loading&&!applyingSharing&&role.SelectedIndex==0) PublishTransferSettings(); };
        pauseTransfer.Text="暂停传输"; pauseTransfer.Click+=(s,e)=> { if(role.SelectedIndex!=0) return; governor.Paused=!governor.Paused; pauseTransfer.Text=governor.Paused?"继续传输":"暂停传输"; PublishTransferSettings(); };
        cancelTransfer.Text="取消当前传输"; cancelTransfer.Click+=(s,e)=> { if(wire!=null) DataFault("已取消当前传输，输入连接保持，5 秒后恢复文件通道。"); };
        loading=false;
    }
    void FeatureControl(Control c,int x,int y,int width) { c.Location=new Point(x,y); c.Size=new Size(width,30); Controls.Add(c); }
    void RestoreWindow() { Show(); WindowState=FormWindowState.Normal; Activate(); Diagnostic.Write("restore role="+(controller?"controller":"receiver")); }
    void HideToTray(string reason) {
        if(exiting) return;
        tray.Visible=true; Hide();
        Diagnostic.Write("hide-to-tray role="+(controller?"controller":"receiver")+" via="+reason+" connected="+(wire!=null));
    }
    protected override void WndProc(ref Message m) {
        // Intercept the title-bar X, Alt+F4, taskbar Close, and WM_CLOSE before
        // WinForms starts closing the main form. Only explicit Exit can destroy it.
        if(!exiting&&tray!=null&&(m.Msg==0x10||(m.Msg==0x112&&(m.WParam.ToInt64()&0xfff0)==0xf060))) {
            HideToTray(m.Msg==0x10?"WM_CLOSE":"SC_CLOSE"); m.Result=IntPtr.Zero; return;
        }
        base.WndProc(ref m);
    }
    protected override void OnFormClosing(FormClosingEventArgs e) {
        bool systemExit=e.CloseReason==CloseReason.WindowsShutDown||e.CloseReason==CloseReason.TaskManagerClosing;
        if(!exiting&&!systemExit) { e.Cancel=true; HideToTray("FormClosing-"+e.CloseReason); return; }
        base.OnFormClosing(e); if(e.Cancel) return;
        exiting=true; retryAt=0; Diagnostic.Write("exit reason="+e.CloseReason);
        try { SaveOptions(); } catch {} StopSession("已退出。"); heartbeat.Stop();
        if(networkHeartbeat!=null) { networkHeartbeat.Dispose(); networkHeartbeat=null; }
        if(clipboardWorker!=null) { clipboardWorker.Dispose(); clipboardWorker=null; }
        if(tray!=null) { tray.Visible=false; tray.Dispose(); }
    }
    void LaunchServiceScript(string name) {
        string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,name);
        if(!File.Exists(path)) { transferStatus.Text="请从完整解压包运行服务安装或卸载脚本。"; return; }
        try {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
                FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),@"WindowsPowerShell\v1.0\powershell.exe"),
                Arguments="-NoProfile -ExecutionPolicy Bypass -NoExit -File \""+path+"\"",UseShellExecute=true,Verb="runas"
            });
            transferStatus.Text="已请求管理员权限，请在弹出的窗口查看服务操作结果。";
        } catch(Exception e) { transferStatus.Text="服务操作未启动："+e.Message; }
    }
    void SaveOptions() {
        if(testMode) return;
        var o=new Options { Role=role.SelectedIndex,Side=side.SelectedIndex,Target=target.Text.Trim(),Listen=addresses.Text,Clipboard=ownClipboard,Files=ownFiles,Automatic=automatic.Checked };
        o.TransferMiB=ownTransferMiB;
        o.Protect(secret.Text.Trim()); o.Save();
    }
    void RetryConnection() { if(!exiting&&!running&&retryAt!=0&&DateTime.UtcNow.Ticks>=retryAt) { retryAt=0; if(automatic.Checked) StartSession(); } }
    bool CanTransfer() { if(transfer!=null&&sharing.Files) return true; transferStatus.Text=sharing.Files?"请先连接，等待文件通道就绪。":"文件共享由主控端设置，请在主控端开启。"; return false; }
    void QueueFiles(string[] paths) { TransferPipe pipe=transfer; if(pipe==null||!sharing.Files) return; Task.Run(()=>RunTransfer(pipe,()=> { if(sharing.Files) pipe.SendFiles(paths); })); }
    void QueueClipboard(TransferPipe pipe,Action action) { Interlocked.Exchange(ref clipboardSending,1); Task.Run(()=> { try { RunTransfer(pipe,action); } finally { Interlocked.Exchange(ref clipboardSending,0); } }); }
    void RunTransfer(TransferPipe pipe,Action action) {
        try { action(); } catch(OperationCanceledException) {} catch(Exception e) { UI(()=> { if(transfer==pipe) DataFault("传输失败："+e.Message); }); }
    }
    void RegisterPending(TcpClient tcp,int epoch,bool bulk) { lock(networkGate) { if(!running||epoch!=generation) { tcp.Close(); throw new OperationCanceledException(); } if(bulk) dataPending=tcp; else pending=tcp; } }
    void StartDataChannel(IPAddress ip,string key,int epoch,bool main) {
        dataAddress=ip; dataBinding=key; dataMain=main; dataRetryAt=0; int attempt=++dataAttempt;
        var cancellation=new CancellationTokenSource(); dataCancel=cancellation;
        try { if(!main) { dataListener=new TcpListener(ip,24873); dataListener.Start(1); } } catch(Exception e) { DataFault("文件通道监听失败："+e.Message); return; }
        TcpListener listen=dataListener;
        Task.Run(()=> {
            TcpClient tcp=null; SecureWire channel=null;
            try {
                if(main) {
                    for(int retry=0;retry<20;retry++) {
                        cancellation.Token.ThrowIfCancellationRequested(); tcp=new TcpClient(AddressFamily.InterNetwork); RegisterPending(tcp,epoch,true);
                        try { var task=tcp.ConnectAsync(ip,24873); if(!task.Wait(1500)) throw new IOException("文件端口连接超时。"); break; }
                        catch { tcp.Close(); tcp=null; if(retry==19) throw; cancellation.Token.WaitHandle.WaitOne(250); }
                    }
                } else tcp=listen.AcceptTcpClient();
                cancellation.Token.ThrowIfCancellationRequested(); RegisterPending(tcp,epoch,true); channel=new SecureWire(tcp,key,!main,true); SecureWire ready=channel;
                UI(()=> {
                    if(epoch!=generation||!running||attempt!=dataAttempt) { ready.Dispose(); return; }
                    ready.Governor=governor;
                    dataWire=ready; dataPending=null; if(dataListener!=null) { dataListener.Stop(); dataListener=null; }
                    TransferPipe pipe=null;
                    pipe=new TransferPipe(inbox,(b,t)=>ready.SendBulk(b,t),(type,value)=> { StaWorker worker=clipboardWorker; if(worker!=null) worker.Post(()=> { if(transfer==pipe) { try { ReceiveAsset(type,value); } catch(Exception ex) { ReportClipboard("接收内容无效："+ex.Message); } } }); },message=>UI(()=> { if(transfer==pipe) transferStatus.Text=message; }));
                    transfer=pipe;
                    ready.Message=b=> {
                        if(b.Length>0&&b[0]=='V') { AcceptTransferSettings(b,main); return; }
                        if(b.Length>0&&b[0]=='S') {
                            sharing.Accept(b,main);
                            UI(()=> { if(dataWire==ready) { ApplySharingDisplay(); ResetClipboardSequence(); } });
                            return;
                        }
                        pipe.Receive(b);
                    };
                    ready.Ended=message=>UI(()=> { if(dataWire==ready) DataFault("文件通道断开："+message); });
                    sharing.Reset(); if(main) ready.Send(sharing.Publish(ownClipboard,ownFiles));
                    if(main) PublishTransferSettings();
                    ready.Start(); ApplySharingDisplay(); ResetClipboardSequence(); transferStatus.Text="剪贴板 / 文件通道已就绪，接收目录："+inbox;
                    // Send the current clipboard once so pre-connection copies can be pasted remotely.
                    if(!dataConnectedOnce) ResetClipboardSequence(true); dataConnectedOnce=true;
                });
            } catch(Exception e) { if(channel!=null) channel.Dispose(); else if(tcp!=null) tcp.Close(); UI(()=> { if(epoch==generation&&attempt==dataAttempt) DataFault("文件通道失败："+e.GetBaseException().Message); }); }
        });
    }
    void SharingChanged() {
        if(loading||applyingSharing||role.SelectedIndex!=0) return;
        ownClipboard=syncClipboard.Checked; ownFiles=syncFiles.Checked;
        if(dataWire!=null) dataWire.Send(sharing.Publish(ownClipboard,ownFiles));
        if(!ownClipboard&&!ownFiles&&clipboardWorker!=null) clipboardWorker.Post(()=>pendingClipboard=null);
        ResetClipboardSequence();
    }
    void PublishTransferSettings() {
        ownTransferMiB=transferLimit.Value; governor.SetLimit((int)(ownTransferMiB*1024*1024));
        byte[] packet=new byte[6]; packet[0]=(byte)'V'; Buffer.BlockCopy(BitConverter.GetBytes(governor.Limit),0,packet,1,4); packet[5]=(byte)(governor.Paused?1:0);
        SecureWire data=dataWire; if(data!=null) data.Send(packet);
    }
    void AcceptTransferSettings(byte[] b,bool main) {
        if(main||b.Length!=6||b[5]>1) throw new IOException("无效主控传输设置。");
        int rate=BitConverter.ToInt32(b,1); governor.SetLimit(rate); governor.Paused=b[5]!=0;
        UI(()=> { if(dataWire==null) return; applyingSharing=true; try { transferLimit.Value=(decimal)rate/(1024*1024); pauseTransfer.Text=governor.Paused?"继续传输":"暂停传输"; } finally { applyingSharing=false; } });
    }
    void DataFault(string reason) {
        StopDataChannel(); ApplySharingDisplay(); transferStatus.Text=reason+"（鼠标键盘连接保持）";
        if(wire!=null&&running) dataRetryAt=DateTime.UtcNow.Ticks+TimeSpan.FromSeconds(5).Ticks;
    }
    void RetryDataChannel() {
        if(dataRetryAt!=0&&DateTime.UtcNow.Ticks>=dataRetryAt&&wire!=null&&running) { dataRetryAt=0; StartDataChannel(dataAddress,dataBinding,generation,dataMain); }
    }
    void ApplySharingDisplay() {
        bool main=role.SelectedIndex==0;
        applyingSharing=true;
        try { syncClipboard.Enabled=syncFiles.Enabled=main; syncClipboard.Checked=main?ownClipboard:sharing.Clipboard; syncFiles.Checked=main?ownFiles:sharing.Files; }
        finally { applyingSharing=false; }
        transferLimit.Enabled=pauseTransfer.Enabled=main;
        if(main&&transferLimit.Value!=ownTransferMiB) { applyingSharing=true; try { transferLimit.Value=ownTransferMiB; } finally { applyingSharing=false; } governor.SetLimit((int)(ownTransferMiB*1024*1024)); }
        if(sharingNote!=null) sharingNote.Text=main?"这些设置同时应用于两台电脑，修改后立即生效。":sharing.Ready?"由主控端统一设置；这里显示当前生效状态。":"由主控端统一设置，连接后自动同步。";
    }
    void StopDataChannel() {
        ++dataAttempt; dataRetryAt=0;
        sharing.Reset();
        if(dataCancel!=null) { dataCancel.Cancel(); dataCancel=null; }
        if(dataListener!=null) { dataListener.Stop(); dataListener=null; }
        lock(networkGate) { if(dataPending!=null) { dataPending.Close(); dataPending=null; } }
        SecureWire old=dataWire; dataWire=null; if(old!=null) old.Dispose();
        TransferPipe pipe=transfer; transfer=null; if(pipe!=null) Task.Run(()=>pipe.Dispose());
        if(clipboardWorker!=null) clipboardWorker.Post(()=>pendingClipboard=null);
    }
    void ReportClipboard(string message) { UI(()=>transferStatus.Text=message); }
    void ResetClipboardSequence(bool force=false) { StaWorker worker=clipboardWorker; if(worker!=null) worker.Post(()=> { clipboardSequence=GetClipboardSequenceNumber(); if(force) clipboardSequence=unchecked(clipboardSequence-1); }); }
    void PollClipboard() {
        if(pendingClipboard!=null) {
            try { pendingClipboard(); clipboardSequence=GetClipboardSequenceNumber(); pendingClipboard=null; ReportClipboard(clipboardMessage); }
            catch(ExternalException) { if(++clipboardRetries>8) { pendingClipboard=null; ReportClipboard("剪贴板被其他程序占用；文件仍保存在接收目录。"); } } catch(Exception e) { pendingClipboard=null; ReportClipboard("剪贴板应用失败："+e.Message); }
            return;
        }
        if(transfer==null||Volatile.Read(ref clipboardSending)!=0||(!sharing.Clipboard&&!sharing.Files)) return;
        uint sequence=GetClipboardSequenceNumber(); if(sequence==clipboardSequence) return;
        try {
            if(Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing")) { clipboardSequence=sequence; return; }
            TransferPipe pipe=transfer;
            if(sharing.Files&&Clipboard.ContainsFileDropList()) { var files=Clipboard.GetFileDropList().Cast<string>().ToArray(); clipboardSequence=sequence; QueueClipboard(pipe,()=> { if(sharing.Files) pipe.SendFiles(files); }); }
            else if(sharing.Clipboard&&Clipboard.ContainsImage()) {
                Image image=Clipboard.GetImage(); if(image==null) return; if((long)image.Width*image.Height>25000000) { image.Dispose(); clipboardSequence=sequence; ReportClipboard("图片超过 2500 万像素，未同步。"); return; }
                clipboardSequence=sequence; QueueClipboard(pipe,()=> { using(image) using(var m=new MemoryStream()) { if(!sharing.Clipboard) return; image.Save(m,ImageFormat.Png); pipe.SendMemory(2,m.ToArray()); } });
            } else if(sharing.Clipboard&&Clipboard.ContainsText(TextDataFormat.UnicodeText)) { byte[] text=Encoding.UTF8.GetBytes(Clipboard.GetText(TextDataFormat.UnicodeText)); clipboardSequence=sequence; QueueClipboard(pipe,()=> { if(sharing.Clipboard) pipe.SendMemory(1,text); }); }
            else clipboardSequence=sequence;
        } catch(ExternalException) {} catch(Exception e) { clipboardSequence=sequence; ReportClipboard("无法读取剪贴板："+e.Message); }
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
