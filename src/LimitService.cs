using System;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace AnirPC
{
    sealed class LimitState
    {
        public long SavedDown, SavedUp, Down, Up, RxBytes, TxBytes;
        public bool Online;
    }
    sealed class LimitService : ServiceBase
    {
        public const string Name="AnirPCNetwork";
        const string PipeName="ANIR-PC-Network-v11";
        const string Key=@"SOFTWARE\ANIR PC\Network";
        readonly ManualResetEvent stop=new ManualResetEvent(false);
        readonly DownloadLimit inbound=new DownloadLimit(), outbound=new DownloadLimit(true);
        Thread supervisor, pipe;
        static long Clean(long rate)=>rate>=800000&&rate<=240000000?rate:0;
        internal static long Read(bool upload)
        {
            using(var root=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64)) using(var key=root.OpenSubKey(Key))
                return long.TryParse(Convert.ToString(key?.GetValue(upload?"Up":"Down",0),CultureInfo.InvariantCulture),NumberStyles.None,CultureInfo.InvariantCulture,out var bps)?Clean(bps):0;
        }
        internal static void Save(bool upload,long bps)
        {
            if(!Elevation.HasAdmin) throw new UnauthorizedAccessException();
            if(bps!=0&&bps!=Clean(bps)) throw new ArgumentOutOfRangeException(nameof(bps));
            using(var root=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64)) using(var key=root.CreateSubKey(Key)) key.SetValue(upload?"Up":"Down",bps,RegistryValueKind.QWord);
        }
        static void SetFailure(bool upload,Exception error)
        {
            try { using(var root=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64)) using(var key=root.CreateSubKey(Key)) key.SetValue(upload?"UpError":"DownError",error==null?"":error.GetBaseException().Message); } catch { }
        }
        internal static string Failure(bool upload)
        {
            try { using(var root=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64)) using(var key=root.OpenSubKey(Key)) return Convert.ToString(key?.GetValue(upload?"UpError":"DownError","")); } catch { return ""; }
        }
        public LimitService() { ServiceName=Name; CanStop=true; CanShutdown=true; AutoLog=false; }
        protected override void OnStart(string[] args)
        {
            stop.Reset();
            supervisor=new Thread(ApplyLoop){IsBackground=true,Name="ANIR PC rule supervisor"}; supervisor.Start();
            pipe=new Thread(ReportLoop){IsBackground=true,Name="ANIR PC status"}; pipe.Start();
        }
        void ApplyLoop()
        {
            try
            {
                while(!stop.WaitOne(0))
                {
                    Apply(inbound,false); Apply(outbound,true);
                    if(stop.WaitOne(1250)) break;
                }
            }
            finally { try { inbound.Dispose(); } catch { } try { outbound.Dispose(); } catch { } }
        }
        void Apply(DownloadLimit worker,bool up)
        {
            try
            {
                long wanted=Read(up);
                if(wanted==worker.Rate) return;
                worker.Set(wanted);
                SetFailure(up,null);
            }
            catch(Exception ex) { SetFailure(up,ex); }
        }
        void ReportLoop()
        {
            var acl=new PipeSecurity();
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null),PipeAccessRights.FullControl,AccessControlType.Allow));
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.InteractiveSid,null),PipeAccessRights.ReadWrite,AccessControlType.Allow));
            acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),PipeAccessRights.ReadWrite,AccessControlType.Allow));
            while(!stop.WaitOne(0))
            {
                try
                {
                    using(var server=new NamedPipeServerStream(PipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,0,512,acl))
                    {
                        var pending=server.BeginWaitForConnection(null,null);
                        if(WaitHandle.WaitAny(new[]{pending.AsyncWaitHandle,stop})!=0) return;
                        server.EndWaitForConnection(pending);
                        var command=new byte[1]; var read=server.ReadAsync(command,0,1);
                        if(!read.Wait(550)||read.Result!=1||command[0]!=1) continue;
                        var data=Encoding.UTF8.GetBytes(string.Join("|",new[]{inbound.Rate,outbound.Rate,inbound.Delivered,outbound.Delivered})+"\n");
                        server.Write(data,0,data.Length);
                    }
                }
                catch(Exception) { if(stop.WaitOne(600)) return; }
            }
        }
        protected override void OnStop() { stop.Set(); supervisor?.Join(9000); pipe?.Join(1000); }
        protected override void OnShutdown() { OnStop(); base.OnShutdown(); }
        [StructLayout(LayoutKind.Sequential)] struct ServiceStatus { public uint Type,State,Controls,Win32Exit,ServiceExit,Checkpoint,WaitHint,Pid,Flags; }
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr OpenSCManager(string computer,string database,uint access);
        [DllImport("advapi32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr OpenService(IntPtr scm,string name,uint access);
        [DllImport("advapi32.dll",SetLastError=true)] static extern bool QueryServiceStatusEx(IntPtr service,int level,out ServiceStatus status,int size,out int needed);
        [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr handle);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint pid);
        static bool TrustedServer(SafePipeHandle handle)
        {
            if(!GetNamedPipeServerProcessId(handle,out var pid)||pid==0) return false;
            IntPtr scm=OpenSCManager(null,null,1); if(scm==IntPtr.Zero) return false;
            try
            {
                IntPtr service=OpenService(scm,Name,4); if(service==IntPtr.Zero) return false;
                try { return QueryServiceStatusEx(service,0,out var status,Marshal.SizeOf(typeof(ServiceStatus)),out _)&&status.State==4&&status.Pid==pid; }
                finally { CloseServiceHandle(service); }
            }
            finally { CloseServiceHandle(scm); }
        }
        internal static LimitState Snapshot()
        {
            var s=new LimitState{SavedDown=Read(false),SavedUp=Read(true)};
            try
            {
                using(var cli=new NamedPipeClientStream(".",PipeName,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification))
                {
                    cli.Connect(350);
                    if(!TrustedServer(cli.SafePipeHandle)) return s;
                    cli.WriteByte(1);
                    byte[] buffer=new byte[128]; var read=cli.ReadAsync(buffer,0,buffer.Length);
                    if(!read.Wait(400)||read.Result==0) return s;
                    string[] p=Encoding.UTF8.GetString(buffer,0,read.Result).Trim().Split('|');
                    if(p.Length==4&&long.TryParse(p[0],out s.Down)&&long.TryParse(p[1],out s.Up)&&long.TryParse(p[2],out s.RxBytes)&&long.TryParse(p[3],out s.TxBytes)) s.Online=true;
                }
            }
            catch { }
            return s;
        }
        internal static void StartInstalled()
        {
            using(var service=new ServiceController(Name))
            {
                if(service.Status==ServiceControllerStatus.Running||service.Status==ServiceControllerStatus.StartPending) return;
                service.Start(); service.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(8));
            }
        }
    }
}
