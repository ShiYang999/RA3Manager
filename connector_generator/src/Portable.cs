using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ConnectorGenerator {
    // Shared by the authoring tool and the small, self-contained staging adapter.
    public sealed class OperationRow {
        public string source, target, location, sha256, kind;
    }
    public sealed class StaticPlan {
        public string id,version;
        public int schemaVersion;
        public OperationRow[] files;
    }
    internal static class Portable {
        public static readonly Encoding Utf8=new UTF8Encoding(false,true);
        public static void Require(bool ok,string reason) {
            if(!ok)throw new InvalidDataException(reason);
        }
        public static void Regular(string path) {
            Require((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"拒绝链接路径 · "+Path.GetFileName(path));
        }
        public static string Relative(string value) {
            Require(!String.IsNullOrWhiteSpace(value)&&value.Length<=220,"需要有效的相对路径");
            foreach(string part in value.Split('/')) {
                Require(part.Length!=0 && part.TrimEnd(' ','.')==part &&
                    part.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !part.Contains("\\") &&
                    !Regex.IsMatch(part,@"\A(?:con|prn|aux|nul|conin\$|conout\$|(?:com|lpt)[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant),
                    "不允许的路径段 · "+part);
            }
            return value;
        }
        public static string Under(string parent,string relative,bool optional=false) {
            string path=Path.GetFullPath(parent);
            for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)Regular(d.FullName);
            foreach(string part in Relative(relative).Split('/')) {
                path=Path.Combine(path,part);
                try {Regular(path);}
                catch(FileNotFoundException) {if(!optional)throw;}
                catch(DirectoryNotFoundException) {if(!optional)throw;}
            }
            return path;
        }
        public static string Digest(Stream input) {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
        }
        public static string Digest(string file) {
            using(var input=File.OpenRead(file))return Digest(input);
        }
        public static string Encode(object value) {
            return new JavaScriptSerializer{MaxJsonLength=16777216}.Serialize(value);
        }
        public static T Read<T>(string file,int max=4194304) {
            Regular(file);
            Require(new FileInfo(file).Length<=max,"JSON 超过读取上限");
            return new JavaScriptSerializer{MaxJsonLength=max}.Deserialize<T>(File.ReadAllText(file,Utf8));
        }
        public static string Directive(byte[] payload) {
            Require(payload.Length<=1024,"仅支持一条 add-big 指令");
            string text=Utf8.GetString(payload).TrimStart('\uFEFF').Trim();
            Require(Regex.IsMatch(text,@"\Aadd-big[ \t]+[a-z0-9_-][a-z0-9_.-]*\.big\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant),
                "仅支持单条 add-big 文件名.big，复杂合并需要人工适配");
            return Regex.Replace(text,@"[ \t]+"," ");
        }
        public static byte[] AppendDirective(byte[] existing,byte[] payload) {
            string directive=Directive(payload);
            if(existing==null||existing.Length==0)return payload;
            Require(!existing.Contains((byte)0) && !(existing.Length>1 &&
               ((existing[0]==255&&existing[1]==254)||(existing[0]==254&&existing[1]==255))),
               "无法无损合并 UTF-16 或二进制配置");
            // Inspect ASCII directives only. Preserve non-ASCII bytes literally.
            string view=Encoding.ASCII.GetString(existing).TrimStart('\uFEFF');
            if(existing.Length>=3&&existing[0]==239&&existing[1]==187&&existing[2]==191)view=view.Substring(3);
            foreach(string line in view.Split('\n','\r'))
                if(String.Equals(Regex.Replace(line.Trim(),@"[ \t]+"," "),directive,StringComparison.OrdinalIgnoreCase))return existing;
            string eol=view.Contains("\r\n")?"\r\n":view.Contains("\n")?"\n":view.Contains("\r")?"\r":"\r\n";
            bool lineEnd=view.Length==0||view.EndsWith("\n")||view.EndsWith("\r");
            return existing.Concat(Encoding.ASCII.GetBytes((lineEnd?"":eol)+directive+eol)).ToArray();
        }
    }
}
