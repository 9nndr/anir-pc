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
            Check("QoS save, readback and removal on the Windows runner",()=>
            {
                long prior=Qos.Read(); Require(prior==0,"Existing policy belongs to a different run");
                try { bool active=Qos.Set(5000000); long stored=Qos.Read(); lines.Add("INFO Requested 5000000 bps; stored "+stored+" bps"); Require(Qos.Matches(5000000,stored),"local value did not match"); lines.Add("INFO QoS present in effective store immediately: "+active); }
                finally { Qos.Set(0); }
                Require(Qos.Read()==0,"QoS was not removed");
            },false);
            Check("signed WinDivert driver opened",()=> { DownloadLimit.Probe(); driverOk=true; },false);
            if(driverOk) Check("two simultaneous downloads, measured with 100 and 500 kB/s aggregate caps",()=>
            {
                double a=Measure(100); lines.Add($"INFO Target 100 kB/s -> {a:F1} kB/s payload");
                double b=Measure(500);
                lines.Add($"RESULT 100 kB/s -> {a:F1} kB/s payload; 500 kB/s -> {b:F1} kB/s payload (two streams combined)");
                Require(a>=55&&a<=106&&b>=240&&b<=530&&b>2.3*a,"Rates not within integration test thresholds; do not claim verification");
                throughputOk=true;
            },false);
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
        static double Measure(long kiloBytes)
        {
            // Fixed upstream binary, fetched twice in parallel. Cap tests include TCP/IP overhead.
            const string uri="https://github.com/basil00/WinDivert/releases/download/v2.2.2/WinDivert-2.2.2-A.zip";
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit=8;
            using(var shaper=new DownloadLimit()) using(var client=new HttpClient(new HttpClientHandler { UseProxy=false })) using(var timer=new CancellationTokenSource(TimeSpan.FromSeconds(55)))
            {
                client.Timeout=TimeSpan.FromSeconds(55);
                shaper.Set(kiloBytes*8000);
                long start=0;
                var go=new TaskCompletionSource<bool>();
                async Task<long> Fetch()
                {
                    await go.Task.ConfigureAwait(false);
                    using(var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,timer.Token).ConfigureAwait(false))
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
                var tasks=new[]{Fetch(),Fetch()};
                start=Stopwatch.GetTimestamp(); go.SetResult(true);
                var all=Task.WhenAll(tasks);
                if(Task.WhenAny(all,Task.Delay(57000)).GetAwaiter().GetResult()!=all) throw new TimeoutException("download stream exceeded the test deadline");
                var size=all.GetAwaiter().GetResult().Sum();
                var elapsed=(Stopwatch.GetTimestamp()-start)/(double)Stopwatch.Frequency;
                Require(shaper.Rate>0 && shaper.Delivered>=size,"driver did not meter test payload");
                shaper.Set(0); Require(shaper.Rate==0,"limit did not stop");
                return size/(elapsed*1000.0);
            }
        }
    }
}
