using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace CoronaPack {
    internal static class LocationPath {
        public static string Normalize(string path) {
            Json.Check(!String.IsNullOrWhiteSpace(path),"位置路径为空");
            string text=path.Trim().Trim('"');
            Json.Check(Regex.IsMatch(text,@"\A[A-Za-z]:[\\/]"),"位置需要带盘符的绝对路径 "+path);
            string full=Path.GetFullPath(text);
            string trimmed=full.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            Json.Check(!(trimmed.Length==2 && trimmed[1]==':'),"不能选择整个磁盘根目录 "+path);
            return trimmed;
        }
        public static string Key(string path) {
            string full=Normalize(path);
            return Engine.Hash(Encoding.UTF8.GetBytes(full.ToUpperInvariant())).Substring(0,24);
        }
    }

    internal sealed class LocationRequirement {
        public readonly string Id,Kind;
        public readonly string Label;
        public bool Target,Reference;
        public readonly SortedSet<string> Markers=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly SortedSet<string> Plugins=new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        public LocationRequirement(LocationSpec spec,string plugin) {
            Id=spec.Id; Kind=spec.Kind; Label=spec.Label;
            Target=spec.IsTarget; Reference=!spec.IsTarget;
            foreach(string marker in spec.Markers) Markers.Add(marker);
            Plugins.Add(plugin);
        }
        public void Add(LocationSpec spec,string plugin) {
            Json.Check(Kind==spec.Kind,"位置 "+Id+" 的类型声明冲突");
            Target|=spec.IsTarget; Reference|=!spec.IsTarget;
            foreach(string marker in spec.Markers) Markers.Add(marker);
            Plugins.Add(plugin);
        }
        public string ValidateBinding(string path) {
            string full=LocationPath.Normalize(path);
            Paths.Safe(full);
            if(Target && Paths.Contains(Engine.Home,full))
                throw new IOException("外部目标目录不能位于管理器目录中 "+full);
            if(Kind=="directory") Json.Check(Directory.Exists(full),"外部目录不存在 "+full);
            else Json.Check(File.Exists(full),"外部文件不存在 "+full);
            foreach(string marker in Markers) {
                string candidate=Paths.Under(full,marker);
                Json.Check(File.Exists(candidate)||Directory.Exists(candidate),"位置缺少标记 "+marker+" @ "+full);
            }
            return full;
        }
    }

    internal static class LocationRequirements {
        public static List<LocationRequirement> Collect(IEnumerable<Plugin> plugins) {
            var result=new Dictionary<string,LocationRequirement>(StringComparer.Ordinal);
            foreach(Plugin plugin in plugins) {
                foreach(LocationSpec spec in plugin.Locations) {
                    LocationRequirement requirement;
                    if(result.TryGetValue(spec.Id,out requirement)) requirement.Add(spec,plugin.Id);
                    else result.Add(spec.Id,new LocationRequirement(spec,plugin.Id));
                }
            }
            return result.Values.OrderBy(item=>item.Id,StringComparer.Ordinal).ToList();
        }
    }

    // Bindings belong to a game installation, never to an exported profile.
    internal sealed class LocationStore {
        readonly string file=Path.Combine(Engine.Config,"Locations.v1.json");
        readonly string game;
        readonly Map games;
        public readonly Map Values=new Map();
        public LocationStore(string gameKey) {
            game=gameKey;
            Map doc=null;
            if(File.Exists(file)) {
                doc=Json.Read(file);
                Json.Check(doc.Number("schemaVersion")==1,"未知位置绑定版本");
            }
            object stored=doc==null?new Map():doc.Get("games",new Map());
            Json.Check(stored is Map,"位置绑定文件损坏");
            games=(Map)stored;
            object entry=games.Get(game,new Map());
            Json.Check(entry is Map,"位置绑定文件损坏");
            object values=((Map)entry).Get("locations",new Map());
            Json.Check(values is Map,"位置绑定文件损坏");
            foreach(var pair in (Map)values) {
                Json.Check(pair.Value is string,"位置绑定值无效 "+pair.Key);
                Values[pair.Key]=(string)pair.Value;
            }
        }
        public string Get(string id) { return Values.Text(id); }
        public void Set(string id,string path) {
            if(String.IsNullOrWhiteSpace(path)) Values.Remove(id);
            else Values[id]=LocationPath.Normalize(path);
            Save();
        }
        public void Save() {
            Map entry=new Map{{"locations",Values}};
            games[game]=entry;
            Json.Save(file,new Map{{"schemaVersion",1},{"games",games}});
        }
    }
}
