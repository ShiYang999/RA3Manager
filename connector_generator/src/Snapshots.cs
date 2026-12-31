using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Security.Cryptography;
using System.Collections.Generic;
using Microsoft.Win32;

namespace ConnectorGenerator {
    internal sealed class Snapshot {
        public readonly Dictionary<string,FileInfoAtTime> Files=new Dictionary<string,FileInfoAtTime>(Scope.Eq);
        public readonly Dictionary<string,string> Registry=new Dictionary<string,string>(Scope.Eq);
        public readonly List<string> Missing=new List<string>();
        public int Skipped;
        long remaining=512L*1024*1024;

        static string Digest(byte[] bytes) {
            using(var sha=SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }
        static Dictionary<string,string> Ini(byte[] bytes) {
            Encoding enc=new UTF8Encoding(false,true);
            if(bytes.Length>1 && bytes[0]==255 && bytes[1]==254) enc=Encoding.Unicode;
            if(bytes.Length>1 && bytes[1]==255 && bytes[0]==254) enc=Encoding.BigEndianUnicode;
            string text;
            try { text=enc.GetString(bytes); }
            catch(DecoderFallbackException) { text=Encoding.Default.GetString(bytes); }
            var keys=new Dictionary<string,string>(Scope.Eq);
            string section="";
            foreach(string part in text.TrimStart('\ufeff').Split('\n')) {
                string line=part.Trim();
                if(line==""||line.StartsWith("#")||line.StartsWith(";"))continue;
                if(line.StartsWith("[")&&line.EndsWith("]")) {section=line+" ";continue;}
                int split=line.IndexOf('=');
                if(split<1||line.Length>16384)continue;
                string key=section+line.Substring(0,split).Trim();
                if(key.Length>128 || key.Any(Char.IsControl)) continue;
                keys[key]=Digest(Encoding.UTF8.GetBytes(line.Substring(split+1)));
                if(keys.Count>2048)break;
            }
            return keys;
        }
        void Add(Scope scope,string file,string rel,Action<string> warn) {
            try {
                var f=new FileInfo(file);
                long length=f.Length;
                var info=new FileInfoAtTime{Bytes=length,WriteUtc=f.LastWriteTimeUtc.ToString("o")};
                Files[rel]=info;
                if(length>32L*1024*1024 || length>remaining) { Skipped++; return; }
                remaining-=length;
                using(var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                    if(input.Length!=length)throw new IOException();
                    if(scope.Options.Ini && length<=262144 && Scope.Eq.Equals(f.Extension,".ini")) {
                        using(var reader=new BinaryReader(input)) {
                            var data=reader.ReadBytes((int)length);
                            info.Keys=Ini(data);
                            info.Sha256=Digest(data);
                        }
                    } else {
                        using(var sha=SHA256.Create())info.Sha256=BitConverter.ToString(sha.ComputeHash(input)).Replace("-","").ToLowerInvariant();
                    }
                }
                f.Refresh();
                if(!f.Exists||length!=f.Length||info.WriteUtc!=f.LastWriteTimeUtc.ToString("o")) {
                    info.Sha256=null;info.Keys=null;
                    warn("读取期间文件有变化，未用于内容匹配 · "+rel);
                }
            } catch(Exception e) {
                if(!Files.ContainsKey(rel))Missing.Add(rel);
                Skipped++;
                warn("文件不可完整读取 · "+rel+" · "+e.GetType().Name);
            }
        }
        void CaptureRegistry(Action<string> warn) {
            const string key=@"Software\Electronic Arts\Electronic Arts\Red Alert 3";
            try {
                using(var reg=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key,false)) {
                    if(reg==null)return;
                    foreach(string name in reg.GetValueNames()) {
                        object data=reg.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                        byte[] raw=data as byte[];
                        if(raw==null)raw=Encoding.UTF8.GetBytes(data is string[]?String.Join("\0",(string[])data):Convert.ToString(data));
                        Registry[name.Length==0?"(默认)":name]=reg.GetValueKind(name)+" "+Digest(raw);
                    }
                }
            } catch(Exception e) {warn("RA3 注册表项读取不完整 · "+e.GetType().Name);Registry.Clear();Missing.Add("HKCU");}
        }
        public static Snapshot Capture(Scope scope,Action<string> warn) {
            var snapshot=new Snapshot();
            // When the byte budget runs out, keep the most useful evidence first.
            var dirs=new Stack<string>(scope.Top.OrderBy(r=>r.Label=="附加"?0:r.Label=="游戏"?1:2).Select(r=>r.Directory));
            while(dirs.Count>0) {
                string dir=dirs.Pop();
                try {
                    if((File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)throw new IOException();
                    foreach(var file in Directory.EnumerateFileSystemEntries(dir)
                        .OrderBy(n=>Scope.Eq.Equals(Path.GetFileName(n),"Data")?2:
                            Scope.Eq.Equals(Path.GetExtension(n),".ini")?0:1).ThenBy(n=>n,Scope.Eq)) {
                        string rel=scope.Relative(file);
                        if(rel==null) {
                            if(scope.Roots.Any(r=>Scope.Eq.Equals(r.Directory,file)))dirs.Push(file);
                            continue;
                        }
                        try {
                            var attrs=File.GetAttributes(file);
                            if((attrs&FileAttributes.ReparsePoint)!=0) {
                                snapshot.Missing.Add(rel);warn("跳过链接 · "+rel);continue;
                            }
                            if((attrs&FileAttributes.Directory)!=0)dirs.Push(file);
                            else snapshot.Add(scope,file,rel,warn);
                        } catch(Exception e) {snapshot.Missing.Add(rel);warn("跳过不可用的路径 · "+rel+" · "+e.GetType().Name);}
                        if(snapshot.Files.Count>40000) throw new InvalidDataException("观察范围超过 40000 个文件，请缩小目录。");
                    }
                } catch(InvalidDataException) {throw;}
                catch(Exception e) {
                    var rel=scope.Relative(dir);
                    if(rel==null) {
                        foreach(var root in scope.Roots.Where(r=>Scope.Eq.Equals(r.Directory,dir)))snapshot.Missing.Add(root.Label);
                    } else snapshot.Missing.Add(rel);
                    warn("目录无法完整读取 · "+(rel??"根目录")+" · "+e.GetType().Name);
                }
            }
            if(scope.Options.Registry)snapshot.CaptureRegistry(warn);
            return snapshot;
        }
        bool Unknown(string path) {
            return Missing.Any(item=>Scope.Eq.Equals(path,item)||path.StartsWith(item+"/",StringComparison.OrdinalIgnoreCase));
        }
        static string[] DiffKeys(Dictionary<string,string> oldSet,Dictionary<string,string> newSet) {
            var old=oldSet??new Dictionary<string,string>(Scope.Eq);
            var now=newSet??new Dictionary<string,string>(Scope.Eq);
            var result=new List<string>();
            foreach(var key in old.Keys.Union(now.Keys,Scope.Eq).OrderBy(k=>k,Scope.Eq)) {
                if(!old.ContainsKey(key))result.Add("+ "+key);
                else if(!now.ContainsKey(key))result.Add("- "+key);
                else if(old[key]!=now[key])result.Add("~ "+key);
            }
            return result.ToArray();
        }
        public Checkpoint Compare(Snapshot end,long ms,string label) {
            var point=new Checkpoint{Ms=ms,Name=label};
            var sources=Files.Where(pair=>pair.Key.StartsWith("插件/") && pair.Value.Sha256!=null && pair.Value.Bytes>0)
                .ToLookup(pair=>pair.Value.Sha256,pair=>pair.Key);
            foreach(string path in Files.Keys.Union(end.Files.Keys,Scope.Eq).OrderBy(k=>k,Scope.Eq)) {
                FileInfoAtTime a,b;
                Files.TryGetValue(path,out a);end.Files.TryGetValue(path,out b);
                string kind;
                if(Unknown(path)||end.Unknown(path))kind="未核实";
                else if(a==null)kind="新增";
                else if(b==null)kind="删除";
                else if(a.Sha256!=null && b.Sha256!=null) {
                    if(a.Sha256==b.Sha256)continue;
                    kind="内容变化";
                } else if(a.Bytes!=b.Bytes||a.WriteUtc!=b.WriteUtc)kind="元数据变化";
                else continue;
                var row=new Change{Path=path,Kind=kind,Before=a,After=b,Sources=new string[0],IniKeys=new string[0]};
                if(b!=null && b.Sha256!=null && path.StartsWith("游戏/"))row.Sources=sources[b.Sha256].Take(20).ToArray();
                if(kind!="未核实" && (a==null||a.Keys!=null) && (b==null||b.Keys!=null))
                    row.IniKeys=DiffKeys(a==null?null:a.Keys,b==null?null:b.Keys);
                point.Changes.Add(row);
            }
            if(!Missing.Contains("HKCU")&&!end.Missing.Contains("HKCU"))
                point.RegistryChanges.AddRange(DiffKeys(Registry,end.Registry));
            return point;
        }
    }
}
