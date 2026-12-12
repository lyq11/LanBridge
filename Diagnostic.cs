using System;
using System.IO;

namespace LanBridge {
static class Diagnostic {
    static readonly object gate=new object();
    public static bool Disabled;
    public static void Error(string operation,Exception error) {
        if(Disabled) return;
        var cause=error.GetBaseException();
        Write(operation+" "+cause.GetType().Name+" HRESULT=0x"+cause.HResult.ToString("X8"));
    }
    public static void Write(string message) {
        if(Disabled) return;
        string line=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+message+Environment.NewLine;
        System.Threading.ThreadPool.QueueUserWorkItem(s=> {
            try { lock(gate) { Directory.CreateDirectory(Options.Folder); string path=Path.Combine(Options.Folder,"diagnostics.log"); if(File.Exists(path)&&new FileInfo(path).Length>262144) File.WriteAllText(path,""); File.AppendAllText(path,line); } } catch(Exception error) { System.Diagnostics.Trace.WriteLine("diagnostic.write "+error.GetType().Name); }
        });
    }
}
}
