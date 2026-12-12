using System;
using System.IO;
using System.Threading;

namespace LanBridge {
// One atomic snapshot: ready + clipboard + files. Only the controller publishes it.
sealed class SharingPolicy {
    int state;
    public bool Ready { get { return (Volatile.Read(ref state)&4)!=0; } }
    public bool Clipboard { get { return (Volatile.Read(ref state)&5)==5; } }
    public bool Files { get { return (Volatile.Read(ref state)&6)==6; } }
    public bool Allows(byte kind) { return kind==3?Files:(kind==1||kind==2)&&Clipboard; }
    public void Reset() { Interlocked.Exchange(ref state,0); }
    public byte[] Publish(bool clipboard,bool files) { int value=(clipboard?1:0)|(files?2:0); Interlocked.Exchange(ref state,value|4); return new byte[]{(byte)'S',(byte)value}; }
    public void Accept(byte[] packet,bool localIsController) {
        if(localIsController) throw new IOException("被控端不能修改主控端的共享设置。");
        if(packet.Length!=2||packet[0]!='S'||packet[1]>3) throw new IOException("无效共享设置。");
        Interlocked.Exchange(ref state,packet[1]|4);
    }
}
}
