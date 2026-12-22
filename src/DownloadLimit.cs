using static AnirPC.I18n;
using static AnirPC.I18n;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace AnirPC
{
    // One process-wide incoming traffic limiter. No capture file, parsing, or payload inspection.
    sealed class DownloadLimit : IDisposable
    {
        internal const int MaxPacket = 65575;
        internal const string Filter = "inbound and !loopback and !impostor and (ip or ipv6) and !icmp and !icmpv6 " +
            "and (!tcp or tcp.PayloadLength > 0) and (!udp or (udp.SrcPort != 53 and udp.DstPort != 53 and " +
            "udp.SrcPort != 67 and udp.SrcPort != 68 and udp.SrcPort != 546 and udp.SrcPort != 547))";
        const string Dll = "WinDivert.dll";
        const uint SearchSystem32 = 0x00000800, SearchDllLoadDir = 0x00000100;
        static readonly object LoadGate = new object();
        static bool loaded;
        sealed class DivertHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            public DivertHandle() : base(true) { }
            protected override bool ReleaseHandle() => WinDivertClose(handle);
        }
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool CancelIoEx(DivertHandle handle,IntPtr overlapped);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern IntPtr LoadLibraryEx(string path,IntPtr reserved,uint flags);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, SetLastError=true, CharSet=CharSet.Ansi)] static extern DivertHandle WinDivertOpen(string filter,int layer,short priority,ulong flags);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, SetLastError=true, CharSet=CharSet.Ansi)] static extern bool WinDivertHelperCompileFilter(string filter,int layer,IntPtr compiled,uint compiledLength,out IntPtr message,out uint position);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, SetLastError=true)] static extern bool WinDivertSetParam(DivertHandle handle,int param,ulong value);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, SetLastError=true)] static extern bool WinDivertRecv(DivertHandle handle,IntPtr packet,uint packetLen,out uint recvLen,IntPtr addr);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, SetLastError=true)] static extern bool WinDivertSend(DivertHandle handle,IntPtr packet,uint packetLen,out uint sendLen,IntPtr addr);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, SetLastError=true)] static extern bool WinDivertShutdown(DivertHandle handle,int mode);
        [DllImport(Dll, CallingConvention=CallingConvention.Cdecl, SetLastError=true)] static extern bool WinDivertClose(IntPtr handle);
        readonly bool outbound;
        public DownloadLimit(bool outbound=false) { this.outbound=outbound; }
        readonly ManualResetEvent stop=new ManualResetEvent(false);
        Thread worker;
        DivertHandle handle;
        long bps, delivered;
        volatile string failure;
        public long Rate => Interlocked.Read(ref bps);
        public long Delivered => Interlocked.Read(ref delivered);
        public string Failure => failure;

        static void CheckFile(string path)
        {
            if (!File.Exists(path) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new InvalidOperationException(Tr("ملفات تحديد التنزيل ناقصة. شغّل المُثبِّت الرسمي تاني."));
        }
        static void EnsureLoaded()
        {
            lock(LoadGate)
            {
                if(loaded) return;
                if(!Environment.Is64BitProcess || Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE")?.Equals("ARM64",StringComparison.OrdinalIgnoreCase)==true)
                    throw new PlatformNotSupportedException(Tr("تعريف تحديد التنزيل يحتاج ويندوز على معالج x64."));
                string folder=Path.GetDirectoryName(Path.GetFullPath(typeof(DownloadLimit).Assembly.Location));
                string expected=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"ANIR PC");
                if(!string.Equals(folder,expected,StringComparison.OrdinalIgnoreCase) || (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)
                    throw new InvalidOperationException(Tr("ثبّت البرنامج في مكانه الافتراضي في Program Files لتشغيل تعريف التنزيل."));
                var library=Path.Combine(folder,Dll);
                CheckFile(library);
                CheckFile(Path.Combine(folder,"WinDivert64.sys"));
                if(LoadLibraryEx(library,IntPtr.Zero,SearchDllLoadDir|SearchSystem32)==IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                loaded=true;
            }
        }
        public static void Probe()
        {
            EnsureLoaded();
            if(!WinDivertHelperCompileFilter(Filter,0,IntPtr.Zero,0,out var error,out var at)) throw new InvalidOperationException(Tr("مرشح تحديد التنزيل لم يبدأ: ")+Marshal.PtrToStringAnsi(error)+" ("+at+").");
            using(var h=WinDivertOpen("false",0,0,0))
                if(h.IsInvalid) { int code=Marshal.GetLastWin32Error(); throw OpenError(code); }
        }
        static Exception OpenError(int code)
        {
            string advice=code==5?Tr("ويندوز رفض الصلاحية."):code==577||code==1275||code==1655?Tr("ويندوز أو برنامج الحماية منع تحميل التعريف. سيب الحماية شغّالة."):Tr("تعريف الشبكة ما اشتغلش على الجهاز ده.");
            return new InvalidOperationException(advice+Tr(" حد التنزيل مش شغّال (")+code+").");
        }
        public void Set(long rate)
        {
            if(rate!=0 && (rate<800000 || rate>240000000)) throw new ArgumentOutOfRangeException(nameof(rate));
            Stop(); failure=null;
            if(rate==0) return;
            EnsureLoaded();
            var h=WinDivertOpen(outbound?"outbound"+Filter.Substring("inbound".Length):Filter,0,-10,0);
            if(h.IsInvalid) { int code=Marshal.GetLastWin32Error(); h.Dispose(); throw OpenError(code); }
            try
            {
                if(!WinDivertSetParam(h,0,4096)||!WinDivertSetParam(h,1,375)||!WinDivertSetParam(h,2,4194304)) throw new Win32Exception(Marshal.GetLastWin32Error());
                handle=h;
                stop.Reset();
                Interlocked.Exchange(ref delivered,0);
                Interlocked.Exchange(ref bps,rate);
                worker=new Thread(()=>Pump(h,rate)) { IsBackground=true, Name="ANIR PC receive limit" };
                worker.Start();
            }
            catch { handle=null; worker=null; Interlocked.Exchange(ref bps,0); h.Dispose(); throw; }
        }
        void Pump(DivertHandle h,long rate)
        {
            IntPtr addr=IntPtr.Zero;
            GCHandle packet=default;
            try
            {
                addr=Marshal.AllocHGlobal(80);
                packet=GCHandle.Alloc(new byte[MaxPacket],GCHandleType.Pinned);
                var data=packet.AddrOfPinnedObject();
                var pace=new Bucket(rate);
                int consecutive=0;
                while(true)
                {
                    if(!WinDivertRecv(h,data,MaxPacket,out uint length,addr))
                    {
                        int code=Marshal.GetLastWin32Error();
                        if(stop.WaitOne(0)) break;
                        throw new Win32Exception(code);
                    }
                    if(length==0) continue;
                    // On stop, drain queued packets unpaced, and stop matching new packets before closing.
                    if(!stop.WaitOne(0)) pace.WaitFor(length,stop);
                    if(!WinDivertSend(h,data,length,out uint sent,addr)||sent!=length)
                    {
                        int code=Marshal.GetLastWin32Error();
                        if(++consecutive>=8&&!stop.WaitOne(0)) throw new Win32Exception(code);
                    }
                    else { consecutive=0; Interlocked.Add(ref delivered,sent); }
                }
            }
            catch(Exception ex) { if(!stop.WaitOne(0)) failure=Tr("اتوقف حد التنزيل. رجع الاتصال من غير الحد. ")+ex.Message; }
            finally
            {
                if(packet.IsAllocated) packet.Free(); if(addr!=IntPtr.Zero) Marshal.FreeHGlobal(addr);
                h.Dispose(); Interlocked.Exchange(ref bps,0);
            }
        }
        void Stop()
        {
            var t=worker; var h=handle;
            if(t==null) return;
            // Race with auto-stop is benign: the SafeHandle refuses an already-closed handle.
            stop.Set();
            Interlocked.Exchange(ref bps,0);
            if(h!=null&&!h.IsClosed) { try { if(!WinDivertShutdown(h,1)) CancelIoEx(h,IntPtr.Zero); } catch(ObjectDisposedException) { } }
            if(!t.Join(3500)) throw new InvalidOperationException(Tr("ويندوز لسه بيوقف تعريف التنزيل. جرّب تاني بعد لحظة."));
            worker=null; handle=null;
        }
        public void Dispose() { Stop(); stop.Dispose(); }
    }
    // Pure timing logic is also exercised by the Windows smoke test.
    sealed class Bucket
    {
        readonly double bytesPerSecond, burst;
        double credit, sample;
        readonly Stopwatch watch=Stopwatch.StartNew();
        public Bucket(long bitsPerSecond)
        {
            bytesPerSecond=bitsPerSecond/8.0;
            burst=Math.Max(DownloadLimit.MaxPacket,Math.Min(256*1024,bytesPerSecond*0.035));
            credit=Math.Min(8192,bytesPerSecond*0.035);
        }
        internal double Delay(uint bytes,double now)
        {
            credit=Math.Min(burst,credit+Math.Max(0,now-sample)*bytesPerSecond); sample=now;
            return Math.Max(0,(bytes-credit)/bytesPerSecond);
        }
        internal void Consume(uint bytes) { credit-=bytes; }
        public void WaitFor(uint bytes,WaitHandle stop)
        {
            while(true)
            {
                double delay=Delay(bytes,watch.Elapsed.TotalSeconds);
                if(delay<=0) { Consume(bytes); return; }
                if(stop.WaitOne(Math.Max(1,(int)Math.Ceiling(delay*1000)))) return;
            }
        }
    }
}
