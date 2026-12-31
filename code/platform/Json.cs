using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

namespace CoronaPack {
    // Protocol objects never instantiate .NET types from a document.
    internal sealed class Map : Dictionary<string,object> {
        public Map() : base(StringComparer.Ordinal) {}
        public object Get(string key, object fallback=null) {
            object x;
            return TryGetValue(key,out x) ? x : fallback;
        }
        public string Text(string key, string fallback="") { return (string)Get(key,fallback); }
        public bool Flag(string key) { return (bool)Get(key,false); }
        public int Number(string key,int fallback=0) { return Convert.ToInt32(Get(key,fallback)); }
        public Map Child(string key) { return (Map)Get(key,new Map()); }
        public object[] Items(string key) { return (object[])Get(key,new object[0]); }
        public IEnumerable<Map> Rows(string key) { return Items(key).Cast<Map>(); }
        public IEnumerable<string> Strings(string key) { return Items(key).Cast<string>(); }
        public Map Clone() { return Json.Parse(Json.Encode(this)); }
    }

    internal sealed class Json {
        public static readonly Encoding Utf8 = new UTF8Encoding(false,true);
        public static string Id() { return Guid.NewGuid().ToString("N"); }
        public static void Check(bool ok,string message) { if(!ok) throw new InvalidDataException(message); }
        public static Map Read(string file) {
            var info=new FileInfo(file);
            Check(info.Exists && info.Length<=4194304 && (info.Attributes&FileAttributes.ReparsePoint)==0,
                "找不到 JSON 或文件无效 "+file);
            try { return Parse(Utf8.GetString(File.ReadAllBytes(file)).TrimStart('\ufeff')); }
            catch(Exception e) { throw new InvalidDataException(Path.GetFileName(file)+" · "+e.Message,e); }
        }
        public static void Save(string file,Map data,bool createOnly=false) {
            var tmp=Path.Combine(Path.GetDirectoryName(file),Path.GetRandomFileName());
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            try {
                var bytes=Utf8.GetBytes(Encode(data));
                using(var s=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    s.Write(bytes,0,bytes.Length);
                    s.Flush(true);
                }
                if(!createOnly && File.Exists(file)) File.Replace(tmp,file,null);
                else File.Move(tmp,file);
            } finally { if(File.Exists(tmp)) File.Delete(tmp); }
        }

        // Only integers occur in the v1 schemas. Reject duplicate keys and trailing data.
        readonly string s;
        int pos;
        Json(string source) { s=source; }
        public static Map Parse(string source) {
            var parser=new Json(source);
            var result=parser.Value(0) as Map;
            Check(result!=null && parser.Next()=='\0' && parser.pos==source.Length,"需要单个 JSON 对象");
            return result;
        }
        char Next() {
            while(pos<s.Length && " \t\n\r".IndexOf(s[pos])>=0) pos++;
            return pos<s.Length?s[pos]:'\0';
        }
        bool Take(char c) { if(Next()!=c) return false; pos++; return true; }
        void Need(char c) { Check(Take(c),"JSON 缺少 "+c+" @"+pos); }
        string Quoted() {
            Need('"');
            var b=new StringBuilder();
            while(pos<s.Length) {
                char c=s[pos++];
                if(c=='"') { string t=b.ToString(); Utf8.GetByteCount(t); return t; }
                Check(c>=32,"字符串中有控制字符");
                if(c=='\\') {
                    char esc=s[pos++];
                    if(esc=='u') {
                        c=(char)UInt16.Parse(s.Substring(pos,4),NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture);
                        pos+=4;
                    } else {
                        int i="\"\\/bfnrt".IndexOf(esc);
                        Check(i>=0,"JSON 转义错误");
                        c="\"\\/\b\f\n\r\t"[i];
                    }
                }
                b.Append(c);
            }
            throw new InvalidDataException("字符串未结束");
        }
        object Value(int depth) {
            Check(depth<=40,"JSON 嵌套过深");
            if(Take('{')) {
                var obj=new Map();
                if(Take('}')) return obj;
                do {
                    string k=Quoted();
                    Check(!obj.ContainsKey(k),"重复字段 "+k);
                    Need(':'); obj.Add(k,Value(depth+1));
                } while(Take(','));
                Need('}'); return obj;
            }
            if(Take('[')) {
                var items=new List<object>();
                if(!Take(']')) {
                    do { items.Add(Value(depth+1)); } while(Take(','));
                    Need(']');
                }
                return items.ToArray();
            }
            if(Next()=='"') return Quoted();
            int start=pos;
            while(pos<s.Length && " \t\r\n,]}".IndexOf(s[pos])<0) pos++;
            string token=s.Substring(start,pos-start);
            if(token=="true") return true;
            if(token=="false") return false;
            Check(Regex.IsMatch(token,@"\A-?(?:0|[1-9][0-9]*)\z"),"无效 JSON 值 @"+start);
            return Int64.Parse(token,CultureInfo.InvariantCulture);
        }

        public static string Encode(object x) {
            if(x is string) return "\""+Regex.Replace((string)x,@"[""\\\x00-\x1f]",
                m=>"\\u"+((int)m.Value[0]).ToString("x4"))+"\"";
            if(x is bool) return (bool)x?"true":"false";
            if(x is long || x is int || x is uint) return Convert.ToString(x,CultureInfo.InvariantCulture);
            if(x is Map) return "{"+String.Join(",",((Map)x).OrderBy(p=>p.Key,StringComparer.Ordinal)
                .Select(p=>Encode(p.Key)+":"+Encode(p.Value)))+"}";
            if(x is IEnumerable) return "["+String.Join(",",((IEnumerable)x).Cast<object>().Select(Encode))+"]";
            throw new InvalidDataException("不支持的 JSON 类型");
        }
    }

    // Only the keywords present in the four embedded contracts are supported.
    internal static class Contract {
        static readonly Dictionary<string,Map> schemas=new Dictionary<string,Map>();
        public static int SchemaVersion(Map doc) {
            object value;
            if(!doc.TryGetValue("schemaVersion",out value)) return 1;
            if(value is int || value is long) {
                long version=Convert.ToInt64(value,CultureInfo.InvariantCulture);
                if(version==1 || version==2) return (int)version;
            }
            return 0;
        }
        public static Map Validate(string name,Map value,int version=1) {
            Json.Check(version==1 || version==2,"不支持的协议版本");
            string resource=name+(version==1?"":".v2")+".schema.json";
            Map schema;
            lock(schemas) {
                if(!schemas.TryGetValue(resource,out schema)) {
                    using(var stream=typeof(Contract).Assembly.GetManifestResourceStream(resource))
                    using(var reader=new StreamReader(stream,Json.Utf8))
                        schemas.Add(resource,schema=Json.Parse(reader.ReadToEnd()));
                }
            }
            string error=Error(schema,schema,value,name);
            Json.Check(error==null,error);
            return value;
        }
        static string Error(Map root,Map rule,object value,string path) {
            if(rule.ContainsKey("$ref")) return Error(root,(Map)root.Child("$defs")[rule.Text("$ref").Substring(8)],value,path);
            var o=value as Map;
            var a=value as object[];
            var t=value as string;
            string type=o!=null?"object":a!=null?"array":t!=null?"string":value is bool?"boolean":"integer";
            var types=rule.Get("type");
            if(types!=null && (types is string ? (string)types!=type : !((object[])types).Contains(type)))
                return path+" 类型不符";
            if(rule.ContainsKey("const") && Json.Encode(value)!=Json.Encode(rule["const"])) return path+" 值不符";
            if(rule.ContainsKey("enum") && !rule.Items("enum").Contains(value)) return path+" 值不在选项中";
            if(t!=null) {
                if(t.Length>rule.Number("maxLength",Int32.MaxValue)) return path+" 过长";
                if(rule.ContainsKey("pattern") && !Regex.IsMatch(t,rule.Text("pattern"),RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(250)))
                    return path+" 格式不符";
            }
            if(type=="integer" && (Convert.ToInt64(value)<Convert.ToInt64(rule.Get("minimum",Int64.MinValue)) ||
                Convert.ToInt64(value)>Convert.ToInt64(rule.Get("maximum",Int64.MaxValue)))) return path+" 超出范围";
            if(o!=null) {
                foreach(string k in rule.Strings("required")) if(!o.ContainsKey(k)) return path+" 缺少 "+k;
                var props=rule.Child("properties");
                foreach(var item in o) {
                    if(rule.ContainsKey("propertyNames") && Error(root,rule.Child("propertyNames"),item.Key,path)!=null)
                        return path+" 无效键名 "+item.Key;
                    object sub=props.Get(item.Key,rule.Get("additionalProperties"));
                    if(sub is bool && !(bool)sub) return path+" 未知字段 "+item.Key;
                    if(sub is Map) {
                        var error=Error(root,(Map)sub,item.Value,path+"."+item.Key);
                        if(error!=null) return error;
                    }
                }
            }
            if(a!=null) {
                if(a.Length<rule.Number("minItems") || a.Length>rule.Number("maxItems",Int32.MaxValue)) return path+" 数量不符";
                if(rule.Flag("uniqueItems") && a.Select(Json.Encode).Distinct().Count()!=a.Length) return path+" 有重复项";
                if(rule.ContainsKey("items")) for(int i=0;i<a.Length;i++) {
                    string error=Error(root,rule.Child("items"),a[i],path+"["+i+"]");
                    if(error!=null) return error;
                }
            }
            Func<Map,bool> matches=sub=>Error(root,sub,value,path)==null;
            if(rule.ContainsKey("not") && matches(rule.Child("not"))) return path+" 包含不允许的值或字段";
            if(rule.ContainsKey("anyOf") && !rule.Rows("anyOf").Any(matches)) return path+" 不符合任一允许格式";
            if(rule.ContainsKey("oneOf") && rule.Rows("oneOf").Count(matches)!=1) return path+" 格式不唯一或无效";
            foreach(var sub in rule.Rows("allOf")) {
                string error=Error(root,sub,value,path);
                if(error!=null) return error;
            }
            if(rule.ContainsKey("if")) {
                string branch=matches(rule.Child("if"))?"then":"else";
                if(rule.ContainsKey(branch)) return Error(root,rule.Child(branch),value,path);
            }
            return null;
        }
    }
}
