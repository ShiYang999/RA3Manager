using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CoronaPack {
    internal static class Paths {
        public static readonly StringComparer Windows=StringComparer.OrdinalIgnoreCase;
        public static void Safe(string path) {
            try { Json.Check((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"不允许链接 "+path); }
            catch(FileNotFoundException) {} catch(DirectoryNotFoundException) {}
        }
        public static string Under(string root,string relative) {
            Json.Check(!String.IsNullOrEmpty(relative) && !relative.Contains("\\") && !Path.IsPathRooted(relative),"需要相对路径 "+relative);
            var path=Path.GetFullPath(root);
            Safe(path);
            foreach(string part in relative.Split('/')) {
                Json.Check(part.Length>0 && part.IndexOfAny(Path.GetInvalidFileNameChars())<0 &&
                    part.TrimEnd(' ','.')==part && !Regex.IsMatch(part,@"^(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant),
                    "无效文件名 "+relative);
                path=Path.Combine(path,part); Safe(path);
            }
            return path;
        }
        public static string Target(string root,string target) {
            Json.Check(!Windows.Equals(target,"RA3.exe") && !target.StartsWith("RA3.exe/",StringComparison.OrdinalIgnoreCase) &&
                !Windows.Equals(target.Split('/')[0],"RA3Runtime"),"启动器保留路径 "+target);
            return Under(root,target);
        }
        public static string Quote(string path) { return "\""+path+"\""; }
    }

    internal sealed class Plugin {
        public readonly string Dir,Id,Version,Name,Runtime;
        public readonly Map Doc,Life;
        public readonly bool Static,Generated;
        public readonly List<string> Package=new List<string>();
        public IEnumerable<Map> Claims { get { return Doc.Rows("claims"); } }
        public IEnumerable<Map> Dependencies { get { return Doc.Rows("dependencies"); } }
        public IEnumerable<Map> Buttons { get { return Doc.Child("ui").Rows("buttons"); } }
        public string Command { get { return Doc.Child("connector").Strings("command").Single(); } }
        public int Timeout { get { return Doc.Child("connector").Number("timeoutMs",30000); } }
        public string Kind { get { return (Static?"A":"")+(Static && Runtime!="none"?"+":"")+
            (Runtime=="none"?"":Runtime=="early"?"B1":"B2"); } }
        public bool Has(string phase) { return phase=="static"?Static:Runtime==phase; }
        public bool Retain { get { return Runtime!="none" || Life.Flag("disable") || Life.Flag("status") ||
            Buttons.Any() || Doc.ContainsKey("actions"); } }

        public Plugin(string dir) {
            Dir=Path.GetFullPath(dir);
            Doc=Contract.Validate("plugin",Json.Read(Paths.Under(Dir,"plugin.json")));
            Id=Doc.Text("id"); Name=Doc.Text("name"); Version=Doc.Text("version");
            Paths.Under(Path.GetDirectoryName(Dir),Id);
            Life=Doc.Child("lifecycle"); Runtime=Life.Text("runtime"); Static=Life.Flag("static");
            Generated=Static && !Claims.First().ContainsKey("source");
            var ids=Buttons.Select(b=>b.Text("action")).Concat(Doc.Strings("actions")).ToArray();
            Json.Check(ids.Length==ids.Distinct().Count(),Id+" 操作 ID 重复");
            foreach(var edge in Dependencies) Json.Check(Has(edge.Text("forStage")) && edge.Text("id")!=Id,Id+" 依赖阶段错误或自依赖");
            var files=new HashSet<string>(Paths.Windows);
            Action<string> add=rel=>{
                if(!files.Add(rel)) return;
                var path=Paths.Under(Dir,rel);
                Json.Check(File.Exists(path),Id+" 缺少 "+rel);
                Package.Add(rel);
            };
            add("plugin.json");
            if(Doc.ContainsKey("connector")) add(Command);
            foreach(var rel in Doc.Strings("resources")) add(rel);
            foreach(var item in Claims) {
                Paths.Target(Dir,item.Text("target"));
                if(!Generated) add(item.Text("source"));
            }
            Settings(new Map());
        }
        public Map Settings(Map supplied,bool complete=false) {
            var specs=Doc.Child("settings");
            Json.Check(supplied.Keys.All(specs.ContainsKey) && (!complete||supplied.Count==specs.Count),Id+" 设置字段不匹配");
            var result=new Map();
            foreach(var pair in specs) {
                Map spec=(Map)pair.Value;
                object value=supplied.Get(pair.Key,spec["default"]);
                bool ok=false;
                switch(spec.Text("type")) {
                    case "boolean": ok=value is bool; break;
                    case "enum": ok=spec.Items("options").Contains(value); break;
                    case "integer":
                        if(value is int || value is long) {
                            long n=Convert.ToInt64(value);
                            int min=spec.Number("min");
                            ok=n>=min && n<=spec.Number("max") && (n-min)%spec.Number("step",1)==0;
                        }
                        break;
                }
                Json.Check(ok,Id+" 设置无效 "+pair.Key);
                result[pair.Key]=value;
            }
            return result;
        }
        public void CheckRequest(Map c) {
            Json.Check(c.Text("pluginId")==Id && c.Text("pluginVersion")==Version,Id+" 版本或 ID 不匹配");
            Settings(c.Child("settings"),true);
            string op=c.Text("operation"),phase=c.Text("stage"),action=c.Text("actionId");
            if(op=="enable") Json.Check(Has(phase) && (phase!="static"||Generated),"未声明调用阶段 "+phase);
            else if(op=="action") {
                var button=Buttons.SingleOrDefault(b=>b.Text("action")==action);
                Json.Check(button!=null || Doc.Strings("actions").Contains(action),"未声明的操作 "+action);
                Json.Check(button==null || !button.Flag("requiresGame") || c.ContainsKey("gamePid"),"请先启动游戏");
            } else Json.Check(Life.Flag(op),"不支持 "+op);
        }
        public Map Context(string profile,Map settings,string game,string op) {
            return new Map{{"schemaVersion",1},{"callId",Json.Id().Substring(0,16)},{"profileId",profile},{"pluginId",Id},
                {"pluginVersion",Version},{"pluginDir",Dir},{"gameDir",game},{"settings",settings},{"operation",op}};
        }
    }
}
