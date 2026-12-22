using static AnirPC.I18n;
using static AnirPC.I18n;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace AnirPC
{
    sealed class ProcRow
    {
        public int Pid; public long Start; public string Name, Path, SessionKind, State; public bool Manage;
    }

    sealed class ProcessControl : IDisposable
    {
        const uint Query = 0x1000, PauseRight = 0x0800, TerminateRight = 1, Sync = 0x00100000;
        [DllImport("kernel32.dll", SetLastError=true)] static extern SafeProcessHandle OpenProcess(uint rights, bool inherit, int id);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool IsProcessCritical(SafeProcessHandle p, out bool critical);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool GetProcessTimes(SafeProcessHandle p, out long c, out long e, out long k, out long u);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] static extern bool QueryFullProcessImageName(SafeProcessHandle p, uint flags, StringBuilder name, ref uint length);
        [DllImport("kernel32.dll", SetLastError=true)] static extern bool TerminateProcess(SafeProcessHandle p, uint code);
        [DllImport("kernel32.dll", SetLastError=true)] static extern uint WaitForSingleObject(SafeProcessHandle p, uint ms);
        [DllImport("advapi32.dll", SetLastError=true)] static extern bool OpenProcessToken(SafeProcessHandle p, uint rights, out SafeAccessTokenHandle token);
        [DllImport("ntdll.dll")] static extern int NtSuspendProcess(SafeProcessHandle p);
        [DllImport("ntdll.dll")] static extern int NtResumeProcess(SafeProcessHandle p);
        readonly Dictionary<int, SafeProcessHandle> paused = new Dictionary<int, SafeProcessHandle>();
        readonly int ownPid, session;
        readonly SecurityIdentifier sid;
        public ProcessControl()
        {
            using (var own = Process.GetCurrentProcess()) { ownPid = own.Id; session = own.SessionId; }
            using (var id = WindowsIdentity.GetCurrent()) { sid = id.User; }
        }
        bool Owned(SafeProcessHandle handle)
        {
            if (!OpenProcessToken(handle, 8, out var token)) return false;
            using (token) using (var id = new WindowsIdentity(token.DangerousGetHandle())) return sid.Equals(id.User);
        }
        static string Image(SafeProcessHandle h)
        {
            uint size = 32768;
            var b = new StringBuilder((int)size);
            return QueryFullProcessImageName(h, 0, b, ref size) ? b.ToString() : "";
        }
        public List<ProcRow> Scan()
        {
            var result = new List<ProcRow>();
            foreach (var p in Process.GetProcesses()) using (p)
            {
                try
                {
                    var row = new ProcRow { Pid=p.Id, Name=p.ProcessName, Path="", SessionKind=Tr("خلفية"), State=Tr("مفيش مسار متاح") };
                    if (p.SessionId != session) row.SessionKind = Tr("النظام / جلسة أخرى");
                    else if (p.MainWindowHandle != IntPtr.Zero) row.SessionKind = Tr("نافذة");
                    using (var h = OpenProcess(Query, false, p.Id))
                    {
                        if (!h.IsInvalid)
                        {
                            row.Path = Image(h);
                            row.State=p.Id==ownPid?Tr("البرنامج نفسه"):p.SessionId!=session?Tr("خارج جلستك"):string.IsNullOrWhiteSpace(row.Path)?Tr("مفيش مسار متاح"):!AppPath.Safe(row.Path)?Tr("مكوّن محمي"):Tr("لا يمكن التحكم في العملية");
                            if (p.SessionId == session && p.Id != ownPid && AppPath.Safe(row.Path) &&
                                GetProcessTimes(h, out row.Start, out _, out _, out _) &&
                                IsProcessCritical(h, out var critical) && !critical && Owned(h)) row.Manage = true;
                        }
                    }
                    result.Add(row);
                }
                catch (Exception ex) when (ex is Win32Exception || ex is InvalidOperationException || ex is ArgumentException) { }
            }
            return result.OrderByDescending(r=>r.Manage).ThenBy(r=>r.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(r=>r.Pid).ToList();
        }
        SafeProcessHandle Exact(ProcRow r, uint rights)
        {
            if (!r.Manage || r.Pid == ownPid) throw new InvalidOperationException(Tr("العملية محمية أو خارج جلستك."));
            var h = OpenProcess(Query | Sync | rights, false, r.Pid);
            try
            {
                if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (!GetProcessTimes(h, out var created, out _, out _, out _) || created != r.Start || !Owned(h) ||
                    !IsProcessCritical(h, out var critical) || critical || !AppPath.Safe(Image(h)))
                    throw new InvalidOperationException(Tr("العملية اتغيرت أو أصبحت محمية. حدّث القائمة وحاول تاني."));
                return h;
            }
            catch { h.Dispose(); throw; }
        }
        public bool IsPaused(int pid)
        {
            if (!paused.TryGetValue(pid, out var h)) return false;
            if (WaitForSingleObject(h, 0) == 0) { h.Dispose(); paused.Remove(pid); return false; }
            return true;
        }
        public void Pause(ProcRow row)
        {
            if (IsPaused(row.Pid)) return;
            var h = Exact(row, PauseRight);
            var status = NtSuspendProcess(h);
            if (status < 0) { h.Dispose(); throw new InvalidOperationException(string.Format(Tr("ويندوز رفض التعليق (0x{0:X8})."),status)); }
            paused.Add(row.Pid, h);
        }
        public void Resume(ProcRow row) { ResumeId(row.Pid); }
        void ResumeId(int pid)
        {
            if (!IsPaused(pid)) return;
            var h = paused[pid];
            var status = NtResumeProcess(h);
            if (status < 0 && WaitForSingleObject(h, 0) != 0) throw new InvalidOperationException(string.Format(Tr("ويندوز رفض الاستئناف (0x{0:X8})."),status));
            paused.Remove(pid);
            h.Dispose();
        }
        public void Kill(ProcRow row)
        {
            using (var h = Exact(row, TerminateRight))
            {
                if (!TerminateProcess(h, 1)) throw new Win32Exception(Marshal.GetLastWin32Error());
                if (WaitForSingleObject(h, 3000) != 0) throw new InvalidOperationException(Tr("طلب الإنهاء اتبعت، لكن العملية لسه ما قفلتش."));
            }
            IsPaused(row.Pid);
        }
        public void Dispose()
        {
            foreach (var pid in paused.Keys.ToArray()) { try { ResumeId(pid); } catch { } }
            foreach (var h in paused.Values) h.Dispose();
            paused.Clear();
        }
    }
}
