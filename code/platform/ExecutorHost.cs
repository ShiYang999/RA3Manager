using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;

namespace CoronaPack {
    // One instance per final launch. Only the native launcher creates the .game
    // process. The control pipe carries ASCII READY, PID and EXIT lines.
    internal sealed class ExecutorHost {
        readonly string runtime=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        readonly string session=Json.Id().Substring(0,16);
        readonly List<Action> cleanup=new List<Action>();
        readonly HashSet<string> ok=new HashSet<string>();
        string root,logDir;
        Map config,launch,locations=new Map();
        int pid;

        void Log(string message) {
            try { File.AppendAllText(Path.Combine(logDir,"session.log"),
                DateTime.UtcNow.ToString("o")+" "+message+Environment.NewLine,Json.Utf8); } catch(IOException) {} catch(UnauthorizedAccessException) {}
        }
        void Load(string[] args) {
            root=Path.GetDirectoryName(runtime);
            logDir=Paths.Under(runtime,"Logs/"+session);
            Directory.CreateDirectory(logDir);
            Json.Check(args.Length==4,"缺少启动参数");
            launch=new Map{{"gameFile",Path.GetFullPath(args[0])},{"arguments",args[1]}};
            if(args[2]!="") launch["mod"]=args[2];
            if(args[3]!="") launch["replay"]=args[3];
            Map raw=Json.Read(Paths.Under(runtime,"runtime.json"));
            int version=Contract.SchemaVersion(raw);
            Json.Check(version==1 || version==2,"不支持的运行清单版本");
            config=Contract.Validate("runtime",raw,version);
            locations=version==2?config.Child("locations"):new Map();
            var previous=new HashSet<string>();
            foreach(var item in config.Rows("early").Concat(config.Rows("late"))) {
                Json.Check(item.Strings("requires").All(previous.Contains),"运行依赖顺序无效 "+item.Text("id"));
                Json.Check(previous.Add(item.Text("id")),"重复运行任务 "+item.Text("id"));
            }
            Log("begin "+session+" "+config.Text("deploymentId")+" "+args[0]);
        }
        void Invoke(Map entry,Plugin p,string phase) {
            bool exiting=phase=="onExit";
            var c=p.Context(config.Text("profileId"),entry.Child("settings"),root,exiting?"onExit":"enable",locations);
            c["sessionId"]=session;
            if(pid!=0) c["gamePid"]=pid;
            if(exiting) c["reason"]=pid==0?"startup_aborted":"game_exited";
            else { c["launch"]=launch; c["stage"]=phase; }
            Action started=null;
            if(!exiting && p.Life.Flag("onExit")) started=delegate {
                cleanup.Add(delegate {
                    Log("onExit "+p.Id+(pid==0?" startup_aborted":" game_exited"));
                    try { Invoke(entry,p,"onExit"); }
                    catch(Exception e) { Log("cleanup failed "+p.Id+" "+e.Message); }
                });
            };
            Calls.Success(p,Calls.Run(Paths.Under(runtime,"ConnectorRunner.exe"),logDir,p,c,started));
        }
        bool Run(string phase) {
            foreach(var entry in config.Rows(phase)) {
                string id=entry.Text("id");
                try {
                    string missing=entry.Strings("requires").FirstOrDefault(d=>!ok.Contains(d));
                    if(missing!=null) {
                        Log(phase+" skipped "+id+" requires "+missing);
                        if(phase=="early") return false;
                        continue;
                    }
                    var p=new Plugin(Paths.Under(runtime,"Plugins/"+id));
                    Json.Check(p.Id==id && p.Version==entry.Text("version") && p.Runtime==phase,"插件与已应用清单不符");
                    var required=p.Dependencies.Where(e=>e.Text("forStage")==phase && e.Text("requiresStage")!="static")
                        .Select(e=>e.Text("id")).Distinct();
                    Json.Check(new HashSet<string>(required).SetEquals(entry.Strings("requires")),"部署的依赖声明不匹配");
                    Invoke(entry,p,phase);
                    ok.Add(id);
                    Log(phase+" ok "+id);
                } catch(Exception e) {
                    Log(phase+" failed "+id+" "+e.Message);
                    if(phase=="early") return false;
                }
            }
            return true;
        }
        int Execute(string[] args) {
            try {
                Load(args);
                if(!Run("early")) return 1;
                Console.WriteLine("READY"); Console.Out.Flush();
                string line=Console.ReadLine();
                int value;
                if(!Int32.TryParse(line,out value)||value<=0) {
                    Log("game creation failed"); return 1;
                }
                pid=value; Log("created "+pid);
                Run("late");
                if(Console.ReadLine()!="EXIT") {
                    // The launcher closed unexpectedly. Do not clean up a live game.
                    try { using(var proc=Process.GetProcessById(pid)) {
                        if(Paths.Windows.Equals(proc.MainModule.FileName,launch.Text("gameFile"))) proc.WaitForExit();
                    }} catch(Exception e) { Log("launcher disconnected "+e.Message); }
                }
                return 0;
            } catch(Exception e) { Log("session failed "+e.Message); return 1; }
            finally {
                for(int i=cleanup.Count-1;i>=0;i--) cleanup[i]();
                Log("end");
            }
        }
        static int Main(string[] args) { return new ExecutorHost().Execute(args); }
    }
}
