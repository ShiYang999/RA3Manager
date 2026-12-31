using System;
using System.IO;
using System.Diagnostics;
using System.Collections.Generic;
using Microsoft.Win32;

namespace CoronaPack {
    // Manager-side control for the independent B2 listener. The listener keeps
    // running after Manager closes; a per-user Run entry restores it at logon.
    internal static class RuntimeWatch {
        public static string RegistryPath=@"Software\Microsoft\Windows\CurrentVersion\Run";
        public static string ExePath(string game) { return Path.Combine(game,"RA3Runtime","B2Watcher.exe"); }
        public static string PidFile(string game) { return Path.Combine(game,"RA3Runtime","Logs","B2Watcher.json"); }
        public static string ValueName(string game) {
            string root=Path.GetFullPath(game).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar).ToUpperInvariant();
            return "RA3Manager-Runtime-"+ProcessFacts.Hash(root).Substring(0,16);
        }
        public static bool HasLate(string game) { return Sessions.HasLate(Path.Combine(game,"RA3Runtime")); }
        public static void Refresh(string game) {
            bool late=HasLate(game);
            if(late) { EnsureStartup(game,true); Start(game); }
            else { Stop(game); EnsureStartup(game,false); }
        }
        public static void Start(string game) {
            try {
                string exe=ExePath(game);
                if(!File.Exists(exe) || Running(game)) return;
                Process.Start(new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=game});
            } catch(Exception e) { Engine.Log("B2 listener start failed: "+e.Message); }
        }
        public static void Stop(string game) {
            string exe=ExePath(game);
            try {
                string file=PidFile(game);
                if(File.Exists(file)) {
                    Map info=Json.Read(file);
                    int pid=info.Number("pid");
                    long created=Parse(info.Text("created"));
                    if(pid>0 && ProcessFacts.Alive(pid,created) && Matches(pid,exe)) Kill(pid);
                }
            } catch(Exception) {}
            try {
                foreach(var proc in Process.GetProcessesByName("B2Watcher")) using(proc) {
                    try {
                        string image; long created;
                        if(ProcessFacts.TryRead(proc.Id,out image,out created) && Paths.Windows.Equals(image,exe)) Kill(proc.Id);
                    } catch(Exception) {}
                }
            } catch(Exception) {}
            try {
                string file=PidFile(game);
                if(File.Exists(file)) File.Delete(file);
            } catch(Exception) {}
        }
        static bool Running(string game) {
            string exe=ExePath(game);
            try {
                string file=PidFile(game);
                if(File.Exists(file)) {
                    Map info=Json.Read(file);
                    int pid=info.Number("pid");
                    long created=Parse(info.Text("created"));
                    if(pid>0 && ProcessFacts.Alive(pid,created) && Matches(pid,exe)) return true;
                }
            } catch(Exception) {}
            try {
                foreach(var proc in Process.GetProcessesByName("B2Watcher")) using(proc) {
                    try {
                        string image; long created;
                        if(ProcessFacts.TryRead(proc.Id,out image,out created) && Paths.Windows.Equals(image,exe)) return true;
                    } catch(Exception) {}
                }
            } catch(Exception) {}
            return false;
        }
        static bool Matches(int pid,string exe) {
            string image; long created;
            return ProcessFacts.TryRead(pid,out image,out created) && Paths.Windows.Equals(image,exe);
        }
        static long Parse(string text) {
            long value;
            return Int64.TryParse(text,out value)?value:0;
        }
        static void Kill(int pid) {
            try {
                using(var proc=Process.GetProcessById(pid)) {
                    if(proc.HasExited) return;
                    proc.Kill();
                    proc.WaitForExit(3000);
                }
            } catch(Exception) {}
        }
        public static void EnsureStartup(string game,bool enabled) {
            try {
                using(var key=Registry.CurrentUser.CreateSubKey(RegistryPath)) {
                    if(key==null) return;
                    string name=ValueName(game);
                    if(enabled) key.SetValue(name,"\""+ExePath(game)+"\"",RegistryValueKind.String);
                    else key.DeleteValue(name,false);
                }
            } catch(Exception e) { Engine.Log("B2 listener startup entry failed: "+e.Message); }
        }
    }
}
