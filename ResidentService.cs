using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;

namespace LanBridge {
// Session-0 service never handles clipboard, networking, pairing keys, or input.
// It only starts the fixed, administrator-installed executable as the logged-on user.
sealed class ResidentService : ServiceBase {
    System.Threading.Timer timer; int busy;
    readonly Dictionary<int,Process> agents=new Dictionary<int,Process>(); readonly HashSet<int> paused=new HashSet<int>();
    public ResidentService() { ServiceName="LanBridgeResident"; CanStop=true; CanShutdown=true; AutoLog=true; }
    protected override void OnStart(string[] args) { timer=new System.Threading.Timer(Tick,null,1000,5000); }
    protected override void OnStop() { var t=timer; timer=null; if(t!=null) using(var done=new ManualResetEvent(false)) { if(t.Dispose(done)) done.WaitOne(10000); } }
    protected override void OnShutdown() { OnStop(); base.OnShutdown(); }
    void Tick(object state) {
        if(Interlocked.Exchange(ref busy,1)!=0) return;
        try {
            int[] active=Sessions.Active();
            foreach(int id in paused.Where(id=>!active.Contains(id)).ToArray()) paused.Remove(id);
            foreach(int id in agents.Keys.ToArray()) {
                Process p=agents[id];
                if(!active.Contains(id)) { p.Dispose(); agents.Remove(id); continue; }
                if(p.HasExited) { if(p.ExitCode==0) paused.Add(id); p.Dispose(); agents.Remove(id); }
            }
            string exe=System.Reflection.Assembly.GetExecutingAssembly().Location;
            foreach(int id in active) {
                if(paused.Contains(id)||agents.ContainsKey(id)) continue;
                Process found=null; bool otherAgent=false;
                foreach(var p in Process.GetProcessesByName("LanBridge")) {
                    bool keep=false;
                    try { if(p.SessionId==id) { if(String.Equals(p.MainModule.FileName,exe,StringComparison.OrdinalIgnoreCase)) { found=p; keep=true; } else otherAgent=true; } } catch(Exception err) { Diagnostic.Error("service.process",err); }
                    if(!keep) p.Dispose(); if(found!=null) break;
                }
                if(found==null&&otherAgent) continue;
                agents[id]=found??Sessions.Launch(id,exe);
            }
        } catch(Exception e) { try { EventLog.WriteEntry("启动桌面代理失败："+e.Message,EventLogEntryType.Warning); } catch(Exception err) { Diagnostic.Error("service.eventlog",err); } }
        finally { Interlocked.Exchange(ref busy,0); }
    }
}

static class Sessions {
    [StructLayout(LayoutKind.Sequential)] struct Session { public int Id; public IntPtr Station; public int State; }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct StartupInfo {
        public int cb; public string reserved,desktop,title; public int x,y,cx,cy,xChars,yChars,fill,flags; public short show,extraSize; public IntPtr extra,hIn,hOut,hError;
    }
    [StructLayout(LayoutKind.Sequential)] struct ProcessInfo { public IntPtr process,thread; public int pid,tid; }
    [DllImport("wtsapi32.dll",SetLastError=true)] static extern bool WTSEnumerateSessions(IntPtr server,int reserved,int version,out IntPtr sessions,out int count);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(IntPtr p);
    [DllImport("wtsapi32.dll",SetLastError=true)] static extern bool WTSQueryUserToken(uint id,out IntPtr token);
    [DllImport("userenv.dll",SetLastError=true)] static extern bool CreateEnvironmentBlock(out IntPtr env,IntPtr token,bool inherit);
    [DllImport("userenv.dll")] static extern bool DestroyEnvironmentBlock(IntPtr env);
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool CreateProcessAsUser(IntPtr token,string app,StringBuilder command,IntPtr processSecurity,IntPtr threadSecurity,bool inherit,uint flags,IntPtr environment,string directory,ref StartupInfo startup,out ProcessInfo info);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    public static int[] Active() {
        IntPtr p; int count; if(!WTSEnumerateSessions(IntPtr.Zero,0,1,out p,out count)) throw new System.ComponentModel.Win32Exception();
        var ids=new List<int>(); try { int size=Marshal.SizeOf(typeof(Session)); for(int i=0;i<count;i++) { Session s=(Session)Marshal.PtrToStructure(IntPtr.Add(p,i*size),typeof(Session)); if(s.State==0&&s.Id>0) ids.Add(s.Id); } } finally { WTSFreeMemory(p); } return ids.ToArray();
    }
    public static Process Launch(int session,string exe) {
        IntPtr token=IntPtr.Zero,env=IntPtr.Zero; ProcessInfo pi=new ProcessInfo();
        try {
            if(!WTSQueryUserToken((uint)session,out token)) throw new System.ComponentModel.Win32Exception();
            if(!CreateEnvironmentBlock(out env,token,false)) throw new System.ComponentModel.Win32Exception();
            var si=new StartupInfo { cb=Marshal.SizeOf(typeof(StartupInfo)),desktop=@"winsta0\default" };
            if(!CreateProcessAsUser(token,exe,new StringBuilder("\""+exe+"\" --background"),IntPtr.Zero,IntPtr.Zero,false,0x400,env,Path.GetDirectoryName(exe),ref si,out pi)) throw new System.ComponentModel.Win32Exception();
            return Process.GetProcessById(pi.pid);
        } finally { if(pi.thread!=IntPtr.Zero) CloseHandle(pi.thread); if(pi.process!=IntPtr.Zero) CloseHandle(pi.process); if(env!=IntPtr.Zero) DestroyEnvironmentBlock(env); if(token!=IntPtr.Zero) CloseHandle(token); }
    }
}
}
