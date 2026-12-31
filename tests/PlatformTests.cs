using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using CoronaPack;

class PlatformTests {
    static int count;
    static readonly string root=Path.Combine(Path.GetTempPath(),"RA3 测试 "+Json.Id());
    static string data,game,plugins;
    static Deployment deploy;
    static string Home(string name) {return Path.Combine(Engine.Home,name);}
    static void Assert(bool ok,string label) {
        if(!ok) throw new Exception(label);
        count++; Console.WriteLine("PASS "+label);
    }
    static void Reject(Action action,string label) {
        try {action();}
        catch(Exception e) {Assert(e.Message.Contains(label),label+" · "+e.Message);return;}
        throw new Exception("unexpected success "+label);
    }
    static void NewGame() {
        game=Path.Combine(root,Json.Id());
        data=Path.Combine(game,"Data");
        Directory.CreateDirectory(data);
        File.Copy(Home("FakeGame.exe"),Path.Combine(data,Engine.Game));
        File.WriteAllText(Path.Combine(game,"RA3.exe"),"original launcher");
        deploy=new Deployment(new Engine(game));
    }
    static Map ProfileOf(params string[] ids) {
        var x=Profiles.Empty("测试"); x["enabled"]=ids;return x;
    }
    static Map Manifest(string id,string phase,bool exit,string target=null, string dependency=null) {
        var doc=new Map{{"schemaVersion",1},{"id",id},{"name",id},{"version","1.0.0"},
            {"lifecycle",new Map{{"static",target!=null},{"runtime",phase},{"onExit",exit}}},
            {"connector",new Map{{"command",new[]{"connector.cmd"}},{"timeoutMs",1200}}}};
        if(target!=null) doc["claims"]=new[]{new Map{{"source","asset.txt"},{"target",target}}};
        if(dependency!=null) doc["dependencies"]=new[]{new Map{{"id",dependency},{"forStage",phase},{"requiresStage",phase}}};
        return doc;
    }
    const string ok="echo {\"success\":true,\"code\":0,\"message\":\"ok\"}>\"%RA3_RESULT%\"";
    static void Package(Map doc,string body) {
        var dir=Path.Combine(plugins,doc.Text("id"));
        Directory.CreateDirectory(dir);
        Json.Save(Path.Combine(dir,"plugin.json"),doc);
        File.WriteAllText(Path.Combine(dir,"asset.txt"),doc.Text("id"));
        File.WriteAllText(Path.Combine(dir,"connector.cmd"),"@echo off\r\n"+body+"\r\nexit /b 0\r\n");
    }
    static Plan Make(params string[] ids) {return new Plan(new Catalog(plugins),ProfileOf(ids),game);}
    static Map LocationMap(string id,string role,string kind,params string[] markers) {
        var location=new Map{{"id",id},{"label",id},{"role",role},{"kind",kind}};
        if(markers.Length>0) location["markers"]=markers;
        return location;
    }
    static Map MakeWith(Map bindings,params string[] ids) {
        return new Plan(new Catalog(plugins),ProfileOf(ids),game,bindings);
    }
    static void Checks() {
        plugins=Path.Combine(root,"catalog");
        var a=Manifest("a","none",false,"Data/item.txt");
        a["ui"]=new Map{{"buttons",new[]{new Map{{"label","open"},{"action","monitor"}}}}};
        a["actions"]=new string[]{"internal"};
        Package(a,"if not \"%1 %2\"==\"action monitor\" exit /b 7\r\n"+ok);
        Package(Manifest("b","none",false,"data/ITEM.txt"),ok);
        Package(Manifest("cycle1","early",false,null,"cycle2"),ok);
        Package(Manifest("cycle2","early",false,null,"cycle1"),ok);
        Package(Manifest("broken","early",false,null,"missing"),ok);
        Package(Manifest("escape","none",false,"../item"),ok);
        Package(Manifest("reserved","none",false,"ra3.EXE"),ok);
        var dup=Manifest("dup","early",false);
        Package(dup,ok);
        Directory.CreateDirectory(Path.Combine(plugins,"copy"));
        Json.Save(Path.Combine(plugins,"copy","plugin.json"),dup);
        var catalog=new Catalog(plugins);
        Assert(catalog.Errors.Count==3 && !catalog.All.ContainsKey("dup") && catalog.Find("a").Buttons.Count()==1,"scan isolation and hidden actions");
        Assert(!Directory.Exists(Home("Logs\\Calls")),"no script calls on scan");
        Reject(()=>Make("a","b"),"文件冲突");
        Reject(()=>Make("cycle1"),"循环依赖");
        Reject(()=>Make("broken"),"缺失");
        var bad=Manifest("bad","none",false,"Data/bad");
        bad["claims"]=new[]{new Map{{"target","Data/bad"}}};
        Package(bad,ok);
        Reject(()=>deploy.Apply(Make("bad")),"文件清单");
        Assert(!File.Exists(Path.Combine(data,"bad")) && deploy.Tx.Applied.Count==0,"stage failure leaves prior state");
        Directory.CreateDirectory(Engine.Config);
        var legacyProfile=Path.Combine(Engine.Config,"Custom.ini");
        var custom=new Profile(2);
        custom.zoom=135;
        File.WriteAllText(legacyProfile,"Profile="+custom.Encode());
        var profiles=new Profiles(false);
        Assert(profiles.List[2].Child("settings").Child("adjutant").Number("zoom")==135,"import legacy profile");

        Assert(profiles.List.Count==3,"factory profiles");
        var original=profiles.Current;
        profiles.Add(original,"副本");
        profiles.Current.Child("settings").Child("adjutant")["zoom"]=120;
        profiles.Save();
        Assert(original.Child("settings").Child("adjutant").Number("zoom")==150,"independent settings");
        var file=Path.Combine(root,"export.json");
        profiles.Export(file);
        profiles.Import(file);
        Assert(new Profiles(false).List.Count==5 && profiles.Current.Child("settings").Child("adjutant").Number("zoom")==120,"profile roundtrip");
        deploy.Apply(Make("a"));
        var before=Json.Encode(deploy.Tx.Applied);
        Assert(File.ReadAllText(Path.Combine(data,"item.txt"))=="a" && File.ReadAllText(Path.Combine(game,"RA3.exe"))=="original launcher","pure A without launcher replacement");
        Package(a,"exit /b 20");
        Assert(deploy.Operate("a","monitor")=="ok" && Json.Encode(deploy.Tx.Applied)==before,"pinned action without redeployment");
        deploy.Tx.TestPoint=i=>{throw new IOException("fault");};
        Reject(()=>deploy.Apply(Make()),"回滚");
        deploy.Tx.TestPoint=null;
        Assert(File.Exists(Path.Combine(data,"item.txt")) && Json.Encode(deploy.Tx.Applied)==before,"original applied record after rollback");
        File.WriteAllText(Path.Combine(data,"item.txt"),"external");
        deploy.Tx.Legacy.Confirm=s=>false;
        try {deploy.Apply(null);throw new Exception("expected cancel");}catch(OperationCanceledException){}
        Assert(File.ReadAllText(Path.Combine(data,"item.txt"))=="external","external file cancel");
        deploy.Tx.Legacy.Confirm=s=>true;
        deploy.Apply(null);
        Assert(!File.Exists(Path.Combine(data,"item.txt")),"restore with conflict backup");
        Assert(File.ReadAllText(legacyProfile)=="Profile="+custom.Encode(),"preserve legacy config");
        var lifecycle=Manifest("cleanup","none",false,"Data/tool.txt");
        lifecycle.Child("lifecycle")["disable"]=true;
        lifecycle.Child("lifecycle")["status"]=true;
        Package(lifecycle,"if \"%1\"==\"disable\" exit /b 13\r\n"+ok);
        deploy.Apply(Make("cleanup"));
        Assert(deploy.Operate("cleanup",null)=="ok","status from applied snapshot");
        Reject(()=>deploy.Apply(null),"脚本异常退出");
        Assert(File.Exists(Path.Combine(data,"tool.txt")),"failed disable preserves deployment");
        NewGame();
        // Leave a journal by simulating an external edit after the first write.
        deploy.Tx.TestPoint=i=>{
            File.WriteAllText(Path.Combine(data,"item.txt"),"other");
            throw new IOException("fault");
        };
        Reject(()=>deploy.Apply(Make("a")),"未完成事务");
        Assert(deploy.Tx.Pending && File.ReadAllText(Path.Combine(data,"item.txt"))=="other","unknown third version protected");
        File.WriteAllText(Path.Combine(data,"item.txt"),"a");
        var reopened=new Transaction(new Engine(game));
        reopened.Recover();
        Assert(!reopened.Pending && !File.Exists(Path.Combine(data,"item.txt")),"restart and recover journal");
    }
    static void External() {
        NewGame();
        plugins=Path.Combine(root,"external-catalog");
        string extra=Path.Combine(root,"extra-a"),extraB=Path.Combine(root,"extra-b");
        Directory.CreateDirectory(Path.Combine(extra,"sub"));
        Directory.CreateDirectory(Path.Combine(extraB,"sub"));
        File.WriteAllText(Path.Combine(extra,"marker.txt"),"marker");
        File.WriteAllText(Path.Combine(extraB,"marker.txt"),"marker");
        var direct=Manifest("ext","none",false,"sub/item.txt");
        direct["schemaVersion"]=2;
        direct["locations"]=new[]{LocationMap("extra","target","directory","marker.txt")};
        ((Map)((object[])direct["claims"])[0])["location"]="extra";
        Package(direct,ok);
        var alias=Manifest("gamealias","none",false,"Data/alias.txt");
        alias["schemaVersion"]=2;
        alias["locations"]=new[]{LocationMap("alias","target","directory","RA3.exe")};
        ((Map)((object[])alias["claims"])[0])["location"]="alias";
        Package(alias,ok);
        var runtime=Manifest("ext-b","late",false);
        runtime["schemaVersion"]=2;
        runtime["locations"]=new[]{LocationMap("shared","reference","directory")};
        Package(runtime,ok);
        var overlap=Manifest("overlap","late",false);
        overlap["schemaVersion"]=2;
        overlap["locations"]=new[]{LocationMap("a","target","directory"),LocationMap("b","target","directory")};
        Package(overlap,ok);

        var bindings=new Map{{"extra",extra}};
        Reject(()=>MakeWith(new Map(),"ext"),"缺少外部位置绑定");
        File.Delete(Path.Combine(extra,"marker.txt"));
        Reject(()=>MakeWith(bindings,"ext"),"位置缺少标记");
        File.WriteAllText(Path.Combine(extra,"marker.txt"),"marker");
        Reject(()=>MakeWith(new Map{{"a",extra},{"b",Path.Combine(extra,"sub")}},"overlap"),"外部目标位置重叠");

        deploy.Apply(MakeWith(bindings,"ext"));
        Assert(File.ReadAllText(Path.Combine(extra,"sub","item.txt"))=="ext","external target deployed");
        Assert(Paths.Windows.Equals(deploy.Tx.Applied.Child("roots").Text("extra"),extra),"external root recorded");
        Assert(deploy.Tx.Applied.Child("files").ContainsKey("root/"+LocationPath.Key(extra)+"/sub/item.txt"),
            "external file key");

        deploy.Apply(MakeWith(new Map{{"extra",extraB}},"ext"));
        Assert(!File.Exists(Path.Combine(extra,"sub","item.txt")) &&
            File.ReadAllText(Path.Combine(extraB,"sub","item.txt"))=="ext","external root change restores old target");
        deploy.Apply(null);
        Assert(!File.Exists(Path.Combine(extraB,"sub","item.txt")) && Directory.Exists(extra),"external restore");

        deploy.Apply(MakeWith(new Map{{"alias",game}},"gamealias"));
        Assert(File.ReadAllText(Path.Combine(data,"alias.txt"))=="gamealias" &&
            deploy.Tx.Applied.Child("files").ContainsKey("game/Data/alias.txt"),
            "location bound to game uses game file keys");
        deploy.Apply(null);

        var runtimePlan=MakeWith(new Map{{"shared",extra}},"ext-b");
        Map deployed=runtimePlan.Runtime("deploy-test");
        Assert(deployed.Number("schemaVersion")==2 &&
            Paths.Windows.Equals(deployed.Child("locations").Text("shared"),extra),"v2 runtime locations");
        var context=new Plugin(Path.Combine(plugins,"ext-b")).Context("profile",new Map(),game,"enable",
            new Map{{"shared",extra}});
        Assert(context.Number("schemaVersion")==2 &&
            Paths.Windows.Equals(context.Child("locations").Text("shared"),extra),"v2 context locations");
        var store=new LocationStore(Path.GetFileName(deploy.Tx.Legacy.root));
        store.Set("persist",extra);
        var reloaded=new LocationStore(Path.GetFileName(deploy.Tx.Legacy.root));
        Assert(Paths.Windows.Equals(reloaded.Get("persist"),extra),"location binding persistence");
    }
    static string Launch(bool expected,string exe) {
        var logs=Path.Combine(game,"RA3Runtime","Logs");
        string[] old=Directory.Exists(logs)?Directory.GetDirectories(logs):new string[0];
        using(var p=Process.Start(new ProcessStartInfo(Home("SessionProbe.exe"),Paths.Quote(game)+" "+exe){UseShellExecute=false})) {
            Assert(p.WaitForExit(25000) && (p.ExitCode==0)==expected,"native launch "+exe+" "+expected);
        }
        string dir=Directory.GetDirectories(logs).Except(old).Single();
        return File.ReadAllText(Path.Combine(dir,"session.log"));
    }
    static void Runtime() {
        NewGame();
        plugins=Path.Combine(root,"session");
        Package(Manifest("first","early",true),ok);
        Package(Manifest("second","early",true,"Data/pre.txt","first"),"if \"%1\"==\"enable\" exit /b 9\r\n"+ok);
        Package(Manifest("fail","late",true),"if \"%1\"==\"enable\" exit /b 8\r\n"+ok);
        Package(Manifest("skip","late",true,null,"fail"),ok);
        Package(Manifest("z-last","late",false),ok);
        var plan=Make("second","skip","z-last");
        Assert(plan.Early.Count==2 && plan.Early[0].Id=="first","transitive dependencies and order");
        deploy.Apply(plan);
        string log=Launch(false,Engine.Game);
        string marker=Path.Combine(game,"created.txt");
        Assert(log.Contains("early failed second") && log.Contains("onExit second startup_aborted") &&
            log.IndexOf("onExit first")>log.IndexOf("onExit second") && !File.Exists(marker),"B1 prevents game and cleans up in reverse");
        var slow=Manifest("second","early",true,"Data/pre.txt","first");
        slow.Child("connector")["timeoutMs"]=250;
        Package(slow,"if \"%1\"==\"enable\" \"%SystemRoot%\\System32\\ping.exe\" -n 4 127.0.0.1 >nul\r\n"+ok);
        deploy.Apply(Make("second","skip","z-last"));
        log=Launch(false,Engine.Game);
        Assert(log.Contains("early failed second") && log.Contains("[3]") && !File.Exists(marker),"B1 timeout blocks game");
        Package(Manifest("second","early",true,"Data/pre.txt","first"),ok);
        Package(Manifest("fail","late",true),"if \"%1\"==\"enable\" exit /b 0\r\n"+ok);
        deploy.Apply(Make("second","skip","z-last"));
        log=Launch(false,"missing.game");
        Assert(log.Contains("game creation failed") && log.Contains("startup_aborted") && !log.Contains("late ok"),"creation failure prevents B2");
        Directory.Move(plugins,plugins+"-moved");
        for(int i=0;i<2;i++) {
            log=Launch(true,Engine.Game);
            Assert(log.Contains("late failed fail") && log.Contains("[5]") && log.Contains("late skipped skip") && log.Contains("late ok z-last") &&
                log.Contains("onExit fail game_exited") && !log.Contains("onExit skip") &&
                log.IndexOf("onExit fail")<log.IndexOf("onExit second"),"B2 independent continuation and cleanup");
        }
        Assert(File.ReadAllLines(marker).SequenceEqual(new[]{"created","exited","created","exited"}),"two game processes, normal exits");
        deploy.Apply(null);
        Assert(File.ReadAllText(Path.Combine(game,"RA3.exe"))=="original launcher" &&
            !File.Exists(Path.Combine(game,"RA3Runtime","runtime.json")) && !File.Exists(Path.Combine(data,"pre.txt")),"last B removed");
    }
    static void Bundled(string golden) {
        NewGame();
        var catalog=new Catalog(Engine.Plugins);
        Assert(catalog.All.Count==4 && catalog.Errors.Count==0,"all bundled packages "+String.Join(",",catalog.Errors));
        for(int i=0;i<4;i++) {
            var p=new Profile(i==3?0:i);
            p.steam=i==3;
            if(i==1) {p.adjutant=true; p.fps=120;}
            var values=Profiles.ConvertLegacy(p,p.steam);
            deploy.Apply(new Plan(catalog,values,game));
            string[] expected=File.ReadAllLines(Path.Combine(golden,i+".txt"));
            for(int idx=0;idx<Engine.Names.Length;idx++) {
                var file=Path.Combine(data,Engine.Names[idx]);
                string hash=Engine.Hash(Engine.Read(file));
                if(idx==0 && !p.high && !p.mod) Assert(hash==Engine.Hash(Engine.Read(Home("FakeGame.exe"))),"untouched game baseline");
                else Assert(hash==expected[idx],p.Name+" "+Engine.Names[idx]);
            }
        }
        deploy.Apply(null);
        Assert(Directory.GetFiles(data).Length==1 && File.ReadAllBytes(Path.Combine(data,Engine.Game)).SequenceEqual(File.ReadAllBytes(Home("FakeGame.exe"))),"bundled restore");
        // A 2.2 baseline alongside a currently managed installation.
        NewGame();
        var legacy=deploy.Tx.Legacy;
        Directory.CreateDirectory(legacy.first);
        var original=File.ReadAllBytes(Path.Combine(data,Engine.Game));
        File.WriteAllBytes(Path.Combine(legacy.first,Engine.Game),original);
        string[] hashes=Engine.Names.Select(n=>Engine.Hash(Engine.Read(Path.Combine(data,n)))).ToArray();
        string manifest=String.Join("|",hashes)+"\n"+data;
        File.WriteAllText(Path.Combine(legacy.first,"manifest.txt"),manifest);
        File.WriteAllText(Path.Combine(data,"RA3Local.ini"),"old");
        hashes[7]=Engine.Hash(Engine.Read(Path.Combine(data,"RA3Local.ini")));
        File.WriteAllText(legacy.state,String.Join("|",hashes)+"\nlegacy");
        deploy.Apply(new Plan(catalog,Profiles.ConvertLegacy(new Profile(0),false),game));
        deploy.Apply(null);
        Assert(Directory.GetFiles(data).Length==1 && File.ReadAllBytes(Path.Combine(data,Engine.Game)).SequenceEqual(original) &&
            File.ReadAllText(Path.Combine(legacy.first,"manifest.txt"))==manifest,"legacy nine-file import and restore");
    }
    public static int Main(string[] args) {
        try {
            Json.Check(!Directory.Exists(Engine.Config) && !Directory.Exists(Home("Backup")),"Use a clean test directory");
            NewGame();
            Checks();
            External();
            if(File.Exists(Home("SessionProbe.exe"))) Runtime();
            if(args.Length>0) Bundled(args[0]);
            Console.WriteLine("PASS "+count+" checks");
            return 0;
        } catch(Exception e) {Console.Error.WriteLine(e);return 1;}
    }
}
