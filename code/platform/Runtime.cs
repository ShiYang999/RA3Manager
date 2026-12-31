using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Diagnostics;
using System.Globalization;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace CoronaPack {
    // Read-only process facts used by both launch entries. The creation time is
    // part of a session identity so a reused PID never inherits an older claim.
    internal static class ProcessFacts {
        const uint QueryLimited=0x1000;
        const uint Synchronize=0x00100000;
        [StructLayout(LayoutKind.Sequential)]
        struct FileTime { public uint Low,High; }
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetExitCodeProcess(IntPtr process,out uint code);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetProcessTimes(IntPtr process,out FileTime creation,out FileTime exit,out FileTime kernel,out FileTime user);
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
        static extern bool QueryFullProcessImageNameW(IntPtr process,uint flags,StringBuilder name,ref uint size);

        static long Created(IntPtr handle) {
            FileTime creation,exit,kernel,user;
            if(!GetProcessTimes(handle,out creation,out exit,out kernel,out user)) return 0;
            return ((long)creation.High<<32)|creation.Low;
        }
        static string Image(IntPtr handle) {
            var name=new StringBuilder(32768);
            uint size=(uint)name.Capacity;
            if(!QueryFullProcessImageNameW(handle,0,name,ref size)) return null;
            return name.ToString(0,(int)size);
        }
        public static bool TryRead(int pid,out string image,out long created) {
            image=null; created=0;
            if(pid<=0) return false;
            IntPtr handle=OpenProcess(QueryLimited,false,pid);
            if(handle==IntPtr.Zero) return false;
            try {
                created=Created(handle);
                if(created==0) return false;
                image=Image(handle);
                return image!=null;
            } finally { CloseHandle(handle); }
        }
        // Access denied is not proof of exit. It is safer to keep a claim than
        // to let a second entry adopt it while the owner is still unavailable.
        public static bool Alive(int pid,long created) {
            if(pid<=0 || created==0) return false;
            IntPtr handle=OpenProcess(QueryLimited|Synchronize,false,pid);
            if(handle==IntPtr.Zero) {
                if(Marshal.GetLastWin32Error()!=5) return false;
                // A different integrity level may deny SYNCHRONIZE but still
                // allow the query access needed to compare the creation time.
                IntPtr query=OpenProcess(QueryLimited,false,pid);
                if(query==IntPtr.Zero) return Marshal.GetLastWin32Error()==5;
                try {
                    long actual=Created(query);
                    if(actual!=created) return false;
                    uint code;
                    if(GetExitCodeProcess(query,out code)) return code==259;
                    return true;
                } finally { CloseHandle(query); }
            }
            try {
                long actual=Created(handle);
                if(actual==0 || actual!=created) return false;
                return WaitForSingleObject(handle,0)==258;
            } finally { CloseHandle(handle); }
        }
        public static string Hash(string text) {
            using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").ToLowerInvariant();
        }
        public static int CurrentPid() {
            using(var me=Process.GetCurrentProcess()) return me.Id;
        }
    }

    internal sealed class RuntimeIdentity {
        public readonly string GameFile,Key;
        public readonly int Pid;
        public readonly long Created;
        internal RuntimeIdentity(string gameFile,int pid,long created) {
            GameFile=Path.GetFullPath(gameFile); Pid=pid; Created=created;
            Key=ProcessFacts.Hash("RA3RuntimeSession|"+GameFile.ToUpperInvariant()+"|"+
                pid.ToString(CultureInfo.InvariantCulture)+"|"+created.ToString(CultureInfo.InvariantCulture));
        }
        public static bool TryRead(int pid,string expected,out RuntimeIdentity identity,out string error) {
            identity=null; error="";
            string image; long created;
            if(!ProcessFacts.TryRead(pid,out image,out created)) {
                error="无法读取进程信息";
                return false;
            }
            if(expected!=null) {
                string full=Path.GetFullPath(expected);
                if(!Paths.Windows.Equals(full,image)) {
                    error="游戏程序路径不符 "+image;
                    return false;
                }
            }
            identity=new RuntimeIdentity(image,pid,created);
            return true;
        }
    }

    internal static class RuntimeLog {
        public static void Write(string runtime,string session,string message) {
            try {
                string folder=Paths.Under(runtime,"Logs/"+session);
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder,"session.log"),
                    DateTime.UtcNow.ToString("o")+" "+message+Environment.NewLine,Json.Utf8);
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
    }

    // Claims and launcher intents live under RA3Runtime/Sessions. A claim is
    // created with a create-only move, so exactly one scheduler can own a game.
    internal static class Sessions {
        public static Map ReadRuntime(string runtime) {
            Map raw=Json.Read(Paths.Under(runtime,"runtime.json"));
            int version=Contract.SchemaVersion(raw);
            Json.Check(version==1 || version==2,"不支持的运行清单版本");
            return Contract.Validate("runtime",raw,version);
        }
        public static bool HasLate(string runtime) {
            try { return ReadRuntime(runtime).Rows("late").Any(); }
            catch(Exception) { return false; }
        }
        public static string Deployment(string runtime) {
            try { return ReadRuntime(runtime).Text("deploymentId"); }
            catch(Exception) { return ""; }
        }
        public static string Folder(string runtime,string key) {
            return Paths.Under(runtime,"Sessions/"+key);
        }
        public static string ClaimFile(string runtime,string key) {
            return Paths.Under(Folder(runtime,key),"claim.json");
        }
        public static bool TryReadClaim(string runtime,string key,out Map claim) {
            claim=null;
            string file=ClaimFile(runtime,key);
            if(!File.Exists(file)) return false;
            claim=Json.Read(file);
            return true;
        }
        static string OwnerCreated() {
            using(var me=Process.GetCurrentProcess()) {
                string image; long created;
                if(!ProcessFacts.TryRead(me.Id,out image,out created)) return "0";
                return created.ToString(CultureInfo.InvariantCulture);
            }
        }
        public static bool TryClaim(string runtime,RuntimeIdentity identity,string deploymentId,string source,string session,
                IEnumerable<Map> cleanup,out Map claim) {
            claim=null;
            var items=new List<Map>();
            if(cleanup!=null) foreach(var item in cleanup) items.Add(item.Clone());
            Map doc=new Map{
                {"schemaVersion",1},{"key",identity.Key},{"gameFile",identity.GameFile},{"pid",identity.Pid},
                {"created",identity.Created.ToString(CultureInfo.InvariantCulture)},{"deploymentId",deploymentId},
                {"source",source},{"sessionId",session},{"ownerPid",ProcessFacts.CurrentPid()},
                {"ownerCreated",OwnerCreated()},{"state","claimed"},{"cleanup",items.ToArray()}
            };
            Directory.CreateDirectory(Folder(runtime,identity.Key));
            try { Json.Save(ClaimFile(runtime,identity.Key),doc,true); }
            catch(IOException) {
                if(!File.Exists(ClaimFile(runtime,identity.Key))) throw;
                return false;
            }
            claim=doc;
            return true;
        }
        public static void SaveClaim(string runtime,string key,Map claim) {
            Json.Save(ClaimFile(runtime,key),claim);
        }
        public static List<Map> AllClaims(string runtime) {
            var result=new List<Map>();
            string root=Paths.Under(runtime,"Sessions");
            if(!Directory.Exists(root)) return result;
            foreach(string folder in Directory.GetDirectories(root).OrderBy(x=>x,StringComparer.Ordinal)) {
                if(Paths.Windows.Equals(Path.GetFileName(folder),"intents")) continue;
                try {
                    string file=Path.Combine(folder,"claim.json");
                    if(!File.Exists(file)) continue;
                    Map claim=Json.Read(file);
                    if(claim.Number("schemaVersion")==1) result.Add(claim);
                } catch(Exception) {}
            }
            return result;
        }
        // One marker per task and session makes exit cleanup at-most-once even
        // when a normal host and an adopting listener briefly overlap.
        public static bool TryExitMarker(string runtime,string key,string id,string stage) {
            string folder=Folder(runtime,key);
            Directory.CreateDirectory(folder);
            try {
                using(var marker=new FileStream(Paths.Under(folder,"exit-"+stage+"-"+id+".lock"),
                    FileMode.CreateNew,FileAccess.Write,FileShare.None)) {}
                return true;
            } catch(IOException) {
                if(File.Exists(Paths.Under(folder,"exit-"+stage+"-"+id+".lock"))) return false;
                throw;
            }
        }
        public static void CreateIntent(string runtime,string gameFile,string deploymentId,string session) {
            string folder=Paths.Under(runtime,"Sessions/intents");
            Directory.CreateDirectory(folder);
            Map doc=new Map{{"schemaVersion",1},{"gameFile",Path.GetFullPath(gameFile)},
                {"deploymentId",deploymentId},{"sessionId",session},
                {"ownerPid",ProcessFacts.CurrentPid()},{"ownerCreated",OwnerCreated()}};
            Json.Save(Paths.Under(folder,session+".json"),doc,true);
        }
        public static void RemoveIntent(string runtime,string session) {
            try {
                string file=Paths.Under(runtime,"Sessions/intents/"+session+".json");
                if(File.Exists(file)) File.Delete(file);
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        public static List<Map> Intents(string runtime) {
            var result=new List<Map>();
            string folder=Paths.Under(runtime,"Sessions/intents");
            if(!Directory.Exists(folder)) return result;
            foreach(string file in Directory.GetFiles(folder,"*.json").OrderBy(x=>x,StringComparer.Ordinal)) {
                try {
                    Map intent=Json.Read(file);
                    if(intent.Number("schemaVersion")==1) result.Add(intent);
                } catch(Exception) {}
            }
            return result;
        }
    }

    // Shared by ExecutorHost (early and late) and B2Watcher (late only).
    internal sealed class RuntimeExecution {
        public readonly string Runtime,Root,LogDir,Session,Source;
        public readonly Map Config,Launch,Locations;
        public readonly HashSet<string> Ok=new HashSet<string>();
        readonly List<Map> cleanup=new List<Map>();
        Map claim;
        string claimKey;
        public int Pid;
        public Func<bool> Alive=delegate { return true; };

        public RuntimeExecution(string runtime,string session,Map launch,int pid,string source) {
            Runtime=runtime; Root=Path.GetDirectoryName(runtime);
            LogDir=Paths.Under(runtime,"Logs/"+session);
            Session=session; Launch=launch; Pid=pid; Source=source;
            Config=Sessions.ReadRuntime(runtime);
            int version=Contract.SchemaVersion(Config);
            Locations=version==2?Config.Child("locations"):new Map();
            var previous=new HashSet<string>();
            foreach(var item in Config.Rows("early").Concat(Config.Rows("late"))) {
                Json.Check(item.Strings("requires").All(previous.Contains),"运行依赖顺序无效 "+item.Text("id"));
                Json.Check(previous.Add(item.Text("id")),"重复运行任务 "+item.Text("id"));
            }
        }
        public bool HasLate { get { return Config.Rows("late").Any(); } }
        public IEnumerable<Map> CleanupRecords { get { return cleanup; } }
        public void Log(string message) { RuntimeLog.Write(Runtime,Session,message); }
        public void AdoptClaim(Map value,string key) { claim=value; claimKey=key; }
        public void SaveCleanup() {
            if(claim==null) return;
            var items=new List<Map>();
            foreach(var item in cleanup) items.Add(item.Clone());
            claim["cleanup"]=items.ToArray();
            Sessions.SaveClaim(Runtime,claimKey,claim);
        }
        public void SetClaimState(string state) {
            if(claim==null) return;
            claim["state"]=state;
            Sessions.SaveClaim(Runtime,claimKey,claim);
        }
        void AddCleanup(Map entry,Plugin p,string phase) {
            if(cleanup.Any(x=>x.Text("id")==p.Id && x.Text("stage")==phase)) return;
            cleanup.Add(new Map{{"id",p.Id},{"stage",phase}});
            if(claim!=null) SaveCleanup();
        }
        public void Invoke(Map entry,Plugin p,string phase) {
            bool exiting=phase=="onExit";
            var c=p.Context(Config.Text("profileId"),entry.Child("settings"),Root,exiting?"onExit":"enable",Locations);
            c["sessionId"]=Session;
            if(Pid!=0) c["gamePid"]=Pid;
            if(exiting) c["reason"]=Pid==0?"startup_aborted":"game_exited";
            else { c["launch"]=Launch; c["stage"]=phase; }
            Action started=null;
            if(!exiting && p.Life.Flag("onExit")) started=delegate { AddCleanup(entry,p,phase); };
            Calls.Success(p,Calls.Run(Paths.Under(Runtime,"ConnectorRunner.exe"),LogDir,p,c,started));
        }
        public bool Run(string phase) {
            bool aborted=false;
            foreach(var entry in Config.Rows(phase)) {
                string id=entry.Text("id");
                try {
                    if(aborted) {
                        Log(phase+" skipped "+id+" game_exited");
                        continue;
                    }
                    string missing=entry.Strings("requires").FirstOrDefault(d=>!Ok.Contains(d));
                    if(missing!=null) {
                        Log(phase+" skipped "+id+" requires "+missing);
                        if(phase=="early") return false;
                        continue;
                    }
                    if(phase=="late" && Alive!=null && !Alive()) {
                        Log(phase+" skipped "+id+" game_exited");
                        aborted=true;
                        continue;
                    }
                    var p=new Plugin(Paths.Under(Runtime,"Plugins/"+id));
                    Json.Check(p.Id==id && p.Version==entry.Text("version") && p.Runtime==phase,"插件与已应用清单不符");
                    var required=p.Dependencies.Where(e=>e.Text("forStage")==phase && e.Text("requiresStage")!="static")
                        .Select(e=>e.Text("id")).Distinct();
                    Json.Check(new HashSet<string>(required).SetEquals(entry.Strings("requires")),"部署的依赖声明不匹配");
                    Log(phase+" call "+id);
                    Invoke(entry,p,phase);
                    Ok.Add(id);
                    Log(phase+" ok "+id);
                } catch(Exception e) {
                    Log(phase+" failed "+id+" "+e.Message);
                    if(phase=="early") return false;
                }
            }
            return true;
        }
        public void Skip(string phase,string reason) {
            foreach(var entry in Config.Rows(phase)) Log(phase+" skipped "+entry.Text("id")+" "+reason);
        }
        public void RunCleanup(bool fromClaim) {
            var records=fromClaim && claim!=null?claim.Rows("cleanup").ToList():cleanup.ToList();
            string reason=Pid==0?"startup_aborted":"game_exited";
            for(int i=records.Count-1;i>=0;i--) {
                var record=records[i];
                string id=record.Text("id"),stage=record.Text("stage");
                if(claimKey!=null && !Sessions.TryExitMarker(Runtime,claimKey,id,stage)) {
                    Log("onExit skipped "+id+" already handled");
                    continue;
                }
                Log("onExit "+id+" "+reason);
                try {
                    Map entry=Config.Rows(stage).FirstOrDefault(x=>x.Text("id")==id);
                    Json.Check(entry!=null,"缺少退出任务 "+id);
                    var p=new Plugin(Paths.Under(Runtime,"Plugins/"+id));
                    Json.Check(p.Id==id && p.Version==entry.Text("version") && p.Runtime==stage,"插件与已应用清单不符");
                    Invoke(entry,p,"onExit");
                } catch(Exception e) { Log("cleanup failed "+id+" "+e.Message); }
            }
            if(claim!=null) SetClaimState("exited");
        }
    }
}
