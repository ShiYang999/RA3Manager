using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;

namespace CoronaPack {
    internal sealed class Deployment {
        public readonly Transaction Tx;
        readonly string runner=Path.Combine(Engine.Home,"ConnectorRunner.exe");
        readonly string logs=Path.Combine(Engine.Home,"Logs","Calls");
        public Deployment(Engine legacy) { Tx=new Transaction(legacy); }
        public static int? GamePid(string root,bool any=false) {
            var result=new List<int>();
            foreach(var proc in Process.GetProcesses()) using(proc) {
                try {
                    if(!proc.ProcessName.StartsWith("ra3_",StringComparison.OrdinalIgnoreCase)) continue;
                    var file=proc.MainModule.FileName;
                    if(Paths.Windows.Equals(Path.GetDirectoryName(file),Path.Combine(root,"Data")) &&
                       Paths.Windows.Equals(Path.GetExtension(file),".game") && !proc.HasExited) result.Add(proc.Id);
                } catch(Exception) { /* Another account's process may not be readable. */ }
            }
            return (result.Count==1 || any && result.Count>0)?(int?)result[0]:null;
        }
        static string PackageRoot(string id,bool runtime) {
            return (runtime?"game/RA3Runtime/Plugins/":"local/Plugins/")+id;
        }
        public Plugin Snapshot(Map state,Map item) {
            string root=PackageRoot(item.Text("id"),item.Flag("runtime"));
            var p=new Plugin(Tx.PathFor(root));
            Json.Check(p.Id==item.Text("id") && p.Version==item.Text("version"),"已部署插件版本变化，请重新应用");
            var files=state.Child("files");
            foreach(string rel in p.Package) {
                string key=root+"/"+rel;
                Json.Check(files.Text(key)==Engine.Hash(Engine.Read(Tx.PathFor(key))),"已部署插件文件已改变 "+rel);
            }
            return p;
        }
        public string Operate(string id,string action) {
            Json.Check(!Tx.Pending,"请先恢复上次操作");
            var state=Tx.Applied;
            var item=state.Rows("retained").SingleOrDefault(x=>x.Text("id")==id);
            Json.Check(item!=null,"此插件尚未部署");
            var p=Snapshot(state,item);
            var context=p.Context(state.Text("profileId"),item.Child("settings"),Tx.Game,action==null?"status":"action",state.Child("roots"));
            if(action!=null) context["actionId"]=action;
            int? pid=GamePid(Tx.Game);
            if(pid.HasValue) context["gamePid"]=pid.Value;
            return Calls.Success(p,Calls.Run(runner,logs,p,context)).Text("message");
        }
        void Disabling(Map old,Plan plan) {
            foreach(var item in old.Rows("retained").Reverse()) {
                if(!item.Flag("disable") || plan!=null && plan.Plugins.Any(candidate=>candidate.Id==item.Text("id") && candidate.Version==item.Text("version"))) continue;
                var p=Snapshot(old,item);
                var c=p.Context(old.Text("profileId"),item.Child("settings"),Tx.Game,"disable",old.Child("roots"));
                Calls.Success(p,Calls.Run(runner,logs,p,c));
            }
        }
        static byte[] Source(string dir,string rel) {
            var bytes=Engine.Read(Paths.Under(dir,rel));
            Json.Check(bytes!=null,"文件丢失 "+rel);
            return bytes;
        }
        void Static(Plugin p,Plan plan,string work,Dictionary<string,byte[]> output) {
            if(!p.Generated) {
                foreach(var claim in p.Claims)
                    output.Add(plan.ClaimKey(claim),Source(p.Dir,claim.Text("source")));
                return;
            }
            var c=p.Context(plan.ProfileId,plan.Values[p.Id],Tx.Game,"enable",plan.Locations);
            string stage=Paths.Under(work,p.Id);
            Directory.CreateDirectory(stage);
            c["stage"]="static"; c["stagingDir"]=stage;
            var status=Calls.Success(p,Calls.Run(runner,logs,p,c));
            var expected=p.Claims.ToDictionary(
                item=>Plugin.RequestFileKey(item.Text("location","game"),item.Text("target")),
                item=>item,Paths.Windows);
            foreach(var f in status.Rows("files")) {
                string target=f.Text("target");
                string key=Plugin.RequestFileKey(f.Text("location","game"),target);
                Map matchedClaim;
                Json.Check(expected.TryGetValue(key,out matchedClaim),p.Id+" 重复或未声明的暂存目标 "+target);
                var data=Source(stage,f.Text("source"));
                Json.Check(f.Text("sha256")==Engine.Hash(data),p.Id+" 暂存文件摘要不符 "+target);
                expected.Remove(key);
                output.Add(plan.ClaimKey(matchedClaim),data);
            }
            Json.Check(expected.Count==0,p.Id+" 缺失暂存文件");
        }
        public void Apply(Plan plan) {
            Tx.Idle();
            Engine.Initial(new[]{Engine.Read(Paths.Under(Tx.Game,"Data/"+Engine.Game))});
            Json.Check(!Tx.Pending,"请先恢复上次操作");
            string id=Json.Id();
            string work=Paths.Under(Engine.Home,"Transactions/"+id);
            var output=new Dictionary<string,byte[]>(Paths.Windows);
            var old=Tx.Applied;
            var oldRoots=old.Child("roots");
            var newRoots=plan==null?new Map():plan.Locations;
            var next=new Map{{"deploymentId",id},{"name",plan==null?"初始环境":plan.Name},{"roots",newRoots}};
            Tx.SetLocations(oldRoots);
            Tx.AddLocations(newRoots);
            var watch=new HashSet<string>(old.Child("files").Keys,Paths.Windows);
            var retained=new List<Map>();
            if(plan!=null) {
                next["profileId"]=plan.ProfileId;
                next["enabled"]=plan.Plugins.Select(x=>x.Id).ToArray();
                foreach(var p in plan.Plugins) {
                    var current=new Plugin(p.Dir);
                    Json.Check(Json.Encode(current.Doc)==Json.Encode(p.Doc),p.Id+" 清单已修改，请刷新后重试");
                    foreach(var claim in p.Claims) watch.Add(plan.ClaimKey(claim));
                    if(!p.Retain) continue;
                    bool runtime=p.Runtime!="none";
                    var entry=plan.Entry(p);
                    entry["runtime"]=runtime;
                    entry["disable"]=p.Life.Flag("disable");
                    retained.Add(entry);
                    foreach(var rel in p.Package)
                        output.Add(PackageRoot(p.Id,runtime)+"/"+rel,Source(p.Dir,rel));
                }
                if(plan.UsesRuntime) {
                    output.Add("game/RA3.exe",Source(Engine.Home,"Runtime/RA3.exe"));
                    output.Add("game/RA3Runtime/ConnectorRunner.exe",Source(Engine.Home,"ConnectorRunner.exe"));
                    output.Add("game/RA3Runtime/ExecutorHost.exe",Source(Engine.Home,"ExecutorHost.exe"));
                    if(plan.Late.Count>0)
                        output.Add("game/RA3Runtime/B2Watcher.exe",Source(Engine.Home,"B2Watcher.exe"));
                    output.Add("game/RA3Runtime/runtime.json",Json.Utf8.GetBytes(Json.Encode(plan.Runtime(id))));
                }
            } else Json.Check(Tx.HasBackup,"此目录没有初始备份");
            next["retained"]=retained.ToArray();
            watch.UnionWith(output.Keys);
            var initial=watch.ToDictionary(k=>k,k=>Engine.Hash(Engine.Read(Tx.PathFor(k))),Paths.Windows);
            try {
                if(plan!=null) foreach(var p in plan.Static) Static(p,plan,work,output);
                Disabling(old,plan);
                foreach(var pair in initial)
                    Json.Check(Engine.Hash(Engine.Read(Tx.PathFor(pair.Key)))==pair.Value,"暂存期间目标文件变化 "+pair.Key);
                Tx.Commit(output,next);
                Engine.Log("已应用 "+id+" "+next.Text("name"));
            } finally {
                // Remove only regular staging files created under this operation.
                try { if(Directory.Exists(work)) ClearStage(work); } catch(Exception e) { Engine.Log(e.Message); }
            }
        }
        static void ClearStage(string path) {
            Paths.Safe(path);
            foreach(var file in Directory.GetFiles(path)) { Paths.Safe(file); File.Delete(file); }
            foreach(var dir in Directory.GetDirectories(path)) ClearStage(dir);
            Directory.Delete(path);
        }
    }
}
