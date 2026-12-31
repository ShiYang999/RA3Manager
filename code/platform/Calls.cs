using System;
using System.IO;
using System.Diagnostics;

namespace CoronaPack {
    internal static class Calls {
        public static Map Status(int code,string message) {
            if(String.IsNullOrWhiteSpace(message)) message="操作未完成";
            return new Map{{"success",code==0},{"code",code},{"message",message.Length>2048?message.Substring(0,2047):message}};
        }
        public static Map Run(string runner,string logs,Plugin plugin,Map context,Action started=null) {
            Contract.Validate("context",context,plugin.ProtocolVersion);
            plugin.CheckRequest(context);
            string folder=Paths.Under(logs,context.Text("callId"));
            Json.Check(!Directory.Exists(folder),"重复调用 ID");
            Directory.CreateDirectory(folder);
            string input=Path.Combine(folder,"request.json"),output=Path.Combine(folder,"result.json");
            Json.Save(input,context,true);
            var info=new ProcessStartInfo(runner,"--request "+Paths.Quote(input)+" --result "+Paths.Quote(output)){
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(runner)
            };
            try {
                using(var child=Process.Start(info)) {
                    if(!child.WaitForExit(plugin.Timeout+15000)) {
                        child.Kill();
                        throw new IOException(plugin.Id+" Runner 超时");
                    }
                    var result=Contract.Validate("status",Json.Read(output),plugin.ProtocolVersion);
                    Json.Check(child.ExitCode==(result.Flag("success")?0:1),"Runner 退出码与结果不一致");
                    return result;
                }
            } finally {
                if(started!=null && File.Exists(Path.Combine(folder,"started"))) started();
            }
        }
        public static Map Success(Plugin p,Map result) {
            if(!result.Flag("success")) throw new IOException(p.Id+" ["+result.Number("code")+"] "+result.Text("message"));
            return result;
        }
    }
}
