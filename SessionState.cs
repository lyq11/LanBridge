using System;
using System.Diagnostics;

namespace LanBridge {
// UI owns transitions. Hook callbacks only read the live state.
sealed class SessionState {
    public readonly ConnectionSlot Input=new ConnectionSlot(false);
    public readonly ConnectionSlot Data=new ConnectionSlot(true);
    public volatile bool Running;
    long retryInput,retryData;
    InputPump retiring;
    readonly Func<long> now;
    public SessionState(Func<long> clock=null) { now=clock??Stopwatch.GetTimestamp; }
    long RetryTime() { return now()+5*Stopwatch.Frequency; }

    public bool CanStart {
        get {
            if(retiring!=null&&!retiring.Join(0)) return false;
            retiring=null;
            return true;
        }
    }
    public void Begin() {
        if(!CanStart) throw new InvalidOperationException("上次输入尚未释放。");
        retryInput=0;
        Running=true;
    }
    public void End(InputPump previous,bool retry) {
        Running=false;
        if(previous!=null) retiring=previous;
        retryInput=retry?RetryTime():0;
        retryData=0;
    }
    public bool TakeInputRetry() {
        if(Running||retryInput==0||now()<retryInput||!CanStart) return false;
        retryInput=0;
        return true;
    }
    public void CloseData(bool retry) {
        Data.Dispose();
        retryData=retry&&Running&&Input.Current!=null?RetryTime():0;
    }
    public bool TakeDataRetry() {
        if(!Running||retryData==0||now()<retryData) return false;
        retryData=0;
        return true;
    }
}
}
