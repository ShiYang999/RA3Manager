using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Collections.Generic;
using System.IO.MemoryMappedFiles;

namespace CoronaPack {
    // This executable belongs to the bundled adapters only. Third-party packages
    // talk to the same Runner without linking against Engine.cs.
    internal static class PackAdapter {
        static Map Monitor(Map c,string variant) {
            Json.Check(variant=="Online"||variant=="Single","本档位只启用了单机辅助，请先启用副官并应用");
            using(var game=Process.GetProcessById(c.Number("gamePid"))) {
                string data=Path.Combine(c.Text("gameDir"),"Data");
                Json.Check(!game.HasExited && Paths.Windows.Equals(Path.GetDirectoryName(game.MainModule.FileName),data),
                    "未找到对应的游戏进程");
                using(var mapping=MemoryMappedFile.OpenExisting(@"Local\RA3AdjutantRuntime",MemoryMappedFileRights.Read))
                using(var view=mapping.CreateViewAccessor(0,532,MemoryMappedFileAccess.Read)) {
                    int n=view.ReadInt32(8);
                    Json.Check(view.ReadInt32(0)==0x52413352 && view.ReadInt32(4)==1 && n>0 && n<260,"副官尚未就绪");
                    byte[] bytes=new byte[n*2]; view.ReadArray<byte>(12,bytes,0,bytes.Length);
                    Json.Check(Paths.Windows.Equals(System.Text.Encoding.Unicode.GetString(bytes).TrimEnd('\\'),data),
                        "当前副官属于其他游戏目录");
                }
                string dir=Path.Combine(Engine.Plugins,"Adjutant",variant);
                using(Process.Start(new ProcessStartInfo(Path.Combine(dir,"adjutant_launcher.exe")) {
                    WorkingDirectory=dir,UseShellExecute=true })) {}
                return Calls.Status(0,"已打开副官监视器");
            }
        }
        static Map Execute(Map c) {
            var s=c.Child("settings");
            if(c.Text("operation")=="action" && c.Text("actionId")=="monitor") {
                try {return Monitor(c,s.Text("variant"));}
                catch(FileNotFoundException) {return Calls.Status(1001,"副官尚未就绪，请进入主菜单后重试");}
            }
            Json.Check(c.Text("stage")=="static","未声明的调用");
            var files=new byte[Engine.Names.Length][];
            switch(c.Text("pluginId")) {
                case "game60fps":
                    files[0]=Engine.Base(true,s.Text("edition")=="Steam"); break;
                case "disengage":
                    files[0]=Engine.Base(false);
                    Engine.High(files,Int32.Parse(s.Text("fps")),Engine.Tool); break;
                case "coronamt":
                    int mask=0;
                    for(int i=0;i<Engine.Keys.Length;i++) if(s.Flag(Engine.Keys[i].Replace('_','-'))) mask|=1<<i;
                    for(int i=3;i<=5;i++) files[i]=Engine.Asset("CoronaMT",Engine.Names[i]);
                    files[4]=Engine.Tune(files[4],mask); break;
                case "adjutant":
                    var p=new Profile(s.Text("variant")=="Online"?1:0);
                    p.adjutant=s.Text("variant")!="Off";
                    p.zoom=s.Number("zoom"); p.far=p.zoom>100;
                    p.auto=s.Flag("autozoom"); p.repair=s.Flag("autorepair");
                    Engine.LocalFiles(files,p); break;
                default: throw new InvalidDataException("未知的内置适配器");
            }
            var ops=new List<Map>();
            for(int i=0;i<files.Length;i++) if(files[i]!=null) {
                string name=Engine.Names[i];
                Engine.Atomic(Paths.Under(c.Text("stagingDir"),name),files[i]);
                ops.Add(new Map{{"source",name},{"target","Data/"+name},{"sha256",Engine.Hash(files[i])}});
            }
            var result=Calls.Status(0,"暂存完成");
            result["files"]=ops.ToArray();
            return result;
        }
        static int Main() {
            Map result;
            try { result=Execute(Json.Read(Environment.GetEnvironmentVariable("RA3_CONTEXT"))); }
            catch(Exception e) {result=Calls.Status(1002,e.Message);}
            Json.Save(Environment.GetEnvironmentVariable("RA3_RESULT"),result,true);
            return 0;
        }
    }
}
