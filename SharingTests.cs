using System;
using System.IO;

namespace LanBridge {
static class SharingTests {
    static void Check(bool ok,string text) { if(!ok) throw new Exception("FAIL: "+text); Console.WriteLine("PASS: "+text); }
    public static void Run() {
        var master=new SharingPolicy(); var receiver=new SharingPolicy();
        Check(!receiver.Ready&&!receiver.Clipboard&&!receiver.Files,"receiver sharing remains off before controller policy arrives");
        foreach(bool clip in new[]{false,true}) foreach(bool files in new[]{false,true}) {
            receiver.Accept(master.Publish(clip,files),false);
            Check(receiver.Ready&&receiver.Clipboard==clip&&receiver.Files==files,"controller policy controls both sharing flags: "+clip+" / "+files);
        }
        bool denied=false; try { master.Accept(new byte[]{(byte)'S',0},true); } catch(IOException) { denied=true; }
        Check(denied&&master.Clipboard&&master.Files,"receiver cannot override controller policy");
        denied=false; try { receiver.Accept(new byte[]{(byte)'S',4},false); } catch(IOException) { denied=true; } Check(denied,"invalid sharing policy rejected");
        receiver.Reset(); Check(!receiver.Ready&&!receiver.Clipboard&&!receiver.Files,"disconnect clears stale receiver sharing policy");
        using(var form=new BridgeForm(false,true)) { form.TestSharingAuthority(); form.TestExplicitExit(); }
    }
}
sealed partial class BridgeForm {
    internal void TestSharingAuthority() {
        if(!testMode) throw new InvalidOperationException();
        role.SelectedIndex=0; syncClipboard.Checked=false; syncFiles.Checked=true;
        role.SelectedIndex=1;
        if(syncClipboard.Enabled||syncFiles.Enabled||syncClipboard.Checked||syncFiles.Checked) throw new Exception("receiver exposes local sharing switches");
        sharing.Accept(new byte[]{(byte)'S',1},false); ApplySharingDisplay();
        if(!syncClipboard.Checked||syncFiles.Checked||syncClipboard.Enabled||syncFiles.Enabled) throw new Exception("receiver display does not follow controller");
        role.SelectedIndex=0;
        if(syncClipboard.Checked||!syncFiles.Checked||!syncClipboard.Enabled||!syncFiles.Enabled) throw new Exception("controller preferences lost after receiver sync");
        Console.WriteLine("PASS: receiver sharing switches are read-only and controller preferences survive role changes");
    }
}
}
