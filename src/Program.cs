using static AnirPC.I18n;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace AnirPC
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if(args.SequenceEqual(new[]{"--service"}))
            {
                using(var identity=System.Security.Principal.WindowsIdentity.GetCurrent()) if(!identity.IsSystem) return 5;
                System.ServiceProcess.ServiceBase.Run(new LimitService()); return 0;
            }
            if(args.SequenceEqual(new[]{"--test-sleep"})) { Thread.Sleep(TimeSpan.FromSeconds(75)); return 0; }
            if(args.Length==2 && args[0]=="--elevation-probe" && Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")
            { File.WriteAllText(args[1],Elevation.HasAdmin?"elevated":"not elevated"); return Elevation.HasAdmin?0:1; }
            Preferences.Read();
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==2 && args[0]=="--self-test" && Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true") return Smoke.Run(args[1]);
            bool screens=args.Length==2 && (args[0]=="--screens"||args[0]=="--screens-readonly"||args[0]=="--screens-en") && Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true";
            bool elevated=Elevation.HasAdmin && !(screens && args[0]=="--screens-readonly");
            string startupMessage=null;
            if(!screens && !elevated)
            {
                if(!args.Contains("--uac-requested")) { startupMessage=Elevation.Request(); if(startupMessage==null) return 0; }
                else startupMessage=Tr("ويندوز فتح البرنامج بدون صلاحيات المسؤول. جرّب طلب الصلاحيات تاني.");
            }
            // Separate token-scoped instances: the elevated process can launch before the read-only one exits.
            using(var mutex=new Mutex(true,@"Local\ANIR.PC.Dashboard.v1."+(elevated?"Admin":"Read"),out bool first))
            {
                if(!first) { MessageBox.Show(Tr("ANIR PC مفتوح بالفعل."),"ANIR PC",MessageBoxButtons.OK,MessageBoxIcon.Information); return 0; }
                Application.ThreadException+=(s,e)=>MessageBox.Show(Tr("حصل خطأ غير متوقع: ")+Explain(e.Exception),"ANIR PC",MessageBoxButtons.OK,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button1,Preferences.Arabic?MessageBoxOptions.RightAlign|MessageBoxOptions.RtlReading:0);
                if(screens)
                {
                    int code=0;
                    if(args[0]=="--screens-en") Preferences.Preview(false,false);
                    using(var frame=new Dashboard(true,elevated))
                    {
                        frame.Shown+=async (s,e)=> { try { await frame.MakeScreens(args[1]); } catch(Exception ex) { File.WriteAllText(Path.Combine(args[1],"screenshot-error.txt"),ex.ToString()); code=1; } finally { frame.Close(); } };
                        Application.Run(frame);
                    }
                    return code;
                }
                bool reopen;
                do
                {
                    Preferences.Read();
                    using(var frame=new Dashboard(false,elevated,startupMessage)) { Application.Run(frame); reopen=frame.ReopenRequested; }
                } while(reopen);
                return 0;
            }
        }
    }
}
