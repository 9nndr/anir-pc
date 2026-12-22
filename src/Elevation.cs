using static AnirPC.I18n;
using static AnirPC.I18n;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows.Forms;

namespace AnirPC
{
    static class Elevation
    {
        public static bool HasAdmin
        {
            get { using (var id=WindowsIdentity.GetCurrent()) return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
        }
        static Process Start(string arguments) => Process.Start(new ProcessStartInfo(Application.ExecutablePath,arguments) {
            WorkingDirectory=Path.GetDirectoryName(Application.ExecutablePath), UseShellExecute=true, Verb="runas"
        });
        public static bool ProbeRelaunch()
        {
            using(var p=Start("--elevation-probe")) return p!=null&&p.WaitForExit(8000)&&p.ExitCode==0;
        }
        public static string Request()
        {
            try
            {
                using(var p=Start("--uac-requested")) return p==null?Tr("ويندوز لم يؤكد تشغيل نسخة المسؤول."):null;
            }
            catch(Win32Exception ex) when(ex.NativeErrorCode==1223) { return Tr("صلاحيات المسؤول مرفوضة. البرنامج في وضع العرض فقط."); }
            catch(Exception ex) { return Tr("ويندوز ما قدرش يشغّل نسخة المسؤول: ")+Explain(ex); }
        }
    }
}
