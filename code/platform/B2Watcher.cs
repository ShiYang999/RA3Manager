using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Management;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CoronaPack {
    // Independent scheduler for third-party launchers that create the .game
    // process directly. It never runs early tasks. One instance per game root
    // survives Manager closing and exits when the deployed late queue is gone.
    internal sealed class B2Watcher {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct ProcessEntry {
            public uint Size,Usage,Pid;
            public IntPtr Heap;
            public uint Module,Threads,Parent;
            public int Priority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Exe;
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool Process32FirstW(SafeFileHandle handle,ref ProcessEntry entry);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool Process32NextW(SafeFileHandle handle,ref ProcessEntry entry);
        [DllImport("kernel32.dll")]
        static extern bool ProcessIdToSessionId(uint pid,out uint session);

        readonly string root,runtime,pidFile;
        readonly int selfPid;
        readonly long selfCreated;
        readonly uint sessionId;
        readonly string deployment;
        readonly object gate=new object();
        readonly Dictionary<string,Thread> workers=new Dictionary<string,Thread>(StringComparer.Ordinal);
        readonly HashSet<string> handled=new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> ignored=new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> seen=new HashSet<string>(StringComparer.Ordinal);
        Mutex singleton;
        ManagementEventWatcher listener;
        volatile bool stopping;

        B2Watcher(string game) {
            root=Path.GetFullPath(game).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            runtime=Path.Combine(root,"RA3Runtime");
            pidFile=Path.Combine(runtime,"Logs","B2Watcher.json");
            using(var me=Process.GetCurrentProcess()) {
                selfPid=me.Id;
                sessionId=(uint)me.SessionId;
            }
            string image;
            if(!ProcessFacts.TryRead(selfPid,out image,out selfCreated))
                throw new IOException("无法读取监听器进程创建时间");
            deployment=Sessions.Deployment(runtime);
        }

        void Log(string message) {
            try {
                string folder=Paths.Under(runtime,"Logs");
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder,"B2Watcher.log"),
                    DateTime.UtcNow.ToString("o")+" ["+selfPid+"] "+message+Environment.NewLine,Json.Utf8);
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        void WritePid() {
            try {
                Map info=new Map{{"schemaVersion",1},{"pid",selfPid},
                    {"created",selfCreated.ToString(CultureInfo.InvariantCulture)},{"gameRoot",root},
                    {"started",DateTime.UtcNow.ToString("o")}};
                Json.Save(pidFile,info);
            } catch(Exception e) { Log("pid file failed "+e.Message); }
        }
        void RemovePid() {
            try {
                if(!File.Exists(pidFile)) return;
                Map info=Json.Read(pidFile);
                if(info.Number("pid")==selfPid) File.Delete(pidFile);
            } catch(Exception) {}
        }
        static long ParseLong(string value) {
            long result;
            return Int64.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out result)?result:0;
        }
        static bool CandidateName(string name) {
            return !String.IsNullOrEmpty(name) &&
                name.StartsWith("ra3_",StringComparison.OrdinalIgnoreCase) &&
                name.EndsWith(".game",StringComparison.OrdinalIgnoreCase);
        }
        bool IsTarget(string image) {
            if(String.IsNullOrEmpty(image)) return false;
            try {
                string full=Path.GetFullPath(image);
                string name=Path.GetFileName(full);
                return Paths.Windows.Equals(Path.GetDirectoryName(full),Path.Combine(root,"Data")) &&
                    name.StartsWith("ra3_",StringComparison.OrdinalIgnoreCase) &&
                    Paths.Windows.Equals(Path.GetExtension(name),".game");
            } catch(Exception) { return false; }
        }
        bool ClaimOwnerAlive(Map claim) {
            int owner=claim.Number("ownerPid");
            long created=ParseLong(claim.Text("ownerCreated"));
            return owner>0 && created!=0 && ProcessFacts.Alive(owner,created);
        }
        bool HasLiveIntent(RuntimeIdentity identity,out string session) {
            session=null;
            foreach(var intent in Sessions.Intents(runtime)) {
                try {
                    if(intent.Text("deploymentId")!=deployment) continue;
                    if(!Paths.Windows.Equals(intent.Text("gameFile"),identity.GameFile)) continue;
                    int owner=intent.Number("ownerPid");
                    long created=ParseLong(intent.Text("ownerCreated"));
                    if(owner>0 && created!=0 && ProcessFacts.Alive(owner,created)) {
                        session=intent.Text("sessionId");
                        return true;
                    }
                    Sessions.RemoveIntent(runtime,intent.Text("sessionId"));
                } catch(Exception) {}
            }
            return false;
        }
        bool IsLauncherParent(int parent) {
            if(parent<=0 || parent==selfPid) return false;
            string image; long created;
            if(!ProcessFacts.TryRead(parent,out image,out created)) return false;
            return Paths.Windows.Equals(image,Path.Combine(root,"RA3.exe"));
        }
        void ConsiderClaim(Map claim,string key) {
            string state=claim.Text("state");
            if(state=="exited" || state=="obsolete") return;
            if(claim.Text("deploymentId")!=deployment) return;
            if(ClaimOwnerAlive(claim)) return;
            if(workers.ContainsKey(key) || handled.Contains(key)) return;
            int pid=claim.Number("pid");
            long created=ParseLong(claim.Text("created"));
            if(pid<=0 || created==0) return;
            handled.Add(key);
            ignored.Add(key);
            Thread thread=new Thread(new ThreadStart(delegate { Adopt(claim,key,pid,created); }));
            thread.IsBackground=true;
            workers[key]=thread;
            thread.Start();
        }
        void Consider(int pid,int parent) {
            string image; long created;
            if(!ProcessFacts.TryRead(pid,out image,out created)) return;
            if(!ProcessFacts.Alive(pid,created)) return;
            if(!IsTarget(image)) return;
            RuntimeIdentity identity=new RuntimeIdentity(image,pid,created);
            lock(gate) {
                if(stopping) return;
                string key=identity.Key;
                if(handled.Contains(key) || ignored.Contains(key) || workers.ContainsKey(key)) return;
                Map claim;
                bool found=false;
                try { found=Sessions.TryReadClaim(runtime,key,out claim); }
                catch(Exception e) {
                    if(seen.Add(key)) Log("claim unreadable "+key+" "+e.Message);
                    ignored.Add(key);
                    return;
                }
                if(found) {
                    if(seen.Add(key)) RuntimeLog.Write(runtime,claim.Text("sessionId"),
                        "external skip pid="+pid+" claimed owner="+claim.Text("source")+
                        " session="+claim.Text("sessionId"));
                    if(claim.Text("state")=="exited" || claim.Text("state")=="obsolete" ||
                       claim.Text("deploymentId")!=deployment) {
                        ignored.Add(key);
                        return;
                    }
                    if(!ClaimOwnerAlive(claim)) ConsiderClaim(claim,key);
                    return;
                }
                string intentSession;
                if(HasLiveIntent(identity,out intentSession)) {
                    if(seen.Add(key)) RuntimeLog.Write(runtime,intentSession,
                        "external deferred pid="+pid+" launcher_intent="+intentSession);
                    return;
                }
                if(IsLauncherParent(parent)) {
                    if(seen.Add(key)) Log("normal launcher parent gamePid="+pid+" parentPid="+parent);
                    ignored.Add(key);
                    return;
                }
                string session=Json.Id().Substring(0,16);
                Map made;
                bool claimed=false;
                try { claimed=Sessions.TryClaim(runtime,identity,deployment,"external",session,new List<Map>(),out made); }
                catch(Exception e) {
                    if(seen.Add(key)) Log("claim failed "+key+" "+e.Message);
                    ignored.Add(key);
                    return;
                }
                if(!claimed) {
                    Map winner;
                    try {
                        if(!Sessions.TryReadClaim(runtime,key,out winner)) {
                            ignored.Add(key);
                            return;
                        }
                    } catch(Exception e) {
                        if(seen.Add(key)) Log("claim race unreadable "+e.Message);
                        ignored.Add(key);
                        return;
                    }
                    if(seen.Add(key)) RuntimeLog.Write(runtime,winner.Text("sessionId"),
                        "external skip pid="+pid+" claimed owner="+winner.Text("source")+
                        " session="+winner.Text("sessionId"));
                    bool terminal=winner.Text("state")=="exited" || winner.Text("state")=="obsolete" ||
                        winner.Text("deploymentId")!=deployment;
                    if(terminal) ignored.Add(key);
                    else if(!ClaimOwnerAlive(winner)) {
                        ignored.Add(key);
                        ConsiderClaim(winner,key);
                    }
                    return;
                }
                handled.Add(key);
                Thread thread=new Thread(new ThreadStart(delegate { Schedule(identity,parent,session,key,made); }));
                thread.IsBackground=true;
                workers[key]=thread;
                thread.Start();
            }
        }
        void AdoptExisting() {
            foreach(var claim in Sessions.AllClaims(runtime)) {
                try {
                    string key=claim.Text("key");
                    if(String.IsNullOrEmpty(key) || claim.Text("deploymentId")!=deployment) continue;
                    string state=claim.Text("state");
                    if(state=="exited" || state=="obsolete" || ClaimOwnerAlive(claim)) continue;
                    lock(gate) {
                        if(ignored.Contains(key) || handled.Contains(key) || workers.ContainsKey(key)) continue;
                        ConsiderClaim(claim,key);
                    }
                } catch(Exception e) { Log("claim adopt failed "+e.Message); }
            }
        }
        void StartEvents() {
            try {
                listener=new ManagementEventWatcher(new WqlEventQuery(
                    "SELECT * FROM Win32_ProcessStartTrace WHERE SessionID = "+sessionId));
                listener.EventArrived+=OnEvent;
                listener.Start();
                Log("process start events active");
            } catch(Exception e) {
                Log("process start events unavailable "+e.Message);
                if(listener!=null) {
                    try { listener.Stop(); } catch(Exception) {}
                    listener.Dispose();
                    listener=null;
                }
            }
        }
        void OnEvent(object sender,EventArrivedEventArgs args) {
            try {
                using(var e=args.NewEvent) {
                    if(Convert.ToUInt32(e["SessionID"])!=sessionId) return;
                    int pid=Convert.ToInt32(e["ProcessID"]);
                    int parent=Convert.ToInt32(e["ParentProcessID"]);
                    string name=Path.GetFileName(Convert.ToString(e["ProcessName"]));
                    if(CandidateName(name)) Consider(pid,parent);
                }
            } catch(Exception e) { Log("process event failed "+e.Message); }
        }
        void Snapshot() {
            var entries=new List<ProcessEntry>();
            using(var handle=CreateToolhelp32Snapshot(2,0)) {
                if(handle.IsInvalid) return;
                var entry=new ProcessEntry{Size=(uint)Marshal.SizeOf(typeof(ProcessEntry))};
                if(!Process32FirstW(handle,ref entry)) return;
                do {
                    uint sid;
                    if(entry.Pid>0 && entry.Pid!=(uint)selfPid && CandidateName(entry.Exe) &&
                       ProcessIdToSessionId(entry.Pid,out sid) && sid==sessionId) entries.Add(entry);
                } while(Process32NextW(handle,ref entry));
            }
            foreach(var entry in entries) Consider((int)entry.Pid,(int)entry.Parent);
        }
        void Poll() {
            while(!stopping) {
                if(!Sessions.HasLate(runtime)) {
                    stopping=true;
                    Log("runtime deployment removed");
                    break;
                }
                try { Snapshot(); }
                catch(Exception e) { Log("process snapshot failed "+e.Message); }
                Thread.Sleep(400);
            }
            while(true) {
                int count;
                lock(gate) count=workers.Count;
                if(count==0) break;
                Thread.Sleep(200);
            }
        }
        static string Arguments(string commandLine,string file) {
            string text=commandLine.TrimStart();
            if(text.StartsWith("\"")) {
                int end=text.IndexOf('"',1);
                if(end>=0) return text.Substring(end+1).TrimStart();
            }
            if(text.Length>=file.Length &&
               text.Substring(0,file.Length).Equals(file,StringComparison.OrdinalIgnoreCase))
                return text.Substring(file.Length).TrimStart();
            int space=text.IndexOf(' ');
            return space<0?"":text.Substring(space+1).TrimStart();
        }
        static string Option(string arguments,string name) {
            var match=Regex.Match(arguments,@"(?:^|\s)"+Regex.Escape(name)+
                @"\s+(?:""([^""]*)""|([^\s""]+))",RegexOptions.IgnoreCase);
            if(!match.Success) return null;
            return match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value;
        }
        string CommandLine(int pid) {
            try {
                using(var search=new ManagementObjectSearcher(
                    "SELECT CommandLine FROM Win32_Process WHERE ProcessId = "+pid))
                using(var results=search.Get())
                foreach(ManagementObject item in results) using(item) {
                    object value=item["CommandLine"];
                    return value==null?null:Convert.ToString(value);
                }
            } catch(Exception e) { Log("command line unavailable pid="+pid+" "+e.Message); }
            return null;
        }
        Map BuildLaunch(RuntimeIdentity identity,out string missing) {
            Map launch=new Map{{"gameFile",identity.GameFile},{"arguments",""}};
            var absent=new List<string>();
            string commandLine=CommandLine(identity.Pid);
            if(commandLine==null) {
                absent.Add("arguments");
                absent.Add("mod");
                absent.Add("replay");
            } else {
                string arguments=Arguments(commandLine,identity.GameFile);
                launch["arguments"]=arguments;
                string mod=Option(arguments,"-modConfig");
                string replay=Option(arguments,"-replayGame");
                if(mod!=null) launch["mod"]=mod; else absent.Add("mod");
                if(replay!=null) launch["replay"]=replay; else absent.Add("replay");
            }
            missing=String.Join(",",absent.ToArray());
            return launch;
        }
        void Schedule(RuntimeIdentity identity,int parent,string session,string key,Map claim) {
            RuntimeExecution exec=null;
            try {
                string missing;
                Map launch=BuildLaunch(identity,out missing);
                exec=new RuntimeExecution(runtime,session,launch,identity.Pid,"external");
                exec.AdoptClaim(claim,key);
                exec.Log("begin "+session+" "+exec.Config.Text("deploymentId")+" "+identity.GameFile+
                    " source=external pid="+identity.Pid+" created="+identity.Created);
                exec.Log("discovered "+identity.Pid+" "+identity.Created+" source=external parent="+parent);
                if(missing.Length>0) exec.Log("launch missing "+missing);
                exec.Log("schedule owner=external session="+session+" pid="+identity.Pid+" game="+
                    identity.GameFile+" created="+identity.Created);
                exec.Alive=delegate { return ProcessFacts.Alive(identity.Pid,identity.Created); };
                if(!exec.Alive()) {
                    exec.Skip("late","game_exited_before_schedule");
                    exec.SetClaimState("exited");
                    exec.Log("end");
                    return;
                }
                exec.Run("late");
                exec.SetClaimState("late_done");
                while(ProcessFacts.Alive(identity.Pid,identity.Created)) Thread.Sleep(250);
                exec.Log("game exited "+identity.Pid+" "+identity.Created);
                exec.RunCleanup(false);
                exec.Log("end");
            } catch(Exception e) {
                RuntimeLog.Write(runtime,session,"session failed "+e.Message);
                if(exec!=null) {
                    try {
                        while(ProcessFacts.Alive(identity.Pid,identity.Created)) Thread.Sleep(250);
                        exec.Log("game exited "+identity.Pid+" "+identity.Created);
                        exec.RunCleanup(false);
                        exec.Log("end");
                    } catch(Exception cleanupError) {
                        RuntimeLog.Write(runtime,session,"cleanup failed "+cleanupError.Message);
                    }
                } else {
                    try {
                        Map pending;
                        if(Sessions.TryReadClaim(runtime,key,out pending)) {
                            pending["state"]="exited";
                            Sessions.SaveClaim(runtime,key,pending);
                        }
                    } catch(Exception) {}
                }
            } finally { lock(gate) { workers.Remove(key); } }
        }
        void Adopt(Map claim,string key,int pid,long created) {
            string session=claim.Text("sessionId");
            RuntimeExecution exec=null;
            try {
                Map launch=new Map{{"gameFile",claim.Text("gameFile")},{"arguments",""}};
                exec=new RuntimeExecution(runtime,session,launch,pid,claim.Text("source"));
                exec.AdoptClaim(claim,key);
                RuntimeLog.Write(runtime,session,"adopt pid="+pid+" session="+session+
                    " source="+claim.Text("source")+" owner="+claim.Number("ownerPid"));
                while(ProcessFacts.Alive(pid,created)) Thread.Sleep(250);
                RuntimeLog.Write(runtime,session,"game exited "+pid+" "+created);
                exec.RunCleanup(true);
                RuntimeLog.Write(runtime,session,"end");
            } catch(Exception e) {
                RuntimeLog.Write(runtime,session,"adopt failed "+e.Message);
                try { if(exec!=null) exec.SetClaimState("exited"); } catch(Exception) {}
            } finally { lock(gate) { workers.Remove(key); } }
        }
        int Run() {
            if(String.IsNullOrEmpty(deployment) || !Sessions.HasLate(runtime)) {
                Log("runtime deployment has no B2 tasks");
                return 0;
            }
            bool owns;
            singleton=new Mutex(true,"Local\\RA3RuntimeB2-"+
                ProcessFacts.Hash(root.ToUpperInvariant()).Substring(0,16),out owns);
            if(!owns) {
                Log("another listener already owns "+root);
                singleton.Dispose();
                singleton=null;
                return 0;
            }
            try {
                WritePid();
                Log("start root="+root);
                AdoptExisting();
                StartEvents();
                Poll();
                Log("stop");
                return 0;
            } finally {
                if(listener!=null) {
                    listener.EventArrived-=OnEvent;
                    try { listener.Stop(); } catch(Exception) {}
                    listener.Dispose();
                    listener=null;
                }
                RemovePid();
                if(singleton!=null) {
                    try { singleton.ReleaseMutex(); } catch(Exception) {}
                    singleton.Dispose();
                    singleton=null;
                }
            }
        }
        static int Main(string[] args) {
            string root=null;
            if(args.Length==0) {
                string baseDir=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
                root=Path.GetDirectoryName(baseDir);
            } else if(args.Length==2 && args[0]=="--game") {
                root=args[1];
            } else if(args.Length==1 && args[0].StartsWith("--game=",StringComparison.Ordinal)) {
                root=args[0].Substring(7);
            } else return 2;
            B2Watcher watcher=null;
            try {
                watcher=new B2Watcher(root);
                return watcher.Run();
            } catch(Exception e) {
                if(watcher!=null) watcher.Log("fatal "+e.Message);
                return 1;
            }
        }
    }
}
