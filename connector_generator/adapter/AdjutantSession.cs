using System;
using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using ConnectorGenerator;

internal static class AdjutantSession {
    public sealed class Request {
        public int schemaVersion {get;set;}
        public string pluginId {get;set;}
        public string pluginVersion {get;set;}
        public string pluginDir {get;set;}
        public string operation {get;set;}
        public string stage {get;set;}
        public string actionId {get;set;}
        public int gamePid {get;set;}
        public string gameDir {get;set;}
        public Launch launch {get;set;}
    }
    public sealed class Launch {public string gameFile {get;set;}}
    static object Result(int code,string text){return new {success=code==0,code=code,message=text};}
    static bool Running() {
        bool any=false;
        int session;
        using(var self=Process.GetCurrentProcess())session=self.SessionId;
        foreach(var p in Process.GetProcessesByName("adjutant_launcher"))using(p) {
            try {if(!p.HasExited && p.SessionId==session)any=true;}
            catch(InvalidOperationException) {}
        }
        return any;
    }
    internal static string Status(string text,int pid) {
        // Only complete lines from the launcher's own log. The last status
        // supersedes earlier sessions, including when a new game replaces one.
        int end=text.LastIndexOf('\n');
        if(end<0)return "等待副官日志";
        var lines=text.Substring(0,end).Split('\n');
        for(int i=lines.Length-1;i>=0;i--) {
            var line=lines[i];
            if(line.StartsWith("start:"))break;
            if(!line.StartsWith("status:"))continue;
            var m=Regex.Match(line,@"\Astatus: pid=(\d+) read=(\d+) version=(-?\d+) owner=(-?\d+) installed=(-?\d+)(?:\s|$)");
            if(!m.Success||m.Groups[1].Value!=pid.ToString())return "尚未检测到本局 PID";
            if(m.Groups[2].Value!="0")return "副官尚未连接。请在主菜单选单机或联机并加载";
            if(m.Groups[4].Value!=pid.ToString())return "副官归属与本局 PID 不符";
            string version=m.Groups[3].Value;
            if(version!="32"&&version!="49")return "副官控制版本不匹配";
            if(m.Groups[5].Value.StartsWith("-"))return "加载失败";
            if(m.Groups[5].Value!="1")return "副官仍在初始化";
            return version=="32"?"单机已连接":"联机已连接";
        }
        return "本局尚无副官状态";
    }
    static string Latest(string log,DateTime start,int pid) {
        try {
            if(!File.Exists(log)||File.GetLastWriteTimeUtc(log)<start)return "等待本局副官日志";
            Portable.Regular(log);
            using(var input=new FileStream(log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                if(input.Length>32768)input.Position=input.Length-32768;
                return Status(Encoding.ASCII.GetString(new BinaryReader(input).ReadBytes(32768)),pid);
            }
        } catch(IOException){return "副官日志暂不可读";}
    }
    static object Run(Request c) {
        bool enable=c.operation=="enable" && c.stage=="late";
        bool check=c.operation=="action" && c.actionId=="check";
        string root=AppDomain.CurrentDomain.BaseDirectory;
        Portable.Require(c.schemaVersion==1 && c.gamePid>0 && (enable||check) &&
            String.Equals(Path.GetFullPath(c.pluginDir).TrimEnd('\\'),root.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase),
            "只支持本局 enable late 和 action check");
        var meta=Portable.Read<Request>(Portable.Under(root,"session.json"));
        Portable.Require(meta.pluginId==c.pluginId && meta.pluginVersion==c.pluginVersion,"插件 ID 或版本不匹配");
        string exe=Portable.Under(root,"payload/adjutant_launcher.exe");
        Portable.Require(Portable.Digest(exe)==AdjutantProfile.Sha,"副官程序已改变，需重新核验版本");
        string expected=Portable.Under(c.gameDir,"Data/ra3_1.12.game");
        using(var game=Process.GetProcessById(c.gamePid)) {
            Portable.Require(!game.HasExited && String.Equals(expected,game.MainModule.FileName,StringComparison.OrdinalIgnoreCase)
                && (!enable||c.launch!=null&&String.Equals(expected,Path.GetFullPath(c.launch.gameFile),StringComparison.OrdinalIgnoreCase)),
                "本局游戏进程和部署目录不匹配");
            DateTime start=game.StartTime.ToUniversalTime();
            string log=Path.Combine(Path.GetDirectoryName(exe),"adjutant_launcher.log");
            bool existing=Running();
            if(!existing) {
                if(!enable)return Result(1002,"副官未运行。请确认从部署后的 RA3.exe 启动");
                // Invoke only the verified, user-supplied launcher. Its own mode
                // selection, permissions, and readiness checks remain in effect.
                using(var panel=Process.Start(new ProcessStartInfo(exe){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(exe)}))
                    if(panel==null)return Result(1003,"副官启动器未启动");
            }
            var elapsed=Stopwatch.StartNew();
            string state;
            do {
                if(game.HasExited)return Result(1004,"确认副官状态前本局已退出");
                state=Latest(log,start,c.gamePid);
                bool active=Running();
                if(active && state.EndsWith("已连接"))return Result(0,"PID "+c.gamePid+" · "+state+"，开局回调就绪。未验证局内 AI");
                if(state=="加载失败")return Result(1005,"副官报告加载失败");
                if(!active&&elapsed.ElapsedMilliseconds>12000)return Result(1006,"启动器已退出或权限确认未完成");
                if(!enable)break;
                Thread.Sleep(400);
            } while(elapsed.ElapsedMilliseconds<60000);
            return Result(1007,"PID "+c.gamePid+" · "+state+"。确认主菜单加载完成后点“检查本局连接”。如已有其他目录的面板，请先关闭它再重新启动。");
        }
    }
    static int Main() {
        object status;
        try { status=Run(Portable.Read<Request>(Environment.GetEnvironmentVariable("RA3_CONTEXT"))); }
        catch(Exception e){status=Result(1099,e.GetBaseException().Message);}
        try {
            using(var output=new FileStream(Environment.GetEnvironmentVariable("RA3_RESULT"),FileMode.CreateNew,FileAccess.Write))
            using(var writer=new StreamWriter(output,Portable.Utf8))writer.Write(Portable.Encode(status));
            return 0;
        } catch {return 2;}
    }
}
