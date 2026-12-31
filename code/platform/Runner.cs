using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;

namespace CoronaPack {
    internal static class Runner {
        // Drain both streams independently. A launched helper may inherit a pipe
        // and outlive the script, so waiting for EOF must never block completion.
        static Thread Capture(Stream stream,string file) {
            var thread=new Thread(new ThreadStart(delegate {
                try {
                    using(var output=File.Create(file)) {
                        var buffer=new byte[8192];
                        int n;
                        while((n=stream.Read(buffer,0,buffer.Length))>0)
                            if(output.Length<1048576) { output.Write(buffer,0,n); output.Flush(); }
                    }
                } catch(IOException) {} catch(ObjectDisposedException) {} catch(UnauthorizedAccessException) {}
            }));
            thread.IsBackground=true; thread.Start(); return thread;
        }
        static Map Execute(Map c,string dir) {
            int version=Contract.SchemaVersion(c);
            Json.Check(version==1 || version==2,"不支持的上下文协议版本");
            Contract.Validate("context",c,version);
            var p=new Plugin(c.Text("pluginDir"));
            p.CheckRequest(c);
            string op=c.Text("operation"),phase=c.Text("stage");
            string args=op+(phase!=""?" "+phase:op=="action"?" "+c.Text("actionId"):"");
            string context=Path.Combine(dir,"context.json"),status=Path.Combine(dir,"status.json");
            Json.Check(!File.Exists(status) && !File.Exists(Path.Combine(dir,"started")),"调用目录已使用");
            Json.Save(context,c,true);
            var psi=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"cmd.exe"),
                @"/d /q /v:off /c .\"+p.Command+" "+args) {
                WorkingDirectory=p.Dir,UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardOutput=true,RedirectStandardError=true,RedirectStandardInput=true
            };
            psi.EnvironmentVariables["RA3_CONTEXT"]=context;
            psi.EnvironmentVariables["RA3_RESULT"]=status;
            using(var child=new Process{StartInfo=psi}) {
                try { if(!child.Start()) return Calls.Status(2,"无法启动脚本"); }
                catch(Exception e) { return Calls.Status(2,e.Message); }
                child.StandardInput.Close();
                using(File.Create(Path.Combine(dir,"started"))) {}
                var stdout=Capture(child.StandardOutput.BaseStream,Path.Combine(dir,"stdout.log"));
                var stderr=Capture(child.StandardError.BaseStream,Path.Combine(dir,"stderr.log"));
                if(!child.WaitForExit(p.Timeout)) {
                    try {
                        var stop=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"taskkill.exe"),
                            "/PID "+child.Id+" /T /F"){UseShellExecute=false,CreateNoWindow=true};
                        if(!child.HasExited) using(var proc=Process.Start(stop)) proc.WaitForExit(2000);
                    } catch(Exception) {}
                    try { if(!child.HasExited) child.Kill(); } catch(InvalidOperationException) {}
                    return Calls.Status(3,"调用超时 "+p.Timeout+" ms");
                }
                stdout.Join(50); stderr.Join(50);
                if(child.ExitCode!=0) return Calls.Status(4,"脚本异常退出 "+child.ExitCode);
            }
            if(!File.Exists(status)) return Calls.Status(5,"缺少 status.json");
            try {
                Map r=Contract.Validate("status",Json.Read(status),p.ProtocolVersion);
                Json.Check(r.Flag("success")||r.Number("code")>=1000,"插件错误码必须从 1000 起");
                Json.Check(r.ContainsKey("files")==(phase=="static" && r.Flag("success")),"返回文件清单与调用不符");
                if(r.ContainsKey("files")) {
                    var targets=new HashSet<string>(p.Claims.Select(x=>Plugin.RequestFileKey(x.Text("location","game"),x.Text("target"))),Paths.Windows);
                    foreach(var f in r.Rows("files")) {
                        Paths.Under(c.Text("stagingDir"),f.Text("source"));
                        Json.Check(targets.Remove(Plugin.RequestFileKey(f.Text("location","game"),f.Text("target"))),"重复或未声明的目标");
                    }
                    Json.Check(targets.Count==0,"暂存文件清单不完整");
                }
                return r;
            } catch(Exception e) { return Calls.Status(6,e.Message); }
        }
        static int Main(string[] args) {
            if(args.Length!=4 || args[0]!="--request" || args[2]!="--result") return 2;
            try {
                string input=Path.GetFullPath(args[1]),output=Path.GetFullPath(args[3]),folder=Path.GetDirectoryName(input);
                if(File.Exists(output)||!Paths.Windows.Equals(Path.GetDirectoryName(output),folder)) return 2;
                Paths.Safe(folder);
                var timer=Stopwatch.StartNew();
                Map c=new Map(),result;
                try { c=Json.Read(input); result=Execute(c,folder); }
                catch(Exception e) { result=Calls.Status(1,e.Message); }
                var log=new Map{{"time",DateTime.UtcNow.ToString("o")},{"elapsedMs",timer.ElapsedMilliseconds},
                    {"code",result["code"]},{"message",result["message"]}};
                foreach(string k in new[]{"callId","sessionId","profileId","pluginId","pluginVersion","operation","stage","actionId"})
                    if(c.ContainsKey(k)) log[k]=c[k];
                Json.Save(Path.Combine(folder,"call.json"),log,true);
                Json.Save(output,result,true);
                return result.Flag("success")?0:1;
            } catch(Exception e) { Console.Error.WriteLine(e.Message); return 2; }
        }
    }
}
