using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Reflection;
using System.IO.Compression;
using System.Collections.Generic;

namespace ConnectorGenerator {
    public sealed class InputFile {
        public string payload {get;set;}
        public string target {get;set;}
        public string kind {get;set;}
        public string sha256 {get;set;}
    }
    public sealed class InputManifest {
        public int schema {get;set;}
        public string packageId {get;set;}
        public InputFile[] files {get;set;}
    }
    internal sealed class Mapping {
        public string Source,Target,Hash,Kind,Area,Proof;
        public bool Risk;
    }
    internal sealed class Builder {
        public readonly List<Mapping> Rows=new List<Mapping>();
        public readonly List<string> Notes=new List<string>();
        public readonly string Root,DefaultId,DefaultName;
        public string DefaultVersion {get{return Session?"1.1.0":"1.0.0";}}
        public readonly bool Declared,Session;
        public readonly bool Corona;
        public bool NeedsLocation {get {return Rows.Any(r=>r.Area=="附加"||r.Area=="待选");}}
        public static bool ValidId(string value) {
            return value!=null&&value.Length<=64 && Regex.IsMatch(value,@"\A[a-z][a-z0-9]*(?:[.-][a-z0-9]+)*\z") &&
                !Regex.IsMatch(value,@"\A(?:aux|con|nul|prn|com[0-9]|lpt[0-9])(?:\.|\z)");
        }
        static string IdOf(string name) {
            string result=Regex.Replace(name.ToLowerInvariant(),"[^a-z0-9]+","-").Trim('-');
            if(ValidId(result))return result;
            using(var stream=new MemoryStream(Portable.Utf8.GetBytes(name)))return "plugin-"+Portable.Digest(stream).Substring(0,10);
        }
        static bool Eligible(string target) {
            string first=target.Split('/')[0].ToLowerInvariant();
            if(first=="ra3.exe"||first=="ra3runtime"||first=="plugins"||first=="backup")return false;
            if(target.Split('/').Any(t=>t.StartsWith(".")||Regex.IsMatch(t,@"\A(?:logs?|cache|temp|saves?|backups?|reports|transactions)\z",RegexOptions.IgnoreCase)))return false;
            return !Regex.IsMatch(target,@"\.(?:log|tmp|bak|sav|dmp|ra3replay|ra3skirmish|old|lnk|url|pdb|zip|7z|rar)\z",RegexOptions.IgnoreCase);
        }
        public static Evidence ReadReport(string filename) {
            var data=Portable.Read<Evidence>(filename,33554432);
            Portable.Require(data.Format==1 && data.Final!=null && data.Final.Changes!=null && data.PluginFiles!=null,
                "需要本工具导出的 evidence.json");
            return data;
        }
        public Builder(string entry,Evidence data) {
            string path=entry.Trim().Trim('"');
            Portable.Require(!String.IsNullOrWhiteSpace(path),"请先选择原插件包目录或入口文件");
            if(File.Exists(path))path=Path.GetDirectoryName(Path.GetFullPath(path));
            Root=Scope.Normalize(path);
            DefaultName=Path.GetFileName(Root);
            DefaultId=IdOf(DefaultName);
            string[] launchers={"adjutant_launcher.exe","payload/adjutant_launcher.exe"};
            foreach(string launcher in launchers) {
                string candidate=Portable.Under(Root,launcher,true);
                if(!File.Exists(candidate)||Portable.Digest(candidate)!=AdjutantProfile.Sha)continue;
                if(data!=null)Portable.Require(data.PluginFiles.Any(p=>p.Value!=null && p.Value.Sha256==AdjutantProfile.Sha),
                    "报告与所选副官版本不匹配");
                Session=Declared=true;DefaultId="adjutant-launcher";DefaultName="RA3 副官 2.9.1 · 本局连接";
                Rows.Add(new Mapping{Source=launcher,Hash=AdjutantProfile.Sha,Kind="session",Target="游戏创建后 · 检查本局连接",Area="B2",Proof="已识别 2.9.1 统一版"});
                Notes.Add("B2 · 从部署后的 RA3.exe 启动，自动打开副官。需在主菜单选择模式并加载。只在本局日志确认连接后返回成功，最多等待 60 秒。");
                Notes.Add("已有同 ID 插件时先保留旧版，勿同时放入两个同 ID 目录。");
                return;
            }
            string manifest=Path.Combine(Root,"manifest.json");
            if(File.Exists(manifest)) {
                var doc=Portable.Read<InputManifest>(Portable.Under(Root,"manifest.json"));
                if(doc.schema==1 && doc.files!=null && doc.files.Length>0 && ValidId(doc.packageId)) {
                    Declared=true;
                    DefaultId=doc.packageId;
                    Portable.Require(doc.files.Length<=512,"清单超过 512 个目标");
                    Corona=doc.files.Any(f=>f.target!=null && f.target.Replace('\\','/').StartsWith("CoronaData/Corona/",StringComparison.OrdinalIgnoreCase));
                    foreach(var f in doc.files) {
                        string source=Portable.Relative((f.payload??"").Replace('\\','/'));
                        string target=Portable.Relative((f.target??"").Replace('\\','/'));
                        Portable.Require(Eligible(target),"不支持该清单目标 · "+target);
                        Portable.Require(f.kind=="file"||f.kind=="config-merge","不支持的清单操作 · "+f.kind);
                        string src=Portable.Under(Root,source);
                        string hash=Portable.Digest(src);
                        Portable.Require(Scope.Eq.Equals(f.sha256,hash),"清单摘要与原资源不符 · "+source);
                        string proof="清单与原资源一致";
                        if(f.kind=="config-merge") {
                            Portable.Require(Scope.Eq.Equals(Path.GetFileName(target),"CustomConfig.txt")&&new FileInfo(src).Length<=1024,
                                "暂仅支持 CustomConfig.txt 的 add-big 合并");
                            proof="合并 · "+Portable.Directive(File.ReadAllBytes(src));
                        }
                        var row=new Mapping {Source=source,Hash=hash,Kind=f.kind,Target=target,Area="待选",Proof=proof};
                        if(data!=null) {
                            FileInfoAtTime prior;
                            if(data.PluginFiles.TryGetValue("插件/"+source,out prior) && prior.Sha256!=null)
                                Portable.Require(hash==prior.Sha256,"当前资源与录制的插件版本不一致 · "+source);
                            var seen=data.Final.Changes.Where(c=>Scope.Eq.Equals(c.Path,"游戏/"+target)||Scope.Eq.Equals(c.Path,"附加/"+target)).ToList();
                            if(seen.Count==1) {
                                var sample=seen[0];
                                row.Area=sample.Path.Split('/')[0];
                                if(sample.After==null||sample.Kind=="未核实"||sample.After.Sha256==null) {
                                    row.Proof+=" · 结束状态未确认";row.Risk=true;
                                } else if(sample.After.Sha256!=hash && f.kind=="file") {
                                    row.Proof="版本不同 · 将使用原包";row.Risk=true;
                                    Notes.Add(target+" 的最终摘要不同，原包 "+hash.Substring(0,12)+"，报告 "+sample.After.Sha256.Substring(0,Math.Min(12,sample.After.Sha256.Length)));
                                } else if(f.kind=="file")row.Proof="清单、录制与原包一致";
                            } else if(seen.Count==0) {row.Proof+=" · 未观察到";row.Risk=true;}
                            else throw new InvalidDataException("同一目标同时出现在游戏和附加目录，请单独核对 · "+target);
                        }
                        Rows.Add(row);
                    }
                    var roots=Rows.Where(r=>r.Area!="待选").Select(r=>r.Area).Distinct().ToArray();
                    if(roots.Length==1)foreach(var row in Rows.Where(r=>r.Area=="待选"))row.Area=roots[0];
                    if(Corona&&Rows.All(r=>r.Area=="待选"))foreach(var row in Rows)row.Area="附加";
                    Notes.Add("已读取 manifest.json。仅处理 files 声明，未执行安装脚本，不包含额外启动逻辑。");
                    return;
                }
                throw new InvalidDataException("不能确定 manifest.json 的安装规则。仅支持 schema 1、packageId 和 files 清单。");
            }
            Portable.Require(data!=null,"此目录没有兼容的 manifest.json。请先录制插件安装过程，或载入先前的 evidence.json。");
            var sources=data.PluginFiles.Where(p=>p.Key.StartsWith("插件/")&&p.Value!=null&&p.Value.Bytes>0&&p.Value.Sha256!=null)
                .ToLookup(p=>p.Value.Sha256,p=>p.Key.Substring(3));
            foreach(var c in data.Final.Changes) {
                if(!(c.Path.StartsWith("游戏/")||c.Path.StartsWith("附加/"))||c.After==null||c.Kind=="未核实")continue;
                string target=Portable.Relative(c.Path.Substring(3));
                if(!Eligible(target))continue;
                var matches=sources[c.After.Sha256].Distinct(Scope.Eq).ToArray();
                if(matches.Length!=1) {
                    Notes.Add("跳过 · "+target+(matches.Length==0?" 没有同内容原资源":" 有多个同内容来源"));
                    continue;
                }
                string rel=Portable.Relative(matches[0]);
                Portable.Require(Portable.Digest(Portable.Under(Root,rel))==c.After.Sha256,"原资源已变化 · "+rel);
                bool risk=c.Before!=null||Regex.IsMatch(target,@"\.(?:ini|json|cfg|txt|xml|config|bat|cmd|ps1|exe|game|vbs|js)\z",RegexOptions.IgnoreCase);
                Rows.Add(new Mapping {Source=rel,Target=target,Hash=c.After.Sha256,Area=c.Path.Split('/')[0],Kind="file",
                    Proof=risk?"整文件替换 · 需确认":"唯一 SHA-256 匹配",Risk=risk});
            }
            Notes.Add("仅列出最终差异中可唯一匹配的文件。配置、已有文件和程序默认不选。整文件复制不能保留原配置。");
            if(data.Events.Any(e=>e.Subject.StartsWith("插件/") && (e.Kind=="进程已在运行"||e.Kind=="发现进程")))Notes.Insert(0,"本轮还有插件进程。此适配包只覆盖已选文件，不能自动复现每局操作。");
            if(data.Points.Count>0)Notes.Add("阶段快照仅作参考。结束前已还原的文件不自动部署。");
            if(Rows.Count==0)Notes.Insert(0,"未找到可靠映射。请从安装前重新录制，或补充原始清单。");
        }
        static void Write(string path,string text) {File.WriteAllText(path,text,Portable.Utf8);}
        public string Export(string output,string id,string name,string version,string external,string label,
                             string defaultArea,string markerText,Mapping[] selected,bool confirmed) {
            Portable.Require(ValidId(id),"插件 ID 请用小写英文字母开头，最多 64 位，可用数字、短横线和点");
            Portable.Require(!String.IsNullOrWhiteSpace(name)&&name.Length<=128&&!name.Any(Char.IsControl),"请填写插件名称，最多 128 个字符");
            Portable.Require(version.Length<=32&&Regex.IsMatch(version,@"\A(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}\z"),"版本号应为三段数字");
            Portable.Require(selected.Length>0&&selected.Length<=512 && selected.Distinct().Count()==selected.Length &&
                selected.All(Rows.Contains) && (!Declared||selected.Length==Rows.Count),"请勾选需要的文件。已识别的清单必须完整导出");
            Portable.Require(confirmed||!selected.Any(r=>r.Risk),"有待确认的文件，请先核实版本和覆盖方式");
            Func<Mapping,string> area=r=>r.Area=="待选"?defaultArea:r.Area;
            Portable.Require(Session||selected.All(r=>area(r)=="游戏"||area(r)=="附加"),"请先指定安装根目录");
            bool outside=selected.Any(r=>area(r)=="附加");
            bool generated=!Session&&selected.Any(r=>r.Kind!="file");
            int protocol=outside?2:1;
            var manifest=new Dictionary<string,object>{{"schemaVersion",protocol},{"id",id},{"name",name},{"version",version},
                {"lifecycle",new { @static=true,runtime="none"}}};
            if(outside) {
                Portable.Require(ValidId(external)&&external!="game"&&!String.IsNullOrWhiteSpace(label)&&label.Length<=128,
                    "附加位置需要有效的 ID（game 保留）和名称");
                var loc=new Dictionary<string,object>{{"id",external},{"role","target"},{"kind","directory"},{"label",label}};
                var markers=markerText.Split(new[]{';','；'},StringSplitOptions.RemoveEmptyEntries)
                    .Select(m=>Portable.Relative(m.Trim().Replace('\\','/'))).Distinct(Scope.Eq).ToArray();
                if(markers.Length>0)loc.Add("markers",markers);
                manifest.Add("locations",new[]{loc});
            }
            var operations=new List<OperationRow>();
            var claims=new List<Dictionary<string,string>>();
            foreach(var row in selected) {
                string where=area(row)=="附加"?external:"game";
                string target=Portable.Relative(row.Target);
                Portable.Require(Eligible(target),"目标为保留路径或临时文件");
                Portable.Require(!operations.Any(o=>o.location==where && (Scope.Eq.Equals(o.target,target)||
                    o.target.StartsWith(target+"/",StringComparison.OrdinalIgnoreCase)||target.StartsWith(o.target+"/",StringComparison.OrdinalIgnoreCase))),
                    "目标重复或相互包含 · "+target);
                string relative=Session?"payload/adjutant_launcher.exe":Portable.Relative("payload/"+operations.Count.ToString("D3")+"/"+Path.GetFileName(row.Source));
                var claim=new Dictionary<string,string>{{"target",target}};
                if(outside)claim["location"]=where;
                if(!generated)claim["source"]=relative;
                claims.Add(claim);
                operations.Add(new OperationRow {source=relative,target=target,location=where,kind=row.Kind,sha256=row.Hash});
            }
            if(!Session)manifest.Add("claims",claims);
            string outputDir=Directory.CreateDirectory(output).FullName;
            Portable.Require(!new Root("",outputDir).Contains(Root),"请勿把原插件放在输出目录中");
            Portable.Regular(outputDir);
            string dest=Path.Combine(outputDir,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));
            string stage=dest+".partial";
            string folder=Path.Combine(stage,id);
            Portable.Require(!Directory.Exists(stage)&&!Directory.Exists(dest),"输出目录已存在");
            Directory.CreateDirectory(folder);
            for(int i=0;i<operations.Count;i++) {
                string src=Portable.Under(Root,selected[i].Source);
                string to=Portable.Under(folder,operations[i].source,true);
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(src,to,false);
                Portable.Require(Portable.Digest(to)==operations[i].sha256,"复制过程中资源发生变化 · "+selected[i].Source);
            }
            if(Session) {
                manifest["lifecycle"]=new {@static=false,runtime="late"};
                manifest["connector"]=new {command=new[]{"connector.cmd"},timeoutMs=90000};
                manifest["resources"]=new[]{"SessionAdapter.exe","session.json","payload/adjutant_launcher.exe"};
                manifest["ui"]=new {buttons=new[]{new {label="检查本局连接",action="check",requiresGame=true}}};
                Write(Path.Combine(folder,"session.json"),Portable.Encode(new {pluginId=id,pluginVersion=version}));
                Write(Path.Combine(folder,"connector.cmd"),"@echo off\r\n.\\SessionAdapter.exe\r\nexit /b %errorlevel%\r\n");
                using(var input=typeof(Builder).Assembly.GetManifestResourceStream("adapter/SessionAdapter.exe"))
                using(var bin=new FileStream(Path.Combine(folder,"SessionAdapter.exe"),FileMode.CreateNew,FileAccess.Write))input.CopyTo(bin);
            } else if(generated) {
                manifest["connector"]=new {command=new[]{"connector.cmd"},timeoutMs=60000};
                manifest["resources"]=new[]{"StaticAdapter.exe","static-plan.json"}.Concat(operations.Select(o=>o.source)).ToArray();
                Write(Path.Combine(folder,"static-plan.json"),Portable.Encode(new StaticPlan{id=id,version=version,schemaVersion=protocol,files=operations.ToArray()}));
                Write(Path.Combine(folder,"connector.cmd"),"@echo off\r\n.\\StaticAdapter.exe\r\nexit /b %errorlevel%\r\n");
                using(var input=typeof(Builder).Assembly.GetManifestResourceStream("adapter/StaticAdapter.exe"))
                using(var bin=new FileStream(Path.Combine(folder,"StaticAdapter.exe"),FileMode.CreateNew,FileAccess.Write))input.CopyTo(bin);
            }
            Write(Path.Combine(folder,"plugin.json"),Portable.Encode(manifest));
            Write(Path.Combine(stage,"生成说明.txt"),name+"  "+version+"  ·  Connector v"+protocol+(Session?"  ·  B2 游戏创建后运行\r\n":"  ·  A 类静态部署\r\n")+
                (Session?"以本局 PID 和副官日志为准，主菜单需手动选择加载。副官可能显示系统权限提示。":generated?"静态生成和 add-big 配置合并。":"纯复制清单，由管理器直接部署，无需脚本。")+
                "\r\n解压 ZIP 到 Manager 的 Plugins，刷新插件。"+(outside?"在外部目录绑定 "+external+"。":"")+
                "\r\n仅核对资源摘要，未运行原始插件或验证游戏功能。未识别的动作不包含在内。\r\n"+
                String.Join("\r\n",selected.Select((r,i)=>(Session?"B2":operations[i].location)+"/"+r.Target+"  ←  "+r.Source+"  "+r.Proof))+
                "\r\n"+String.Join("\r\n",Notes));
            using(var file=File.Open(Path.Combine(stage,id+".zip"),FileMode.CreateNew))
            using(var zip=new ZipArchive(file,ZipArchiveMode.Create,false,Encoding.UTF8)) {
                foreach(string item in Directory.GetFiles(folder,"*",SearchOption.AllDirectories)) {
                    string path=id+"/"+item.Substring(folder.Length+1).Replace('\\','/');
                    using(var input=File.OpenRead(item))
                    using(var destFile=zip.CreateEntry(path,CompressionLevel.Optimal).Open())input.CopyTo(destFile);
                }
            }
            Directory.Move(stage,dest);
            return dest;
        }
    }
}
