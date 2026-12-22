using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

namespace AnirPC
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if(args.SequenceEqual(new[]{"--test-sleep"})) { Thread.Sleep(TimeSpan.FromSeconds(75)); return 0; }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==2 && args[0]=="--self-test" && Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true") return Smoke.Run(args[1]);
            using(var id=WindowsIdentity.GetCurrent()) if(!new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator))
            {
                MessageBox.Show("البرنامج محتاج صلاحيات المسؤول للتحكم في العمليات والشبكة. افتحه ووافق على رسالة ويندوز.","ANIR PC",MessageBoxButtons.OK,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button1,MessageBoxOptions.RightAlign|MessageBoxOptions.RtlReading);
                return 1;
            }
            using(var mutex=new Mutex(true,@"Local\ANIR.PC.Dashboard.v1",out bool first))
            {
                if(!first) { MessageBox.Show("ANIR PC مفتوح بالفعل.","ANIR PC",MessageBoxButtons.OK,MessageBoxIcon.Information); return 0; }
                Application.ThreadException+=(s,e)=>MessageBox.Show("حصل خطأ غير متوقع: "+e.Exception.Message,"ANIR PC",MessageBoxButtons.OK,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button1,MessageBoxOptions.RightAlign|MessageBoxOptions.RtlReading);
                if(args.Length==2 && args[0]=="--screens" && Environment.GetEnvironmentVariable("GITHUB_ACTIONS")=="true")
                {
                    int code=0;
                    using(var frame=new Dashboard(true))
                    {
                        frame.Shown+=async (s,e)=> { try { await frame.MakeScreens(args[1]); } catch(Exception ex) { File.WriteAllText(Path.Combine(args[1],"screenshot-error.txt"),ex.ToString()); code=1; } finally { frame.Close(); } };
                        Application.Run(frame);
                    }
                    return code;
                }
                using(var frame=new Dashboard()) Application.Run(frame);
                return 0;
            }
        }
    }
}
