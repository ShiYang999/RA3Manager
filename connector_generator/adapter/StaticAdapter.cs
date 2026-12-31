using System;
using System.IO;
using System.Collections.Generic;
using ConnectorGenerator;

internal static class StaticAdapter {
    public sealed class Context {
        public string pluginDir {get;set;}
        public string stagingDir {get;set;}
        public string gameDir {get;set;}
        public string pluginId {get;set;}
        public string pluginVersion {get;set;}
        public int schemaVersion {get;set;}
        public string operation {get;set;}
        public string stage {get;set;}
        public Dictionary<string,string> locations {get;set;}
    }
    static object Run() {
        var c=Portable.Read<Context>(Environment.GetEnvironmentVariable("RA3_CONTEXT"));
        string root=AppDomain.CurrentDomain.BaseDirectory;
        var plan=Portable.Read<StaticPlan>(Portable.Under(root,"static-plan.json"));
        Portable.Require(String.Equals(Path.GetFullPath(c.pluginDir).TrimEnd('\\'),root.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)
            && c.operation=="enable" && c.stage=="static" && c.pluginId==plan.id &&
            c.pluginVersion==plan.version && c.schemaVersion==plan.schemaVersion,"调用与静态适配包不符");
        string stage=Path.GetFullPath(c.stagingDir);
        Portable.Require(Directory.Exists(stage)&&Directory.GetFileSystemEntries(stage).Length==0,"暂存目录需要存在且为空");
        var results=new List<Dictionary<string,object>>();
        foreach(var row in plan.files) {
            string bound=row.location=="game"?c.gameDir:c.locations[row.location];
            Portable.Require(Directory.Exists(bound),"绑定的目录不存在");
            string original=Portable.Under(bound,row.target,true);
            string src=Portable.Under(root,row.source);
            string name="file-"+results.Count.ToString("D4")+".bin";
            string dest=Portable.Under(stage,name,true);
            Portable.Require(!String.Equals(original,dest,StringComparison.OrdinalIgnoreCase),"暂存与部署目标重叠");
            using(var input=File.OpenRead(src)) {
                Portable.Require(Portable.Digest(input)==row.sha256,"资源校验失败 · "+row.source);
                input.Position=0;
                using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write)) {
                    if(row.kind=="file") input.CopyTo(output);
                    else {
                        Portable.Require(row.kind=="config-merge" && input.Length<=1024 &&
                            Path.GetFileName(original).Equals("CustomConfig.txt",StringComparison.OrdinalIgnoreCase),"不支持的合并类型");
                        byte[] old=null;
                        try {
                            using(var current=File.OpenRead(original)) {
                                Portable.Require(current.Length<=4194304,"现有配置过大，停止合并");
                                old=new BinaryReader(current).ReadBytes((int)current.Length);
                            }
                        } catch(FileNotFoundException) {} catch(DirectoryNotFoundException) {}
                        var merged=Portable.AppendDirective(old,new BinaryReader(input).ReadBytes((int)input.Length));
                        output.Write(merged,0,merged.Length);
                    }
                }
            }
            var item=new Dictionary<string,object>{{"source",name},{"target",row.target},{"sha256",Portable.Digest(dest)}};
            if(c.schemaVersion==2)item.Add("location",row.location);
            results.Add(item);
        }
        return new {success=true,code=0,message="静态资源已暂存，配置合并已核对",files=results};
    }
    static int Main() {
        object status;
        try {status=Run();}
        catch(Exception e) {status=new {success=false,code=1001,message=e.GetBaseException().Message};}
        try {
            using(var output=new FileStream(Environment.GetEnvironmentVariable("RA3_RESULT"),FileMode.CreateNew,FileAccess.Write))
            using(var writer=new StreamWriter(output,Portable.Utf8))writer.Write(Portable.Encode(status));
            return 0;
        } catch {return 2;}
    }
}
