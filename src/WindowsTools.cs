using static AnirPC.I18n;
using static AnirPC.I18n;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace AnirPC
{
    static class AppPath
    {
        public static bool Safe(string path) => Check(path, false);
        public static bool Blockable(string path) => Check(path, true);
        static bool Check(string path,bool network)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length < 7 || path[1] != ':' || path[2] != '\\' ||
                !char.IsLetter(path[0]) || path.IndexOf(':',2) >= 0 || path.IndexOfAny(new[]{'*','?','"','\n','\r'}) >= 0) return false;
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            try
            {
                var full = Path.GetFullPath(path);
                if (!string.Equals(path, full, StringComparison.OrdinalIgnoreCase)) return false;
                foreach (var dir in new[]{ Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Microsoft", "Windows Defender") })
                {
                    if (!string.IsNullOrWhiteSpace(dir) && full.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    {
                        if(!network || !string.Equals(dir,Environment.GetFolderPath(Environment.SpecialFolder.Windows),StringComparison.OrdinalIgnoreCase)) return false;
                        var name=Path.GetFileName(full);
                        if(new[]{"svchost.exe","services.exe","lsass.exe","wininit.exe","winlogon.exe","smss.exe","csrss.exe","dwm.exe","spoolsv.exe","taskhostw.exe","fontdrvhost.exe","sihost.exe","dllhost.exe","rundll32.exe","msiexec.exe","explorer.exe","SecurityHealthService.exe","MpCmdRun.exe","MsMpEng.exe","System"}.Contains(name,StringComparer.OrdinalIgnoreCase)) return false;
                    }
                }
                return true;
            }
            catch { return false; }
        }
    }

    sealed class BlockRow
    {
        public string Path; public int Directions;
    }

    static class Firewall
    {
        const string Group = "ANIR PC - Application Blocks";
        const string Prefix = "ANIRPC-APP-v1-";
        static dynamic New(string prog) { return Activator.CreateInstance(Type.GetTypeFromProgID(prog, true)); }
        static string Key(string path)
        {
            using (var h = SHA256.Create()) return Prefix + BitConverter.ToString(h.ComputeHash(Encoding.Unicode.GetBytes(path.ToUpperInvariant()))).Replace("-", "");
        }
        public static List<BlockRow> List()
        {
            dynamic fw = New("HNetCfg.FwPolicy2");
            var result = new Dictionary<string, BlockRow>(StringComparer.OrdinalIgnoreCase);
            foreach (dynamic rule in fw.Rules)
            {
                if (!((string)rule.Name).StartsWith(Prefix, StringComparison.Ordinal) || (string)rule.Grouping != Group ||
                    (int)rule.Action != 0 || !(bool)rule.Enabled || string.IsNullOrEmpty((string)rule.ApplicationName)) continue;
                string path = rule.ApplicationName;
                int dir = rule.Direction;
                if ((dir != 1 && dir != 2) || (string)rule.Name != Key(path) + "-" + dir) continue;
                if (!result.TryGetValue(path, out var row)) result[path] = row = new BlockRow { Path=path };
                row.Directions |= dir;
            }
            return result.Values.OrderBy(r=>r.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }
        public static bool Active()
        {
            dynamic fw = New("HNetCfg.FwPolicy2");
            int active = fw.CurrentProfileTypes;
            if (active == 0 || (int)fw.LocalPolicyModifyState != 0) return false;
            foreach (int i in new[]{1,2,4}) if ((active & i) != 0 && !(bool)fw.FirewallEnabled[i]) return false;
            return true;
        }
        public static void Set(string path, bool block)
        {
            if (block && (!AppPath.Blockable(path) || !File.Exists(path))) throw new InvalidOperationException(Tr("اختار ملف تشغيل محلي غير تابع للنظام."));
            int old = List().FirstOrDefault(r=>string.Equals(r.Path,path,StringComparison.OrdinalIgnoreCase))?.Directions ?? 0;
            dynamic fw = New("HNetCfg.FwPolicy2");
            if (block && !Active()) throw new InvalidOperationException(Tr("جدار الحماية مش مفعّل لاتصالك أو سياسة الجهاز تمنع القواعد المحلية."));
            string key = Key(path);
            var added = new List<string>();
            try
            {
                foreach (int dir in new[]{1,2})
                {
                    string name = key + "-" + dir;
                    if (!block) { if ((old & dir) != 0) fw.Rules.Remove(name); continue; }
                    if ((old & dir) != 0) continue;
                    dynamic rule = New("HNetCfg.FWRule");
                    rule.Name = name;
                    rule.Description = "Managed by ANIR PC";
                    rule.Grouping = Group;
                    rule.ApplicationName = path;
                    rule.Protocol = 256;
                    rule.Direction = dir;
                    rule.Profiles = 7;
                    rule.Action = 0;
                    rule.Enabled = true;
                    fw.Rules.Add(rule);
                    added.Add(name);
                }
                int now = List().FirstOrDefault(r=>string.Equals(r.Path,path,StringComparison.OrdinalIgnoreCase))?.Directions ?? 0;
                if (now != (block ? 3 : 0)) throw new InvalidOperationException(Tr("القواعد ما ظهرتش بالحالة المطلوبة. حدّث القائمة."));
            }
            catch
            {
                foreach (var name in added) { try { fw.Rules.Remove(name); } catch { } }
                throw;
            }
        }
    }

    static class PS
    {
        static readonly string Shell = Path.Combine(Environment.SystemDirectory,"WindowsPowerShell", "v1.0", "powershell.exe");
        public static string Run(string script, string input = "")
        {
            var header = "$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; [Console]::OutputEncoding=[System.Text.UTF8Encoding]::new($false); ";
            var info = new ProcessStartInfo(Shell, "-NoLogo -NoProfile -NonInteractive -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(header+script))) {
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8, WorkingDirectory=Environment.SystemDirectory
            };
            info.EnvironmentVariables["ANIRPC_INPUT"] = input;
            var roots = new[]{"System32", "SysWOW64"}.Select(x=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),x,"WindowsPowerShell","v1.0","Modules"));
            info.EnvironmentVariables["PSModulePath"] = string.Join(";", roots);
            using (var p = Process.Start(info))
            {
                var read = p.StandardOutput.ReadToEndAsync(); var errors = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(90000))
                {
                    try { p.Kill(); p.WaitForExit(2000); } catch { }
                    throw new TimeoutException(Tr("ويندوز ما رجعش بنتيجة في الوقت المحدد. حدّث القائمة قبل إعادة المحاولة."));
                }
                var stdout = read.GetAwaiter().GetResult(); var stderr = errors.GetAwaiter().GetResult();
                if (p.ExitCode != 0) throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? Tr("ويندوز رفض العملية (")+p.ExitCode+")." : Regex.Replace(stderr.Trim(), "\x1B\\[[0-?]*[ -/]*[@-~]", ""));
                return stdout.TrimStart('\uFEFF').Trim();
            }
        }
    }

    static class Qos
    {
        public const string Name = "ANIRPC-Default-Upload-v1";
        const string Local = "$q = Get-NetQosPolicy | Where-Object Name -eq 'ANIRPC-Default-Upload-v1'; ";
        const string Active = "$q = Get-NetQosPolicy -PolicyStore ActiveStore | Where-Object Name -eq 'ANIRPC-Default-Upload-v1'; ";
        public static long Read(bool active = false)
        {
            string s = PS.Run((active ? Active : Local) + "if ($q) { [string]([uint64]$q.ThrottleRateAction) } else { '0' }");
            if (!long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) throw new InvalidOperationException(Tr("ويندوز ما رجعش بقيمة حد الإرسال."));
            return value;
        }
        internal static bool Matches(long target,long actual) => target == 0 ? actual == 0 : actual > 0 && Math.Abs(actual-target) <= 8192;
        public static bool Set(long bps)
        {
            if (bps != 0 && (bps < 64000 || bps > 1000000000)) throw new ArgumentOutOfRangeException(nameof(bps));
            PS.Run(Local + "$rate=[uint64]$env:ANIRPC_INPUT; " +
                "if ($rate -eq 0) { if ($q) { Remove-NetQosPolicy -Name $q.Name -Confirm:$false } } " +
                "elseif ($q) { Set-NetQosPolicy -Name $q.Name -ThrottleRateActionBitsPerSecond $rate | Out-Null } " +
                "else { New-NetQosPolicy -Name 'ANIRPC-Default-Upload-v1' -Default -ThrottleRateActionBitsPerSecond $rate | Out-Null }", bps.ToString(CultureInfo.InvariantCulture));
            long actual=Read();
            if (!Matches(bps,actual)) throw new InvalidOperationException(Tr("تعذّر التحقق إن ويندوز حفظ حد الإرسال. المطلوب: ")+bps+Tr(" / المحفوظ: ")+actual+Tr(" بت/ث."));
            try { return Matches(bps,Read(true)); } catch { return false; }
        }
    }

    sealed class InstalledRow
    {
        public string Name { get; set; }
        public string Detail { get; set; }
        public string Kind { get; set; }
        public string Command { get; set; }
        public string IconLocation { get; set; }
        public string InstallLocation { get; set; }
        public string Family { get; set; }
        public string FriendlyName { get; set; }
        public string LaunchId { get; set; }
        public string Id { get; set; }
        public bool Protected { get; set; }
    }

    static class Installed
    {
        const string Key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        const string Protect = "^(Microsoft\\.(WindowsStore|StorePurchaseApp|DesktopAppInstaller|Windows\\.SecHealthUI|SecHealthUI|AAD\\.BrokerPlugin|Windows\\.ShellExperienceHost|Windows\\.StartMenuExperienceHost|Windows\\.CloudExperienceHost|Windows\\.Search|Windows\\.Client\\..+|WindowsAppRuntime.*|MicrosoftEdge.*)|windows\\.immersivecontrolpanel)$";
        public static List<InstalledRow> Desktop(bool includeSystem=false)
        {
            var rows = new List<InstalledRow>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var hive in new[]{RegistryHive.LocalMachine, RegistryHive.CurrentUser})
            foreach (var view in new[]{RegistryView.Registry64, RegistryView.Registry32})
            using (var root = RegistryKey.OpenBaseKey(hive, view)) using (var uninstall = root.OpenSubKey(Key))
            {
                if (uninstall == null) continue;
                foreach (var id in uninstall.GetSubKeyNames())
                using (var key = uninstall.OpenSubKey(id))
                {
                    if (key == null || !includeSystem && Convert.ToString(key.GetValue("SystemComponent", 0)) == "1" || key.GetValue("ParentKeyName") != null || key.GetValue("ReleaseType") != null) continue;
                    string name = Convert.ToString(key.GetValue("DisplayName"));
                    string command = Convert.ToString(key.GetValue("UninstallString"));
                    if (string.IsNullOrWhiteSpace(name) || !seen.Add(name+"|"+id+"|"+command)) continue;
                    bool msi = Convert.ToString(key.GetValue("WindowsInstaller", 0)) == "1" && Guid.TryParseExact(id,"B",out _);
                    rows.Add(new InstalledRow { Name=name, Detail=Convert.ToString(key.GetValue("DisplayVersion")), Kind=msi?"MSI":"Win32", Id=id, Command=command, IconLocation=Convert.ToString(key.GetValue("DisplayIcon")), InstallLocation=Convert.ToString(key.GetValue("InstallLocation")) });
                }
            }
            return rows.OrderBy(r=>r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        const string Registered = " | Where-Object { @($_.PackageUserInformation | Where-Object InstallState -eq 'Installed').Count -gt 0 }";
        static string AppxRows(bool all) => "@(Get-AppxPackage " + (all ? "-AllUsers " : "") + "-PackageTypeFilter Main,Bundle | Where-Object { -not $_.IsResourcePackage -and -not $_.IsFramework }"+(all ? Registered : "")+" | ForEach-Object { " +
            "[pscustomobject]@{Name=$_.Name; Detail=[string]$_.Version; Kind='MSIX'; Id=$_.PackageFullName; Family=$_.PackageFamilyName; InstallLocation=$_.InstallLocation; Protected=[bool]($_.NonRemovable -or $_.Name -match '"+Protect+"') }} )";
        public static List<InstalledRow> Apps(bool all)
        {
            var json = PS.Run("$x=" + AppxRows(all) + "; ConvertTo-Json -InputObject @($x) -Compress");
            var serializer = new JavaScriptSerializer { MaxJsonLength=8*1024*1024 };
            var rows=(serializer.Deserialize<List<InstalledRow>>(json) ?? new List<InstalledRow>()).GroupBy(x=>x.Id).Select(g=>g.First());
            return rows.GroupBy(r=>r.Name+"|"+r.Detail,StringComparer.OrdinalIgnoreCase).SelectMany(g=>
                g.Any(IsBundle)?g.Where(IsBundle):g).OrderBy(r=>r.Name,StringComparer.OrdinalIgnoreCase).ToList();
        }
        static bool IsBundle(InstalledRow r) => r.Id.IndexOf("_~_",StringComparison.Ordinal) >= 0;
        public static void RemovePackage(InstalledRow r, bool all)
        {
            if (r.Protected) throw new InvalidOperationException(Tr("الحزمة دي محمية ومش ممكن تتشال من هنا."));
            string scope = all ? "-AllUsers " : "";
            string search = "Get-AppxPackage " + scope + "-PackageTypeFilter " + (IsBundle(r) ? "Bundle" : "Main") + " | Where-Object PackageFullName -eq $env:ANIRPC_INPUT" + (all ? Registered : "");
            PS.Run("$p = " + search + "; if (!$p) { throw 'Package not installed in this scope' }; " +
                "if ($p.NonRemovable -or $p.IsFramework -or $p.IsResourcePackage -or $p.Name -match '"+Protect+"') { throw 'Protected Windows package' }; " +
                "Remove-AppxPackage -Package $p.PackageFullName " + scope + "-Confirm:$false; if (" + search + ") { throw 'Windows still lists the package in this scope' }",r.Id);
        }
        [DllImport("shell32.dll", SetLastError=true, CharSet=CharSet.Unicode)] static extern IntPtr CommandLineToArgvW(string cmd, out int argc);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);
        static string Quote(string value)
        {
            return "\"" + Regex.Replace(Regex.Replace(value, "(\\\\*)\"", "$1$1\\\""), "(\\\\+)$", "$1$1") + "\"";
        }
        static void DesktopShell(string path, string args)
        {
            // Use the existing Explorer desktop's ShellDispatch, not the elevated process's token.
            dynamic windows = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"), true));
            object loc=0, root=Type.Missing;
            int hwnd;
            dynamic desktop = windows.FindWindowSW(ref loc, ref root, 8, out hwnd, 1);
            if (desktop == null || hwnd == 0) throw new InvalidOperationException(Tr("تعذّر فتح برنامج الإزالة بصلاحيات المستخدم العادي. استخدم إعدادات ويندوز."));
            desktop.Document.Application.ShellExecute(path,args,Path.GetDirectoryName(path),"open",1);
        }
        public static void StartDesktop(InstalledRow r)
        {
            if (r.Kind == "MSI" && Guid.TryParseExact(r.Id,"B",out var guid))
            {
                DesktopShell(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),"/x " + guid.ToString("B"));
                return;
            }
            if (r.Kind != "Win32" || string.IsNullOrWhiteSpace(r.Command)) throw new InvalidOperationException(Tr("مفيش برنامج إزالة مسجّل للتطبيق ده. افتح إعدادات ويندوز."));
            IntPtr argv = CommandLineToArgvW(Environment.ExpandEnvironmentVariables(r.Command),out int argc);
            if (argv == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var parts = Enumerable.Range(0,argc).Select(i=>Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv,i*IntPtr.Size))).ToArray();
                if (parts.Length == 0 || !AppPath.Safe(parts[0]) || !File.Exists(parts[0])) throw new InvalidOperationException(Tr("أمر الإزالة مش مسار واضح لبرنامج مستقل. استخدم إعدادات ويندوز."));
                DesktopShell(parts[0],string.Join(" ",parts.Skip(1).Select(Quote)));
            }
            finally { LocalFree(argv); }
        }
        public static void OpenSettings()
        {
            Process.Start(new ProcessStartInfo("ms-settings:appsfeatures") { UseShellExecute=true });
        }
    }
}
