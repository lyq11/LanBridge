using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace LanBridge {
static class WorkerTests {
    static void Check(bool ok,string name) { if(!ok) throw new Exception("FAIL: "+name); Console.WriteLine("PASS: "+name); }
    public static void Run() {
        var blocked=new ManualResetEventSlim(); var release=new ManualResetEventSlim(); var inputRan=new ManualResetEventSlim(); var encoded=new ManualResetEventSlim();
        Exception failure=null; int main=Thread.CurrentThread.ManagedThreadId,hookId=0,clipboardId=0; bool sta=false; byte[] png=null;
        Native.Hook passthrough=(code,w,l)=>Native.CallNextHookEx(IntPtr.Zero,code,w,l);
        var clipboard=new StaWorker("Test clipboard STA",failed:e=> { failure=e; encoded.Set(); });
        using(var hooks=new HookWorker(false,passthrough,passthrough)) {
            try {
                clipboard.Post(()=> { clipboardId=Thread.CurrentThread.ManagedThreadId; sta=Thread.CurrentThread.GetApartmentState()==ApartmentState.STA; blocked.Set(); release.Wait(5000); });
                Check(blocked.Wait(1000),"clipboard worker enters blocking operation");
                hooks.Post(()=> { hookId=Thread.CurrentThread.ManagedThreadId; inputRan.Set(); });
                Check(inputRan.Wait(1000)&&hookId!=main&&hookId!=clipboardId&&sta,"real hook loop stays responsive while separate clipboard STA is blocked");
                clipboard.Post(()=> {
                    try {
                        using(var image=new Bitmap(800,800,PixelFormat.Format32bppArgb)) {
                            var random=new Random(246); byte[] pixels=new byte[800*800*4]; random.NextBytes(pixels); for(int i=3;i<pixels.Length;i+=4) pixels[i]=255;
                            var data=image.LockBits(new Rectangle(0,0,800,800),ImageLockMode.WriteOnly,PixelFormat.Format32bppArgb);
                            try { Marshal.Copy(pixels,0,data.Scan0,pixels.Length); } finally { image.UnlockBits(data); }
                            using(var stream=new MemoryStream()) { image.Save(stream,ImageFormat.Png); png=stream.ToArray(); }
                        }
                        ClipboardScheduler.ValidatePng(png);
                        using(var stream=new MemoryStream(png)) using(var decoded=Image.FromStream(stream)) if(decoded.Width!=800||decoded.Height!=800) throw new Exception("image decode mismatch");
                    } finally { encoded.Set(); }
                });
                release.Set(); Check(encoded.Wait(5000)&&failure==null&&png!=null&&png.Length>1800000,"approximately 2 MB PNG encodes and decodes on clipboard STA");
                inputRan.Reset(); hooks.Post(()=>inputRan.Set()); Check(inputRan.Wait(1000),"hook message loop remains live after image processing");
            } finally { release.Set(); clipboard.Dispose(); Check(clipboard.Join(2000),"clipboard worker shuts down without joining from input thread"); }
        }
    }
}
}
