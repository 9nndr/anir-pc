using static AnirPC.I18n;
using static AnirPC.I18n;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml.Linq;

namespace AnirPC
{
    sealed class CatalogRow
    {
        public string Name, Path, Family, Sid, Kind, Icon;
        public int Directions;
        public bool CanBlock;
    }
    static class AppCatalog
    {
        sealed class StartApp { public string Name {get;set;} public string AppID {get;set;} }
        [DllImport("userenv.dll",CharSet=CharSet.Unicode)] static extern int DeriveAppContainerSidFromAppContainerName(string name,out IntPtr sid);
        [DllImport("advapi32.dll")] static extern IntPtr FreeSid(IntPtr sid);
        public static string PackageSid(string family)
        {
            if(string.IsNullOrWhiteSpace(family)||!Regex.IsMatch(family,@"^[a-zA-Z0-9.\-_]{4,150}$")) return null;
            int hr=DeriveAppContainerSidFromAppContainerName(family,out var p);
            if(hr!=0||p==IntPtr.Zero) return null;
            try { return new SecurityIdentifier(p).Value; } finally { FreeSid(p); }
        }
        static string FindDesktopExe(InstalledRow r,Dictionary<string,string> shortcuts)
        {
            if(shortcuts.TryGetValue(r.Name,out var path)&&AppPath.Blockable(path)&&File.Exists(path)) return path;
            string icon=AppIcons.LocalIconPath(r.IconLocation);
            if (AppPath.Blockable(icon) && File.Exists(icon) && !Regex.IsMatch(Path.GetFileName(icon),"unins|install|setup|update|repair",RegexOptions.IgnoreCase))
            {
                string location=r.InstallLocation?.Trim('"',' ','\\');
                string a=Regex.Replace(r.Name.ToLowerInvariant(),"[^a-z0-9]","");
                string b=Regex.Replace(Path.GetFileNameWithoutExtension(icon).ToLowerInvariant(),"[^a-z0-9]","");
                if((b.Length>=3&&a.StartsWith(b))||(!string.IsNullOrEmpty(location)&&icon.StartsWith(location+"\\",StringComparison.OrdinalIgnoreCase))) return icon;
            }
            return null;
        }
        static Dictionary<string,string> Shortcuts()
        {
            var result=new Dictionary<string,string>(StringComparer.CurrentCultureIgnoreCase);
            Type t=Type.GetTypeFromProgID("WScript.Shell"); if(t==null) return result;
            dynamic ws=Activator.CreateInstance(t);
            try
            {
                foreach(var folder in new[]{Environment.SpecialFolder.Programs,Environment.SpecialFolder.CommonPrograms})
                {
                    string root=Environment.GetFolderPath(folder);
                    if(!Directory.Exists(root)) continue;
                    var queue=new Queue<string>(); queue.Enqueue(root); int count=0;
                    while(queue.Count>0&&count<1400)
                    {
                        var dir=queue.Dequeue();
                        try
                        {
                            foreach(string sub in Directory.EnumerateDirectories(dir)) if((File.GetAttributes(sub)&FileAttributes.ReparsePoint)==0) queue.Enqueue(sub);
                            foreach(string file in Directory.EnumerateFiles(dir,"*.lnk"))
                            {
                                if(++count>1400) break;
                                dynamic link=null;
                                try
                                {
                                    link=ws.CreateShortcut(file); string path=link.TargetPath;
                                    if(AppPath.Blockable(path)&&File.Exists(path)) result[Path.GetFileNameWithoutExtension(file)]=path;
                                }
                                catch(COMException) { }
                                finally { if(link!=null&&Marshal.IsComObject(link)) Marshal.ReleaseComObject(link); }
                            }
                        }
                        catch(Exception e) when(e is IOException||e is UnauthorizedAccessException) { }
                    }
                }
            }
            finally { if(Marshal.IsComObject(ws)) Marshal.ReleaseComObject(ws); }
            return result;
        }
        public static string AppIcon(InstalledRow r)
        {
            if(r.Kind!="MSIX") return r.IconLocation;
            return string.IsNullOrWhiteSpace(r.LaunchId)?PackageLogo(r.InstallLocation):"shell:AppsFolder\\"+r.LaunchId;
        }
        static string PackageLogo(string folder)
        {
            if(string.IsNullOrWhiteSpace(folder)||!AppIcons.Local(folder)) return null;
            try
            {
                var root=XDocument.Load(Path.Combine(folder,"AppxManifest.xml"),LoadOptions.None);
                var values=root.Descendants().Where(x=>x.Name.LocalName=="VisualElements").SelectMany(x=>x.Attributes()).Where(a=>a.Name.LocalName=="Square44x44Logo"||a.Name.LocalName=="SmallLogo").Select(a=>a.Value)
                    .Concat(root.Descendants().Where(e=>e.Name.LocalName=="Logo").Select(e=>e.Value));
                foreach(var value in values)
                {
                    if(Path.IsPathRooted(value)) continue;
                    string p=Path.GetFullPath(Path.Combine(folder,value));
                    if(!p.StartsWith(folder.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)) continue;
                    if(File.Exists(p)) return p;
                    string parent=Path.GetDirectoryName(p), prefix=Path.GetFileNameWithoutExtension(p);
                    if(Directory.Exists(parent))
                    {
                        string candidate=Directory.EnumerateFiles(parent,prefix+".*.png").OrderBy(x=>x.IndexOf("targetsize-24",StringComparison.OrdinalIgnoreCase)>=0?0:1).FirstOrDefault();
                        if(candidate!=null) return candidate;
                    }
                }
            }
            catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is ArgumentException||e is System.Xml.XmlException) { }
            return null;
        }
        public static void SetStartData(List<InstalledRow> list)
        {
            try
            {
                string json=PS.Run("ConvertTo-Json -InputObject @(Get-StartApps) -Compress");
                var names=new JavaScriptSerializer().Deserialize<StartApp[]>(json)??new StartApp[0];
                var map=names.Where(x=>x.AppID?.IndexOf('!')>0).GroupBy(x=>x.AppID.Split('!')[0],StringComparer.OrdinalIgnoreCase).ToDictionary(x=>x.Key,x=>x.First(),StringComparer.OrdinalIgnoreCase);
                foreach(var r in list.Where(r=>r.Kind=="MSIX"&&!string.IsNullOrEmpty(r.Family))) if(map.TryGetValue(r.Family,out var a)) { r.LaunchId=a.AppID; if(!string.IsNullOrWhiteSpace(a.Name)) r.FriendlyName=a.Name; }
            }
            catch { }
        }
        public static List<CatalogRow> Load(List<ProcRow> processes,bool admin)
        {
            var map=new Dictionary<string,CatalogRow>(StringComparer.OrdinalIgnoreCase);
            void Put(CatalogRow row)
            {
                string id=row.Family!=null?"pkg:"+row.Family:!string.IsNullOrWhiteSpace(row.Path)?row.Path:row.Kind+"|"+row.Name;
                if(!map.TryGetValue(id,out var old)) map.Add(id,row);
                else { old.Directions|=row.Directions; if(!string.IsNullOrWhiteSpace(row.Icon)) old.Icon=row.Icon; }
            }
            var shortcuts=Shortcuts();
            foreach(var r in Installed.Desktop(true))
            {
                string path=FindDesktopExe(r,shortcuts);
                Put(new CatalogRow {Name=r.Name,Path=path,Icon=r.IconLocation??path,Kind=Tr("برنامج مثبّت"),CanBlock=path!=null});
            }
            foreach(var item in shortcuts)
                Put(new CatalogRow {Name=item.Key,Path=item.Value,Icon=item.Value,Kind=Tr("قائمة ابدأ"),CanBlock=true});
            foreach(var p in processes)
                Put(new CatalogRow {Name=p.Name,Path=p.Path,Icon=p.Path,Kind=p.SessionKind==Tr("النظام / جلسة أخرى")||!AppPath.Safe(p.Path)?Tr("عملية نظام / مشتركة"):Tr("عملية شغّالة"),
                    CanBlock=AppPath.Blockable(p.Path)&&File.Exists(p.Path)});
            var packages=new List<InstalledRow>();
            try { packages=Installed.Apps(admin); } catch { try { packages=Installed.Apps(false); } catch { } }
            SetStartData(packages);
            foreach(var p in packages)
            {
                if(string.IsNullOrWhiteSpace(p.Family)) continue;
                string sid=PackageSid(p.Family);
                bool networkProtected=Regex.IsMatch(p.Family,"(SecHealth|BrokerPlugin|ShellExperience|StartMenuExperience|Windows\\.Client|immersivecontrolpanel|LockApp|CloudExperience)",RegexOptions.IgnoreCase);
                Put(new CatalogRow {Name=p.FriendlyName??p.Name,Family=p.Family,Sid=sid,Kind=p.Protected?Tr("حزمة نظام"):Tr("حزمة ويندوز"),Icon=AppIcon(p),CanBlock=sid!=null&&!networkProtected});
            }
            try
            {
                foreach(var b in Firewall.List()) Put(new CatalogRow {Name=Path.GetFileNameWithoutExtension(b.Path),Path=b.Path,Icon=b.Path,Kind=Tr("قاعدة محفوظة"),Directions=b.Directions,CanBlock=AppPath.Blockable(b.Path)&&File.Exists(b.Path)});
            }
            catch { }
            if(admin) try
            {
                var blocked=PackageFirewall.ReadAll();
                foreach(var row in map.Values.Where(r=>r.Sid!=null)) if(blocked.TryGetValue(row.Sid,out var dirs)) row.Directions=dirs;
                foreach(var b in blocked.Where(b=>!map.Values.Any(r=>string.Equals(r.Sid,b.Key,StringComparison.OrdinalIgnoreCase))))
                    Put(new CatalogRow { Name=b.Key,Family=b.Key,Sid=b.Key,Kind=Tr("قاعدة لحزمة مش موجودة"),Directions=b.Value });
            }
            catch { }
            return map.Values.OrderByDescending(r=>r.Directions>0).ThenBy(r=>r.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }
    sealed class AppIcons : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)] struct SI { public int Width,Height; }
        [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IImages
        { [PreserveSig] int GetImage(SI size,int flags,out IntPtr bitmap); }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string name,IntPtr bind,ref Guid iid,[MarshalAs(UnmanagedType.Interface)] out IImages item);
        [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern uint ExtractIconEx(string path,int index,IntPtr[] large,IntPtr[] small,uint count);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);
        readonly Dictionary<string,Image> cache=new Dictionary<string,Image>(StringComparer.OrdinalIgnoreCase);
        readonly Image fallback=SystemIcons.Application.ToBitmap();
        public static bool Local(string path)
        {
            try { return !string.IsNullOrWhiteSpace(path)&&path.Length>=3&&path[1]==':'&&path[2]=='\\'&&new DriveInfo(path.Substring(0,3)).DriveType==DriveType.Fixed; }
            catch { return false; }
        }
        public static string LocalIconPath(string spec)
        {
            if(string.IsNullOrWhiteSpace(spec)) return null;
            string s=Regex.Replace(Environment.ExpandEnvironmentVariables(spec.Trim()),@",\s*-?\d+\s*$","").Trim().Trim('"');
            return Local(s)?s:null;
        }
        public Image Get(string spec)
        {
            if(string.IsNullOrWhiteSpace(spec)) return fallback;
            if(cache.TryGetValue(spec,out var existing)) return existing;
            if(cache.Count>=1400) return fallback;
            Image found=null;
            try
            {
                if(spec.StartsWith("shell:AppsFolder\\",StringComparison.OrdinalIgnoreCase))
                {
                    Guid iid=typeof(IImages).GUID;
                    if(SHCreateItemFromParsingName(spec,IntPtr.Zero,ref iid,out var shell)==0&&shell!=null)
                    {
                        try { if(shell.GetImage(new SI{Width=24,Height=24},4,out var h)==0&&h!=IntPtr.Zero) try { using(var raw=Image.FromHbitmap(h)) found=new Bitmap(raw,24,24); } finally { DeleteObject(h); } }
                        finally { Marshal.ReleaseComObject(shell); }
                    }
                }
                else
                {
                    string path=LocalIconPath(spec); if(path!=null&&File.Exists(path))
                    {
                        string ext=Path.GetExtension(path).ToLowerInvariant();
                        if(ext==".png"||ext==".jpg") { using(var raw=Image.FromFile(path)) found=new Bitmap(raw,24,24); }
                        else if(ext==".ico") { using(var ico=new Icon(path,24,24)) found=ico.ToBitmap(); }
                        else if(ext==".dll"||ext==".exe")
                        {
                            int index=0; var match=Regex.Match(spec,@",\s*(-?\d+)\s*$"); if(match.Success) int.TryParse(match.Groups[1].Value,out index);
                            var handles=new IntPtr[1]; ExtractIconEx(path,index,null,handles,1);
                            if(handles[0]!=IntPtr.Zero) try { using(var clone=(Icon)Icon.FromHandle(handles[0]).Clone()) found=clone.ToBitmap(); } finally { DestroyIcon(handles[0]); }
                        }
                    }
                }
            }
            catch { }
            return cache[spec]=found??fallback;
        }
        public void Dispose() { foreach(var item in cache.Values.Where(x=>x!=fallback)) item.Dispose(); cache.Clear(); fallback.Dispose(); }
    }
}
