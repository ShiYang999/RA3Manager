using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace ConnectorGenerator {
    public sealed class RuntimeEntry {
        public string id {get;set;}
    }
    public sealed class RuntimeList {
        public RuntimeEntry[] late {get;set;}
    }
    internal static class ExecutorProbe {
        // Match only the Manager's fixed log lines. Never export launch arguments,
        // absolute paths, a plugin's free-form message or a historical session.
        static readonly Regex Created=new Regex(@"\b(?:created|discovered) ([1-9][0-9]*)(?:\s|$)");
        static readonly Regex Result=new Regex(@"\blate (ok|failed|skipped) ([a-z][a-z0-9.-]{0,63})(?:\s|$)");
        public static void Inspect(string game,Evidence d,Action<string> warn) {
            string runtime=Path.Combine(game,"RA3Runtime","runtime.json");
            if(!File.Exists(runtime))return;
            try {
                var doc=Portable.Read<RuntimeList>(Portable.Under(game,"RA3Runtime/runtime.json"));
                var tasks=(doc.late??new RuntimeEntry[0]).Where(x=>x!=null&&Builder.ValidId(x.id)).Select(x=>x.id).ToArray();
                if(tasks.Length==0)return;
                d.ExecutorChecks.Add("已部署的 B2 队列 · "+String.Join("、",tasks));
                var pids=new HashSet<int>(d.Events.Where(e=>e.Kind=="发现游戏"&&e.Pid!=null).Select(e=>e.Pid.Value));
                if(pids.Count==0){d.ExecutorChecks.Add("本轮未捕获新游戏进程，无法核实是否调用 B2。");return;}
                var seen=new HashSet<int>();
                var files=d.Final.Changes.Where(c=>c.After!=null&&c.Kind!="未核实" &&
                    Regex.IsMatch(c.Path,@"\A游戏/RA3Runtime/Logs/[^/]+/session\.log\z",RegexOptions.IgnoreCase)).ToList();
                foreach(var file in files.Take(32)) {
                    string path=Portable.Under(game,file.Path.Substring(3));
                    if(new FileInfo(path).Length>1048576)continue;
                    int pid=0;
                    using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                    using(var reader=new StreamReader(stream,Encoding.UTF8)) {
                        for(int i=0;i<10000&&!reader.EndOfStream;i++) {
                            string line=reader.ReadLine()??"";
                            var begin=Created.Match(line);
                            if(begin.Success) {
                                Int32.TryParse(begin.Groups[1].Value,out pid);
                                if(pids.Contains(pid))seen.Add(pid);
                                continue;
                            }
                            var status=Result.Match(line);
                            if(!pids.Contains(pid)||!status.Success||!tasks.Contains(status.Groups[2].Value))continue;
                            string outcome=status.Groups[1].Value;
                            d.ExecutorChecks.Add("PID "+pid+" · "+status.Groups[2].Value+" · "+
                               (outcome=="ok"?"Connector 返回成功（不等同于局内功能成功）":outcome=="failed"?"调用失败":"已跳过"));
                        }
                    }
                }
                foreach(int pid in pids.Where(p=>!seen.Contains(p)))
                    d.ExecutorChecks.Add("PID "+pid+" · 有 B2 清单，未发现对应的调度记录。请核对启动入口、监听器及日志是否可读，无法确认 B2 已执行。");
            } catch(Exception ex) {warn("运行清单或本局日志未能核对 · "+ex.GetType().Name);}
        }
    }
}
