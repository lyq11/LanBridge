using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Windows.Forms;

namespace LanBridge {
// Independent STA/message loop. Clipboard/OLE calls may block this thread without
// blocking the hook loop, receiver injection, network heartbeat, or the UI.
sealed class StaWorker : IDisposable {
    readonly ConcurrentQueue<Action> work=new ConcurrentQueue<Action>(); readonly Thread thread;
    readonly Action tick,initialize,cleanup; readonly Action<Exception> failed;
    readonly ManualResetEventSlim ready=new ManualResetEventSlim();
    Control dispatcher; ApplicationContext context; volatile bool stopped; Exception startupError; int scheduled;
    public int ThreadId { get; private set; }
    public StaWorker(string name,Action initialize=null,Action cleanup=null,Action tick=null,Action<Exception> failed=null) {
        this.initialize=initialize; this.cleanup=cleanup; this.tick=tick; this.failed=failed;
        thread=new Thread(Run) { IsBackground=true,Name=name }; thread.SetApartmentState(ApartmentState.STA); thread.Start();
        if(!ready.Wait(5000)) { Dispose(); throw new TimeoutException(name+" 启动超时。"); }
        if(startupError!=null) throw new InvalidOperationException(name+" 启动失败。",startupError);
    }
    void Run() {
        System.Windows.Forms.Timer timer=null;
        try {
            ThreadId=Thread.CurrentThread.ManagedThreadId; dispatcher=new Control(); var handle=dispatcher.Handle; context=new ApplicationContext();
            if(initialize!=null) initialize();
            if(tick!=null) { timer=new System.Windows.Forms.Timer { Interval=500 }; timer.Tick+=(s,e)=>Execute(tick); timer.Start(); }
            ready.Set(); if(!stopped) Application.Run(context);
        } catch(Exception e) { startupError=e; ready.Set(); if(failed!=null) failed(e); else Diagnostic.Error("sta.worker",e); }
        finally { stopped=true; if(timer!=null) timer.Dispose(); try { if(cleanup!=null) cleanup(); } finally { if(dispatcher!=null) dispatcher.Dispose(); } }
    }
    void Execute(Action action) { if(stopped) return; try { action(); } catch(Exception e) { if(failed!=null) failed(e); else Diagnostic.Error("sta.worker",e); } }
    public void Post(Action action) {
        if(stopped) return; work.Enqueue(action);
        if(Interlocked.Exchange(ref scheduled,1)==0) try { dispatcher.BeginInvoke(new Action(Drain)); } catch(InvalidOperationException e) { Diagnostic.Error("sta.post",e); Interlocked.Exchange(ref scheduled,0); }
    }
    void Drain() {
        // Yield to Windows messages after a bounded number of callbacks.
        Action action; int count=0; while(count++<32&&work.TryDequeue(out action)) Execute(action);
        Interlocked.Exchange(ref scheduled,0); if(!work.IsEmpty) Post(()=>{});
    }
    public void Dispose() { if(stopped) return; stopped=true; try { dispatcher.BeginInvoke(new Action(()=>context.ExitThread())); } catch(InvalidOperationException err) { Diagnostic.Error("sta.exit",err); } }
    internal bool Join(int timeout) { return thread.Join(timeout); }
}
sealed class HookWorker : IDisposable {
    readonly StaWorker loop; IntPtr keyboard,mouse;
    // Keep delegates rooted for the complete lifetime of both installed hooks.
    readonly Native.Hook keyboardCallback,mouseCallback;
    public HookWorker(bool controller,Native.Hook keyboardCallback,Native.Hook mouseCallback,Action initialize=null) {
        this.keyboardCallback=keyboardCallback; this.mouseCallback=mouseCallback;
        loop=new StaWorker("LanBridge input hooks",()=> {
            if(initialize!=null) initialize();
            IntPtr module=Native.GetModuleHandle(null);
            keyboard=Native.SetWindowsHookEx(13,this.keyboardCallback,module,0);
            if(controller) mouse=Native.SetWindowsHookEx(14,this.mouseCallback,module,0);
            if(keyboard==IntPtr.Zero||(controller&&mouse==IntPtr.Zero)) throw new System.IO.IOException("无法安装输入钩子："+System.Runtime.InteropServices.Marshal.GetLastWin32Error());
        },()=> { if(mouse!=IntPtr.Zero) Native.UnhookWindowsHookEx(mouse); if(keyboard!=IntPtr.Zero) Native.UnhookWindowsHookEx(keyboard); });
    }
    public void Post(Action action) { loop.Post(action); }
    public void Dispose() { loop.Dispose(); }
}
}
