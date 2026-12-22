using Microsoft.Win32;

namespace AnirPC
{
    static class Preferences
    {
        const string Key=@"SOFTWARE\ANIR PC\Appearance";
        public static bool Dark {get;private set;}=true;
        public static bool Arabic {get;private set;}=true;
        public static void Read()
        {
            try { using(var key=Registry.CurrentUser.OpenSubKey(Key)) { Dark=(string)key?.GetValue("Theme")!="Light"; Arabic=(string)key?.GetValue("Language")!="English"; } }
            catch { Dark=true; Arabic=true; }
        }
        public static void Save(bool dark,bool ar)
        {
            using(var key=Registry.CurrentUser.CreateSubKey(Key)) { key.SetValue("Theme",dark?"Dark":"Light"); key.SetValue("Language",ar?"Arabic":"English"); }
        }
        public static void Preview(bool dark,bool ar) { Dark=dark; Arabic=ar; }
    }
}
