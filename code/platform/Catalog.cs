using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace CoronaPack {
    internal sealed class Catalog {
        public readonly SortedDictionary<string,Plugin> All=new SortedDictionary<string,Plugin>(StringComparer.Ordinal);
        public readonly List<string> Errors=new List<string>();

        public Catalog(string folder) {
            Directory.CreateDirectory(folder);
            Paths.Safe(folder);
            var groups=new Dictionary<string,List<string>>();
            foreach(var dir in Directory.GetDirectories(folder).OrderBy(d=>d,StringComparer.Ordinal)) {
                try {
                    var file=Paths.Under(dir,"plugin.json");
                    string id=Json.Read(file).Text("id");
                    if(!groups.ContainsKey(id)) groups[id]=new List<string>();
                    groups[id].Add(dir);
                } catch(Exception e) { Errors.Add(Path.GetFileName(dir)+" · "+e.Message); }
            }
            foreach(var pair in groups) {
                if(pair.Value.Count!=1) {
                    Errors.Add("重复插件 ID "+pair.Key+" · "+String.Join("、",pair.Value.Select(Path.GetFileName)));
                    continue;
                }
                try {
                    var p=new Plugin(pair.Value.Single());
                    Json.Check(p.Id==pair.Key,"扫描期间插件发生变化");
                    All.Add(p.Id,p);
                } catch(Exception e) { Errors.Add(pair.Key+" · "+e.Message); }
            }
        }
        public Plugin Find(string id) {
            Plugin plugin;
            Json.Check(All.TryGetValue(id,out plugin),"插件缺失或无效 "+id);
            return plugin;
        }
        public HashSet<string> Closure(IEnumerable<string> requested,bool strict) {
            var chosen=new HashSet<string>();
            var pending=new Queue<string>(requested);
            while(pending.Count>0) {
                string id=pending.Dequeue();
                if(!chosen.Add(id)) continue;
                if(!strict && !All.ContainsKey(id)) continue;
                foreach(var edge in Find(id).Dependencies) pending.Enqueue(edge.Text("id"));
            }
            return chosen;
        }
        public string[] Dependents(Map profile,string id) {
            return profile.Strings("enabled").Where(other=>other!=id && Closure(new[]{other},false).Contains(id)).ToArray();
        }
    }

    internal sealed class Plan {
        public readonly List<Plugin> Plugins;
        public readonly Dictionary<string,Map> Values=new Dictionary<string,Map>();
        public readonly List<Plugin> Static,Early,Late;
        public bool UsesRuntime { get { return Early.Count+Late.Count>0; } }
        public readonly string ProfileId,Name;
        static bool Satisfies(string actual,string minimum) {
            var left=actual.Split('.');
            var right=minimum.Split('.');
            for(int i=0;i<3;i++) {
                int cmp=left[i].Length.CompareTo(right[i].Length);
                if(cmp==0) cmp=String.CompareOrdinal(left[i],right[i]);
                if(cmp!=0) return cmp>0;
            }
            return true;
        }
        public Plan(Catalog catalog,Map profile,string root) {
            ProfileId=profile.Text("id"); Name=profile.Text("name");
            var ids=catalog.Closure(profile.Strings("enabled"),true);
            Plugins=ids.OrderBy(x=>x,StringComparer.Ordinal).Select(catalog.Find).ToList();
            var occupied=new Dictionary<string,Plugin>(Paths.Windows);
            foreach(var p in Plugins) {
                Values.Add(p.Id,p.Settings(profile.Child("settings").Child(p.Id)));
                foreach(var edge in p.Dependencies) {
                    var dep=catalog.Find(edge.Text("id"));
                    Json.Check(dep.Has(edge.Text("requiresStage")),p.Id+" 依赖不存在的阶段 "+dep.Id+" / "+edge.Text("requiresStage"));
                    Json.Check(Satisfies(dep.Version,edge.Text("minVersion","0.0.0")),p.Id+" 需要 "+dep.Id+" ≥ "+edge.Text("minVersion"));
                }
                foreach(string other in p.Doc.Strings("conflicts"))
                    Json.Check(!ids.Contains(other),"功能冲突 · "+p.Name+" / "+other);
                foreach(var claim in p.Claims) {
                    string file=Paths.Target(root,claim.Text("target"));
                    foreach(var prior in occupied) {
                        if(Paths.Windows.Equals(file,prior.Key) || file.StartsWith(prior.Key+"\\",StringComparison.OrdinalIgnoreCase) ||
                           prior.Key.StartsWith(file+"\\",StringComparison.OrdinalIgnoreCase))
                            throw new IOException("文件冲突 · "+prior.Value.Name+" / "+p.Name+"\n"+file);
                    }
                    occupied.Add(file,p);
                }
            }
            Static=Order("static");
            Early=Order("early");
            Late=Order("late");
        }
        List<Plugin> Order(string phase) {
            var todo=Plugins.Where(p=>p.Has(phase)).ToList();
            var done=new List<Plugin>();
            while(todo.Count>0) {
                var first=todo.FirstOrDefault(p=>!p.Dependencies.Any(edge=>edge.Text("forStage")==phase &&
                    edge.Text("requiresStage")==phase && todo.Any(d=>d.Id==edge.Text("id"))));
                if(first==null) throw new IOException(phase+" 循环依赖 "+String.Join(", ",todo.Select(p=>p.Id)));
                done.Add(first); todo.Remove(first);
            }
            return done;
        }
        public Map Entry(Plugin p) {
            return new Map{{"id",p.Id},{"version",p.Version},{"settings",Values[p.Id]},
                {"requires",p.Dependencies.Where(e=>e.Text("forStage")==p.Runtime && e.Text("requiresStage")!="static")
                    .Select(e=>e.Text("id")).Distinct().ToArray()}};
        }
        public Map Runtime(string deployment) {
            return Contract.Validate("runtime",new Map{{"schemaVersion",1},{"profileId",ProfileId},{"deploymentId",deployment},
                {"early",Early.Select(Entry).ToArray()},{"late",Late.Select(Entry).ToArray()}});
        }
    }
}
