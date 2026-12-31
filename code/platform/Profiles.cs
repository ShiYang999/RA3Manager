using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace CoronaPack {
    internal sealed class Profiles {
        readonly string path=Path.Combine(Engine.Config,"Profiles.v1.json");
        static readonly string[] Keys={"SinglePlayer","Multiplayer","Custom"};
        public readonly List<Map> List=new List<Map>();
        public string Selected;
        public Map Current { get { return List.Single(x=>x.Text("id")==Selected); } }

        public Profiles(bool steam) {
            Directory.CreateDirectory(Engine.Config);
            if(File.Exists(path)) {
                Map doc=Json.Read(path);
                Json.Check(doc.Number("schemaVersion")==1,"未知档位版本");
                foreach(var row in doc.Rows("profiles")) {
                    Validate(row);
                    Json.Check(!List.Any(x=>x.Text("id")==row.Text("id")),"档位 ID 重复");
                    List.Add(row);
                }
                Selected=doc.Text("selected");
                Json.Check(List.Any(x=>x.Text("id")==Selected),"找不到当前档位");
                return;
            }
            int mode=0;
            string settings=Path.Combine(Engine.Config,"Settings.ini");
            if(File.Exists(settings)) foreach(string l in File.ReadAllLines(settings))
                if(l.StartsWith("Mode=")) Int32.TryParse(l.Substring(5),out mode);
            for(int i=0;i<3;i++) {
                var p=new Profile(i);
                string file=Path.Combine(Engine.Config,Keys[i]+".ini");
                if(File.Exists(file)) {
                    try {
                        var old=Profile.Decode(File.ReadAllText(file).Substring(8));
                        if(old.mode==i) p=old;
                    } catch(Exception e) { Engine.Log("旧档位无法读取 "+file+" "+e.Message); }
                }
                List.Add(ConvertLegacy(p,steam));
            }
            Selected=Keys[mode>=0&&mode<3?mode:0];
        }
        public static Map Empty(string name) {
            return new Map{{"id",Json.Id()},{"name",name.Trim()},{"enabled",new string[0]},{"settings",new Map()}};
        }
        public static Map ConvertLegacy(Profile p,bool steam) {
            var item=Empty(Profile.Titles[p.mode]);
            item["id"]=Keys[p.mode];
            var enabled=new List<string>();
            if(p.mod) enabled.Add("game60fps");
            if(p.high) enabled.Add("disengage");
            if(p.mt) enabled.Add("coronamt");
            if(p.adjutant || p.far || p.repair) enabled.Add("adjutant");
            item["enabled"]=enabled.ToArray();
            var values=item.Child("settings");
            values["game60fps"]=new Map{{"edition",steam?"Steam":"Standard"}};
            values["disengage"]=new Map{{"fps",p.fps.ToString()}};
            var tune=new Map();
            for(int k=0;k<Engine.Keys.Length;k++) tune[Engine.Keys[k].Replace('_','-')]=(p.mask&(1<<k))!=0;
            values["coronamt"]=tune;
            values["adjutant"]=new Map{{"variant",!p.adjutant?"Off":p.mode==1?"Online":"Single"},
                {"zoom",p.far?p.zoom:100},{"autozoom",p.far && p.auto},{"autorepair",p.repair}};
            return item;
        }
        public void Reset() {
            int preset=Array.IndexOf(Keys,Selected);
            var clean=preset<0?Empty(Current.Text("name")):ConvertLegacy(new Profile(preset),
                Current.Child("settings").Child("game60fps").Text("edition")=="Steam");
            Current["enabled"]=clean["enabled"];
            Current["settings"]=clean["settings"];
            Save();
        }
        static void Validate(Map item) {
            Json.Check(item.Count==4 && item.ContainsKey("enabled") && item.ContainsKey("settings") &&
                Regex.IsMatch(item.Text("id"),@"\A[A-Za-z0-9_-]{1,64}\z") &&
                !String.IsNullOrWhiteSpace(item.Text("name")) && item.Text("name").Length<=64 && !item.Text("name").Any(Char.IsControl),"无效档位");
            var ids=item.Strings("enabled").ToList();
            Json.Check(ids.Count==ids.Distinct().Count(),"档位包含重复插件");
            foreach(string id in ids.Concat(item.Child("settings").Keys)) {
                Json.Check(Regex.IsMatch(id,@"\A[a-z][a-z0-9]*(?:[.-][a-z0-9]+)*\z") && id.Length<=64,"插件 ID 无效");
                var values=item.Child("settings").Child(id);
                Json.Check(values.Values.All(x=>x is string || x is int || x is long || x is bool),"档位设置无效");
            }
        }
        public void Add(Map source,string name) {
            var p=source.Clone();
            p["id"]=Json.Id(); p["name"]=name.Trim();
            Validate(p);
            List.Add(p); Selected=p.Text("id"); Save();
        }
        public void Export(string file) {
            Json.Save(file,new Map{{"schemaVersion",1},{"profile",Current}});
        }
        public void Import(string file) {
            var doc=Json.Read(file);
            Json.Check(doc.Number("schemaVersion")==1,"无效的导入版本");
            Map p=doc.Child("profile");
            Validate(p);
            Add(p,p.Text("name"));
        }
        public void Save() {
            Validate(Current);
            Json.Save(path,new Map{{"schemaVersion",1},{"selected",Selected},{"profiles",List.ToArray()}});
        }
    }
}
