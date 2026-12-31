using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CoronaPack {
    // All journal keys are relative to a known root. Bytes are deduplicated by
    // digest; "-" distinguishes a missing file from a zero-length file.
    internal sealed class Transaction {
        public readonly Engine Legacy;
        public readonly string Game,Store;
        readonly string journal;
        readonly Dictionary<string,string> bindings=new Dictionary<string,string>(StringComparer.Ordinal);
        const string State="state/Applied.json",Original="state/Original.json";
        public bool Pending { get { return File.Exists(journal) || Legacy.Recovering; } }
        public bool HasBackup { get { return File.Exists(PathFor(Original)) || Directory.Exists(Legacy.first); } }
        public Map Applied { get { return File.Exists(PathFor(State))?Json.Read(PathFor(State)):new Map(); } }
        public Action<int> TestPoint { get; set; }

        public Transaction(Engine legacy) {
            Legacy=legacy;
            Game=Path.GetDirectoryName(legacy.data);
            Paths.Safe(Game); Paths.Safe(legacy.data);
            Store=Paths.Under(Engine.Home,"Backup/"+Path.GetFileName(legacy.root)+"/Platform");
            journal=Paths.Under(Store,"Pending.json");
        }
        public string PathFor(string key) {
            if(key==State||key==Original) return Paths.Under(Store,key.Substring(6));
            if(key.StartsWith("local/",StringComparison.Ordinal)) return Paths.Under(Store,"Active/"+key.Substring(6));
            if(key.StartsWith("root/",StringComparison.Ordinal)) {
                int slash=key.IndexOf('/',5);
                Json.Check(slash>5 && slash<key.Length-1,"无效事务路径");
                string binding=key.Substring(5,slash-5);
                Json.Check(Regex.IsMatch(binding,@"\A[0-9a-f]{24}\z"),"无效事务路径");
                string root;
                Json.Check(bindings.TryGetValue(binding,out root),"外部位置未绑定 "+binding);
                Json.Check(Directory.Exists(root),"外部位置不存在 "+root);
                string externalPath=Paths.Under(root,key.Substring(slash+1));
                Json.Check(!Paths.Contains(Engine.Home,externalPath),"外部目标与管理器目录重叠 "+externalPath);
                return externalPath;
            }
            Json.Check(key.StartsWith("game/",StringComparison.Ordinal),"无效事务路径");
            string full=Paths.Under(Game,key.Substring(5));
            Json.Check(!Paths.Contains(Engine.Home,full),"游戏目标与管理器目录重叠 "+full);
            return full;
        }
        public void SetLocations(params Map[] locations) {
            bindings.Clear();
            foreach(var map in locations) AddLocations(map);
        }
        public void AddLocations(Map locations) {
            if(locations==null) return;
            foreach(var pair in locations) {
                Json.Check(pair.Value is string,"位置绑定值无效 "+pair.Key);
                string path=LocationPath.Normalize((string)pair.Value);
                string key=LocationPath.Key(path),existing;
                if(bindings.TryGetValue(key,out existing)) Json.Check(Paths.Windows.Equals(existing,path),"位置绑定摘要冲突");
                else bindings.Add(key,path);
            }
        }
        public Map BindingMap() {
            var result=new Map();
            foreach(var pair in bindings) result[pair.Key]=pair.Value;
            return result;
        }
        string Blob(string hash) {
            Json.Check(Regex.IsMatch(hash,@"\A[0-9a-f]{64}\z"),"备份摘要损坏");
            return Paths.Under(Store,"Files/"+hash);
        }
        byte[] Load(string hash) {
            if(hash=="-") return null;
            var data=Engine.Read(Blob(hash));
            Json.Check(Engine.Hash(data)==hash,"备份已损坏 "+hash);
            return data;
        }
        string Save(byte[] data) {
            string hash=Engine.Hash(data);
            if(hash!="-") {
                string path=Blob(hash);
                if(!File.Exists(path)) Engine.Atomic(path,data);
                Load(hash);
            }
            return hash;
        }
        public void Idle() {
            Json.Check(!Engine.Running() && !Deployment.GamePid(Game,true).HasValue,"请先退出游戏及启动器");
        }
        static string Digest(string path) { return Engine.Hash(Engine.Read(path)); }

        void ImportLegacy(Map original,Map known) {
            if(!Directory.Exists(Legacy.first)) {
                Json.Check(!File.Exists(Legacy.state),"缺少旧版初始备份");
                return;
            }
            string label;
            var old=Legacy.Load(Legacy.first,out label);
            string[] hashes=File.Exists(Legacy.state)?File.ReadAllLines(Legacy.state).First().Split('|'):old.Select(Engine.Hash).ToArray();
            Json.Check(hashes.Length==Engine.Names.Length,"旧版文件清单损坏");
            for(int i=0;i<Engine.Names.Length;i++) {
                string key="game/Data/"+Engine.Names[i];
                original.Add(key,Save(old[i]));
                known.Add(key,hashes[i]);
            }
        }

        // Commit metadata last. Until Pending.json is retired even an interrupted
        // state-file write can be restored without touching an unknown third version.
        public void Commit(Dictionary<string,byte[]> desired,Map next) {
            Idle(); Json.Check(!Pending,"请先恢复上次操作");
            Engine.Initial(new[]{Engine.Read(Paths.Under(Game,"Data/"+Engine.Game))});
            var prior=Applied;
            var known=prior.Child("files");
            SetLocations(prior.Child("roots"));
            AddLocations(next.Child("roots"));
            if(!next.ContainsKey("roots")) next["roots"]=new Map();
            var first=new Map();
            if(prior.Count==0) {
                Json.Check(!File.Exists(PathFor(Original)),"已应用记录丢失，请检查备份");
                ImportLegacy(first,known);
            } else {
                Json.Check(prior.ContainsKey("files"),"已应用记录无效");
                first=Json.Read(PathFor(Original));
            }
            var before=new Map();
            var after=new Map();
            var tracked=new Map();
            var collisions=new List<string>();
            var previous=known.ToDictionary(p=>p.Key,p=>(string)p.Value,Paths.Windows);
            var baseline=first.ToDictionary(p=>p.Key,p=>(string)p.Value,Paths.Windows);
            var keys=desired.Keys.Concat(known.Keys).Distinct(Paths.Windows)
                .OrderBy(key=>Paths.Windows.Equals(key,"game/RA3.exe")?2:
                    Paths.Windows.Equals(key,"game/RA3Runtime/runtime.json")?1:0).ToList();
            foreach(string key in keys) {
                var path=PathFor(key);
                string current=Save(Engine.Read(path));
                bool owned=previous.ContainsKey(key);
                if(!baseline.ContainsKey(key)) {
                    Json.Check(!owned,"缺少首次备份 "+key);
                    first.Add(key,current); baseline.Add(key,current);
                }
                string original=baseline[key];
                Load(original);
                string target=desired.ContainsKey(key)?Save(desired[key]):original;
                if(desired.ContainsKey(key)) tracked.Add(key,target);
                bool originalProgram=Paths.Windows.Equals(key,"game/RA3.exe")||Paths.Windows.Equals(key,"game/Data/"+Engine.Game);
                if(current!=target && (owned?current!=previous[key]:current!="-" && (!originalProgram||current!=original)))
                    collisions.Add(key);
                before.Add(key,current);
                after.Add(key,target);
            }
            if(collisions.Count!=0) {
                if(Legacy.Confirm==null || !Legacy.Confirm("发现已有文件或外部修改\n\n"+String.Join("\n",collisions)+
                    "\n\n是否保留冲突快照并继续替换？")) throw new OperationCanceledException();
                Json.Save(Paths.Under(Store,"Conflicts/"+Json.Id()+".json"),before,true);
            }
            next["files"]=tracked;
            foreach(string key in new[]{Original,State}) {
                before.Add(key,Save(Engine.Read(PathFor(key))));
                after.Add(key,Save(Json.Utf8.GetBytes(Json.Encode(key==State?next:first))));
                keys.Add(key);
            }
            Idle();
            foreach(var key in keys) Json.Check(Digest(PathFor(key))==before.Text(key),"备份期间文件变化 "+key);
            Json.Save(journal,new Map{{"before",before},{"after",after},{"bindings",BindingMap()}},true);
            try {
                int step=0;
                foreach(var key in keys) {
                    string path=PathFor(key);
                    Json.Check(Digest(path)==before.Text(key),"提交期间文件变化 "+key);
                    if(before.Text(key)==after.Text(key)) continue;
                    Engine.Atomic(path,Load(after.Text(key)));
                    if(TestPoint!=null) TestPoint(++step);
                }
                foreach(string key in keys) Json.Check(Digest(PathFor(key))==after.Text(key),"部署校验失败 "+key);
                File.Delete(journal);
            } catch(Exception failure) {
                try { Recover(); }
                catch(Exception e) { throw new IOException("保留了未完成事务，请恢复现场。"+e.Message,failure); }
                throw new IOException("部署已回滚。"+failure.Message,failure);
            }
        }
        public void Recover() {
            Idle();
            if(!File.Exists(journal)) { Legacy.Recover(); return; }
            var doc=Json.Read(journal);
            var before=doc.Child("before"); var after=doc.Child("after");
            SetLocations(doc.Child("bindings"));
            Json.Check(before.ContainsKey(State) && before.ContainsKey(Original) && before.Count==after.Count,"事务记录不完整");
            foreach(var key in before.Keys) {
                string current=Digest(PathFor(key));
                Json.Check(after.ContainsKey(key) && (current==before.Text(key)||current==after.Text(key)),
                    "恢复前发现第三方修改，已停止 "+key);
                Load(before.Text(key));
            }
            foreach(var key in before.Keys) {
                string path=PathFor(key),current=Digest(path);
                if(current==before.Text(key)) continue;
                Json.Check(current==after.Text(key),"恢复期间文件变化 "+key);
                Engine.Atomic(path,Load(before.Text(key)));
                Json.Check(Digest(path)==before.Text(key),"恢复失败 "+key);
            }
            File.Delete(journal);
        }
    }
}
