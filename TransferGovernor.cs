using System;
using System.Diagnostics;

namespace LanBridge {
// Shared by file and image traffic in one sending direction; no input thread waits.
sealed class TransferGovernor {
    readonly object gate=new object(); readonly Func<double> now;
    int cap=2*1024*1024; double adaptive=2*1024*1024,tokens,last,activity=-10000,pauseUntil,baseline=Double.MaxValue,lastReply;
    public volatile bool Paused;
    public TransferGovernor(Func<double> clock=null) { var watch=Stopwatch.StartNew(); now=clock??(()=>watch.Elapsed.TotalSeconds); last=now(); lastReply=last; }
    public void SetLimit(int bytes) { if(bytes<128*1024||bytes>20*1024*1024) throw new ArgumentOutOfRangeException("bytes"); lock(gate) { cap=bytes; adaptive=Math.Min(adaptive,cap); tokens=0; last=now(); } }
    public int Limit { get { lock(gate) return cap; } }
    public void Activity() { lock(gate) activity=now(); }
    public void Latency(double milliseconds) {
        if(milliseconds<0||milliseconds>60000) return;
        lock(gate) {
            double t=now(); lastReply=t; baseline=Math.Min(baseline,milliseconds);
            if(milliseconds>Math.Max(100,baseline+30)) { pauseUntil=t+1; adaptive=Math.Max(64*1024,adaptive/2); tokens=0; }
            else adaptive=Math.Min(cap,adaptive+128*1024);
        }
    }
    public void Reset() { lock(gate) { adaptive=cap; tokens=0; last=lastReply=now(); baseline=Double.MaxValue; pauseUntil=0; activity=-10000; } }
    public int DelayMilliseconds(int bytes) {
        lock(gate) {
            double t=now(),elapsed=Math.Max(0,t-last); last=t;
            if(Paused||t<pauseUntil||t-lastReply>2.5) { tokens=0; return 50; }
            double rate=Math.Min(adaptive,cap); if(t-activity<.75) rate=Math.Min(rate,256*1024);
            tokens=Math.Min(65537,tokens+elapsed*rate);
            if(tokens>=bytes) { tokens-=bytes; return 0; }
            return Math.Max(1,Math.Min(50,(int)Math.Ceiling((bytes-tokens)*1000/rate)));
        }
    }
}
}
