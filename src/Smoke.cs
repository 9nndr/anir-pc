using static AnirPC.I18n;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.ServiceProcess;
using System.Net.Http.Headers;
using System.Windows.Forms;

namespace AnirPC
{
    static class Smoke
    {
        static void Require(bool ok,string what) { if(!ok) throw new InvalidOperationException(what); }
        public static int Run(string file)
        {
            bool hardFail=false, driverOk=false, throughputOk=false;
            var lines=new List<string>();
            void Check(string name,Action test,bool required=true)
            {
                try { test(); lines.Add("PASS "+name); }
                catch(Exception ex) { if(required) hardFail=true; lines.Add("FAIL "+name+": "+ex.GetBaseException().Message); }
                File.WriteAllLines(file,lines);
            }
            string exe=Application.ExecutablePath;
            Check("RunAs starts a child with an elevated token on the runner",()=>
            {
                Require(Elevation.HasAdmin,"runner process is not elevated before testing RunAs");
                Require(Elevation.ProbeRelaunch(),"RunAs child did not exit with an elevated token");
            });
            Check("English and Arabic representative settings and action translations",()=>
            {
                Preferences.Preview(true,false);
                var missing=AnirPC.I18n.Missing();
                Require(missing.Length==0,"untranslated keys: "+string.Join(", ",missing));
                foreach(var key in new[]{"الإعدادات","حالة الاتصال","مكوّن محمي","تطبيق المظهر واللغة","قيمة مش مقبولة. راجع الاختيار وحاول تاني."})
                    Require(AnirPC.I18n.Tr(key)!=key,"missing English translation: "+key+" (Arabic flag="+Preferences.Arabic+")");
                Preferences.Preview(true,true);
                Require(AnirPC.I18n.Tr("الإعدادات")==Tr("الإعدادات"),"Arabic not preserved");
            });
            Check("multi-select planning separates eligible, protected and already-handled rows",()=>
            {
                var rows=new List<CatalogRow>
                {
                    new CatalogRow{Name="plain",Path=@"C:\Windows\notepad.exe",CanBlock=true},
                    new CatalogRow{Name="pkg",Family="Vendor.App_1",Sid="S-1-15-2-1-2-3-4-5-6-7",CanBlock=true},
                    new CatalogRow{Name="protected",Path=@"C:\Windows\System32\svchost.exe",CanBlock=false},
                    new CatalogRow{Name="already",Path=@"C:\Tools\a.exe",CanBlock=true,Directions=3}
                };
                var block=Batch.PlanBlock(rows);
                Require(block.Eligible.Count==2&&block.Skipped==1&&block.Already==1,"wrong block plan");
                var unblock=Batch.PlanUnblock(rows);
                Require(unblock.Eligible.Count==1&&unblock.Already==3,"wrong unblock plan");
                var procs=new List<ProcRow>{new ProcRow{Pid=1,Manage=true},new ProcRow{Pid=2,Manage=false}};
                Require(Batch.PlanProcesses(procs,true).Count==1&&Batch.PlanProcesses(procs,false).Count==0,"wrong process plan");
            });
            Check("bucket mathematical timing at 100 and 500 kB/s",()=>
            {
                var slow=new Bucket(800000); var fast=new Bucket(4000000);
                var s=slow.Delay(32000,0); var f=fast.Delay(32000,0);
                Require(s>0.25 && s<0.32 && f>0.04&&f<0.07,"Unexpected bucket delay");
                Require(slow.Delay(32000,s)<0.00001,"Credit did not accumulate"); slow.Consume(32000);
                Require(slow.Delay(32000,s)>0.319,"Second packet incorrectly eligible");
            });
            Check("scan, suspend, resume and stop exact disposable process",()=>
            {
                using(var p=Process.Start(new ProcessStartInfo(exe,"--test-sleep"){UseShellExecute=false})) using(var engine=new ProcessControl())
                {
                    try
                    {
                        var row=engine.Scan().Single(r=>r.Pid==p.Id); Require(row.Manage,"test process not manageable");
                        engine.Pause(row); Require(engine.IsPaused(row.Pid),"not tracked as suspended");
                        engine.Resume(row); Require(!engine.IsPaused(row.Pid),"not tracked as resumed");
                        engine.Kill(row); Require(p.WaitForExit(2500),"test process still alive");
                    }
                    finally { if(!p.HasExited) p.Kill(); }
                }
            });
            Check("firewall rule pair creation, new policy read and removal",()=>
            {
                Require(!Firewall.List().Any(r=>r.Path.Equals(exe,StringComparison.OrdinalIgnoreCase)),"rule already exists");
                bool baseline=CanReachGithub();
                try
                {
                    Firewall.Set(exe,true); Require(Firewall.List().Single(r=>r.Path.Equals(exe,StringComparison.OrdinalIgnoreCase)).Directions==3,"missing rule");
                    if(baseline) Require(!CanReachGithub(),"new HTTPS connection still worked with the firewall block");
                }
                finally { Firewall.Set(exe,false); }
                Require(!Firewall.List().Any(r=>r.Path.Equals(exe,StringComparison.OrdinalIgnoreCase)),"rule persisted after removal");
                if(baseline) { Require(CanReachGithub(),"HTTPS failed after removing own rules"); lines.Add("INFO HTTPS connected, was blocked, then connected again"); }
                else lines.Add("INFO Firewall rules tested, external HTTPS baseline not available");
            });
            Check("classic desktop application enumeration",()=>Require(Installed.Desktop().Count>0,"no desktop app rows"));
            Check("desktop ShellExecute started a disposable uninstaller command",()=>
            {
                // A temporary no-op command, never a real uninstaller.
                var before=new HashSet<int>(Process.GetProcessesByName("AnirPC").Select(p=> { using(p) return p.Id; }));
                Installed.StartDesktop(new InstalledRow { Kind="Win32", Command="\""+exe+"\" --test-sleep" });
                var timer=Stopwatch.StartNew();
                while(timer.ElapsedMilliseconds<5000)
                {
                    foreach(var p in Process.GetProcessesByName("AnirPC")) using(p) if(!before.Contains(p.Id))
                    { p.Kill(); p.WaitForExit(2500); return; }
                    Thread.Sleep(175);
                }
                throw new InvalidOperationException("No disposable process appeared");
            },false);
            Check("Appx packaged application enumeration",()=> {
                var rows=Installed.Apps(false); var all=Installed.Apps(true);
                lines.Add("INFO Current-user packages: "+rows.Count+"; registered across users: "+all.Count);
                Require(rows.Count>0&&all.Count>=rows.Count,"expected package registrations in both views");
            },false);
            Check("unified app catalog includes Win32, packages, icons and system entries",()=>
            {
                Preferences.Preview(true,true);
                using(var proc=new ProcessControl())
                {
                    var rows=AppCatalog.Load(proc.Scan(),true);
                    Require(rows.Count>30&&rows.Any(r=>r.Family!=null)&&rows.Any(r=>r.Path!=null&&r.CanBlock),"App sources missing");
                    Require(rows.Any(r=>r.Kind.Contains("نظام")),"No system entries");
                    using(var ico=new AppIcons()) Require(!ReferenceEquals(ico.Get(exe),ico.Get(null)),"executable icon extraction fell back");
                    lines.Add("INFO Catalog entries: "+rows.Count+"; package entries: "+rows.Count(r=>r.Family!=null));
                }
            });
            Check("app-package firewall rule creation, package SID and removal",()=>
            {
                string sid=AppCatalog.PackageSid("AnirPC.NetworkSmoke_123456789abcd");
                Require(!string.IsNullOrEmpty(sid),"could not derive AppContainer SID");
                try { PackageFirewall.Set(sid,true); Require(PackageFirewall.ReadAll()[sid]==3,"wrong package rule pair"); }
                finally { PackageFirewall.Set(sid,false); }
                Require(!PackageFirewall.ReadAll().ContainsKey(sid),"package rule persisted after removal");
            });
            Check("QoS save, readback and removal on the Windows runner",()=>
            {
                long prior=Qos.Read(); Require(prior==0,"Existing policy belongs to a different run");
                try { bool active=Qos.Set(5000000); long stored=Qos.Read(); lines.Add("INFO Requested 5000000 bps; stored "+stored+" bps"); Require(Qos.Matches(5000000,stored),"local value did not match"); lines.Add("INFO QoS present in effective store immediately: "+active); }
                finally { Qos.Set(0); }
                Require(Qos.Read()==0,"QoS was not removed");
            },false);
            Check("signed WinDivert driver opened",()=> { DownloadLimit.Probe(); driverOk=true; },false);
            Check("auto-start network service and both saved limits restored after service restart",()=>
            {
                LimitService.StartInstalled();
                try
                {
                    LimitService.Save(false,800000); LimitService.Save(true,4000000);
                    WaitLimits(800000,4000000);
                    using(var svc=new ServiceController(LimitService.Name))
                    {
                        svc.Stop(); svc.WaitForStatus(ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(14));
                        Require(LimitService.Read(false)==800000&&LimitService.Read(true)==4000000,"registry settings were lost while service was stopped");
                        svc.Start(); svc.WaitForStatus(ServiceControllerStatus.Running,TimeSpan.FromSeconds(15));
                    }
                    WaitLimits(800000,4000000);
                }
                finally { LimitService.Save(false,0); LimitService.Save(true,0); WaitLimits(0,0); }
            });
            if(driverOk) Check("service measurement of simultaneous downloads at 100 and 500 kB/s",()=>
            {
                double a=Measure(100,false); lines.Add($"INFO Target 100 kB/s -> {a:F1} kB/s download payload");
                double b=Measure(500,false);
                lines.Add($"RESULT DOWNLOAD 100 kB/s -> {a:F1} kB/s payload; 500 kB/s -> {b:F1} kB/s payload (two streams combined)");
                Require(a>=55&&a<=108&&b>=230&&b<=540&&b>2.2*a,"download rates outside thresholds");
                throughputOk=true;
            });
            Check("service measurement of synthetic simultaneous uploads at 100 and 500 kB/s",()=>
            {
                double a=Measure(100,true), b=Measure(500,true);
                lines.Add($"RESULT UPLOAD 100 kB/s -> {a:F1} kB/s payload; 500 kB/s -> {b:F1} kB/s payload (two streams combined)");
                Require(a>=53&&a<=108&&b>=225&&b<=545&&b>2.1*a,"upload rates outside thresholds");
            });
            lines.Add("STATUS DRIVER="+(driverOk?"PASS":"UNVERIFIED")+" THROUGHPUT="+(throughputOk?"PASS":"UNVERIFIED"));
            File.WriteAllLines(file,lines);
            return hardFail?1:0;
        }
        static bool CanReachGithub()
        {
            try
            {
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                using(var client=new HttpClient(new HttpClientHandler { UseProxy=false }) { Timeout=TimeSpan.FromSeconds(5) })
                using(var request=new HttpRequestMessage(HttpMethod.Head,"https://github.com/"))
                {
                    request.Headers.ConnectionClose=true;
                    using(var response=client.SendAsync(request).GetAwaiter().GetResult()) return response.IsSuccessStatusCode;
                }
            }
            catch(HttpRequestException) { return false; }
            catch(TaskCanceledException) { return false; }
        }
        static LimitState WaitLimits(long down,long up)
        {
            var t=Stopwatch.StartNew();
            do
            {
                var s=LimitService.Snapshot();
                if(s.Online&&s.Down==down&&s.Up==up&&s.SavedDown==down&&s.SavedUp==up) return s;
                Thread.Sleep(230);
            } while(t.ElapsedMilliseconds<10000);
            string error=LimitService.Failure(false)+" "+LimitService.Failure(true);
            throw new InvalidOperationException("Service did not confirm the requested active state. "+error);
        }
        static double Measure(long kiloBytes,bool upload)
        {
            const string inUri="https://github.com/basil00/WinDivert/releases/download/v2.2.2/WinDivert-2.2.2-A.zip";
            const string outUri="https://speed.cloudflare.com/__up?bytes=450000";
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit=8;
            var rate=kiloBytes*8000;
            try
            {
                LimitService.Save(upload,rate);
                var before=WaitLimits(upload?0:rate,upload?rate:0);
                using(var client=new HttpClient(new HttpClientHandler { UseProxy=false })) using(var timer=new CancellationTokenSource(TimeSpan.FromSeconds(45)))
                {
                    client.Timeout=TimeSpan.FromSeconds(45);
                    var go=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    async Task<long> Transfer()
                    {
                        await go.Task.ConfigureAwait(false);
                        if(upload)
                        {
                            using(var body=new ByteArrayContent(new byte[450000]))
                            {
                                body.Headers.ContentType=new MediaTypeHeaderValue("application/octet-stream");
                                using(var response=await client.PostAsync(outUri,body,timer.Token).ConfigureAwait(false))
                                { response.EnsureSuccessStatusCode(); return 450000; }
                            }
                        }
                        using(var response=await client.GetAsync(inUri,HttpCompletionOption.ResponseHeadersRead,timer.Token).ConfigureAwait(false))
                        {
                            response.EnsureSuccessStatusCode();
                            using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            {
                                var data=new byte[8192]; long total=0; int read;
                                while((read=await stream.ReadAsync(data,0,data.Length,timer.Token).ConfigureAwait(false))>0) total+=read;
                                Require(total>370000&&total<450000,"wrong download content length"); return total;
                            }
                        }
                    }
                    var tasks=new[]{Transfer(),Transfer()};
                    long start=Stopwatch.GetTimestamp(); go.SetResult(true);
                    var all=Task.WhenAll(tasks);
                    if(Task.WhenAny(all,Task.Delay(48000)).GetAwaiter().GetResult()!=all) throw new System.TimeoutException("measurement stream exceeded deadline");
                    var size=all.GetAwaiter().GetResult().Sum();
                    var elapsed=(Stopwatch.GetTimestamp()-start)/(double)Stopwatch.Frequency;
                    var after=LimitService.Snapshot();
                    Require(after.Online&&(upload?after.TxBytes-before.TxBytes:after.RxBytes-before.RxBytes)>=size,"service did not meter test payload");
                    return size/(elapsed*1000.0);
                }
            }
            finally { LimitService.Save(upload,0); WaitLimits(0,0); }
        }

    }
}
