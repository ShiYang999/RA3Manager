using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace ConnectorGenerator {
    internal sealed class Recorder : IDisposable {
        readonly object gate=new object();
        readonly HashSet<string> names=new HashSet<string>(Scope.Eq);
        readonly List<FileSystemWatcher> watchers=new List<FileSystemWatcher>();
        readonly Dictionary<string,long> recent=new Dictionary<string,long>(Scope.Eq);
        readonly HashSet<string> touched=new HashSet<string>(Scope.Eq);
        readonly Dictionary<int,Seen> processes=new Dictionary<int,Seen>();
        readonly Stopwatch watch=new Stopwatch();
        readonly ManualResetEvent done=new ManualResetEvent(false);
        readonly Scope scope;
        Snapshot before;
        Thread worker;
        volatile bool live;
        bool closed;
        long order;
        int fileEvents;
        public readonly Evidence Data;
        public readonly ProcessTree Tree;
        public int Total {get {lock(gate)return Data.Events.Count;}}
        public int FileCount {get {lock(gate)return touched.Count;}}
        public int Warnings {get {lock(gate)return Data.Warnings.Count;}}
        public long Ms {get {return watch.ElapsedMilliseconds;}}
        public Event[] Since(int n) {lock(gate)return Data.Events.Skip(n).ToArray();}
        public Recorder(Options opt) {
            scope=new Scope(opt);
            Tree=new ProcessTree(()=>Ms,Warn);
            Data=new Evidence{Plugin=scope.Title,Entry=scope.Relative(scope.SelectedFile),
                Areas=scope.Roots.Select(r=>r.Label).ToArray(),IniEnabled=opt.Ini,ModuleProbe=opt.Modules,RegistryProbe=opt.Registry};
            if(!Data.Areas.Contains("插件"))Warn("插件与游戏共用目录，仅按游戏路径记录，无法推断包内来源。");
        }
        void Warn(string s) {
            lock(gate) {
                if(Data.Warnings.Count<100 && !Data.Warnings.Contains(s))Data.Warnings.Add(s);
                else if(Data.Warnings.Count==100)Data.Warnings.Add("其余重复或过量的读取提示已折叠。");
            }
        }
        void Record(string kind,string subject,string detail="",int? pid=null) {
            lock(gate) {
                if(Data.Events.Count>=15000 && kind!="标记" && kind!="结束") {Data.LostEvents++;return;}
                Data.Events.Add(new Event{Ms=Ms,Kind=kind,Subject=subject,Detail=detail,Pid=pid,Order=++order});
            }
        }
        void Index(string path) {
            string ext=Path.GetExtension(path);
            if(Scope.Eq.Equals(ext,".exe")||Scope.Eq.Equals(ext,".game")) {
                names.Add(Path.GetFileNameWithoutExtension(path));
                names.Add(Path.GetFileName(path));
            }
        }
        void FileEvent(string kind,string path,string from=null) {
            if(!live)return;
            string rel=scope.Relative(path);
            string old=scope.Relative(from);
            if(rel==null && old==null)return;
            lock(gate) {
                if(!live)return;
                if(fileEvents>=10000) {Data.LostEvents++;return;}
                if(rel!=null) {Index(rel);touched.Add(rel);}
                if(old!=null)touched.Add(old);
                string key=kind+"|"+rel;
                long last;
                if(kind=="写入通知" && recent.TryGetValue(key,out last) && Ms-last<160)return;
                recent[key]=Ms;
                fileEvents++;
                Record(kind,rel??old,old==null?"":rel==null?"移出观察范围":"来自 "+old);
            }
        }
        void Attach(string root) {
            var fs=new FileSystemWatcher(root);
            watchers.Add(fs);
            fs.IncludeSubdirectories=true;
            fs.InternalBufferSize=65536;
            fs.NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size|NotifyFilters.DirectoryName;
            fs.Created+=(s,e)=>FileEvent("创建通知",e.FullPath);
            fs.Changed+=(s,e)=>FileEvent("写入通知",e.FullPath);
            fs.Deleted+=(s,e)=>FileEvent("删除通知",e.FullPath);
            fs.Renamed+=(s,e)=>FileEvent("重命名",e.FullPath,e.OldFullPath);
            fs.Error+=(s,e)=>Warn("目录通知不完整，仍会核对结束快照 · "+e.GetException().GetType().Name);
            fs.EnableRaisingEvents=true;
        }

        sealed class Seen {
            public string Name;
            public long Born;
            public bool Window,Game;
            public HashSet<string> Modules=new HashSet<string>(Scope.Eq);
        }
        static readonly string[] loaded={"起始模块","加载可见"};
        void Poll(bool initial) {
            if(!initial)Tree.Snapshot(false);
            var alive=new HashSet<int>();
            int self;
            using(var me=Process.GetCurrentProcess())self=me.Id;
            foreach(var process in Process.GetProcesses())using(process) {
                try {
                    if(process.Id==self)continue;
                    Seen item;
                    bool known=processes.TryGetValue(process.Id,out item);
                    if(!known) {
                        string name=process.ProcessName;
                        lock(gate)if(!names.Contains(name))continue;
                    }
                    long born=process.StartTime.ToUniversalTime().Ticks;
                    if(known && item.Born!=born) {
                        Record(item.Game?"游戏退出":"进程退出",item.Name,"PID 已复用",process.Id);
                        processes.Remove(process.Id);
                        known=false;
                    }
                    if(!known) {
                        string image=process.MainModule.FileName;
                        string rel=scope.Relative(image);
                        if(rel==null)continue;
                        item=new Seen{Name=rel,Born=born,Game=scope.Roots[0].Contains(image)&&
                            image.EndsWith(".game",StringComparison.OrdinalIgnoreCase)};
                        processes.Add(process.Id,item);
                        Record(item.Game?(initial?"游戏已在运行":"发现游戏"):(initial?"进程已在运行":"发现进程"),rel,
                            Scope.Eq.Equals(scope.SelectedFile,image)?"所选程序":"",process.Id);
                    }
                    alive.Add(process.Id);
                    Tree.Confirm(process.Id,item.Name);
                    if(!item.Window && process.MainWindowHandle!=IntPtr.Zero) {
                        item.Window=true;
                        Record("窗口可见",item.Name,"首次观察到主窗口句柄",process.Id);
                    }
                    if(!scope.Options.Modules)continue;
                    try {
                        var modules=Modules.InScope(process.Id,scope);
                        foreach(string rel in modules.Except(item.Modules,Scope.Eq))
                            Record(loaded[initial?0:1],rel,item.Name,process.Id);
                        foreach(string previous in item.Modules.Except(modules,Scope.Eq))Record("模块不再可见",previous,item.Name,process.Id);
                        item.Modules=modules;
                    } catch(Exception e) {
                        if(!process.HasExited) Warn("无法获取该进程的模块列表 · "+item.Name+" · "+e.GetType().Name);
                    }
                } catch(InvalidOperationException) {}
                catch(System.ComponentModel.Win32Exception) {
                    if(processes.ContainsKey(process.Id))alive.Add(process.Id);
                    Warn("同名候选进程的信息不可读，可能漏记启动或退出。");
                } catch(Exception e) {Warn("进程取样不完整 · "+e.GetType().Name);}
            }
            foreach(int id in processes.Keys.Where(id=>!alive.Contains(id)).ToArray()) {
                var item=processes[id];
                Record(item.Game?"游戏退出":"进程退出",item.Name,"不再出现在取样中",id);
                processes.Remove(id);
            }
        }
        void Sample() {
            try {Poll(false);}
            catch(Exception e) {Warn("进程取样失败 · "+e.GetType().Name);}
        }

        public void Start() {
            before=Snapshot.Capture(scope,Warn);
            Data.InitialFiles=before.Files.Count;
            Data.HashSkipped=before.Skipped;
            foreach(var file in before.Files) {
                Index(file.Key);
                if(file.Key.StartsWith("插件/") || Scope.Eq.Equals(file.Key,Data.Entry))Data.PluginFiles[file.Key]=file.Value;
            }
            if(scope.SelectedFile!=null)Index(scope.SelectedFile);
            Data.StartLocal=DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz");
            watch.Start();
            Record("开始",scope.Title,"已建立基线");
            live=true;
            foreach(var root in scope.Top) {
                try {Attach(root.Directory);}
                catch(Exception e) {Warn(root.Label+"目录无法监听，使用前后快照 · "+e.GetType().Name);}
            }
            Tree.Start();
            Data.ProcessMode=Tree.Mode;
            Poll(true);
            worker=new Thread(new ThreadStart(delegate {
                while(!done.WaitOne(150))Sample();
            }));
            worker.IsBackground=true;
            worker.Start();
        }
        public void Mark(string label) {
            if(!live)throw new InvalidOperationException("请先开始记录");
            Record("标记",label);
        }
        public void CapturePoint(string label) {
            if(!live)throw new InvalidOperationException("请先开始记录");
            if(Data.Points.Count>=8)throw new InvalidOperationException("本轮最多取 8 次阶段快照，仍可继续添加时间标记。");
            Mark(label);
            var snapshot=Snapshot.Capture(scope,Warn);
            var point=before.Compare(snapshot,Ms,label);
            Data.Points.Add(point);
            Data.HashSkipped+=snapshot.Skipped;
            Record("快照",label,"相对开始有 "+point.Changes.Count+" 项差异");
        }
        void CloseWatchers() {
            live=false;
            foreach(var w in watchers)w.Dispose();
            watchers.Clear();
            done.Set();
            if(worker!=null)worker.Join();
        }
        public string Finish() {
            if(!live)throw new InvalidOperationException("尚未开始");
            CloseWatchers();
            Sample();
            Tree.Dispose();
            Data.RelatedProcesses=Tree.Rows(true);
            foreach(var pair in processes)Record("结束时仍在运行",pair.Value.Name,"",pair.Key);
            Record("结束",scope.Title,"停止事件采集，开始核对文件");
            watch.Stop();
            Data.DurationMs=Ms;
            var after=Snapshot.Capture(scope,Warn);
            Data.FinalFiles=after.Files.Count;
            Data.HashSkipped+=after.Skipped;
            Data.Final=before.Compare(after,Ms,"结束");
            if(Data.Areas.Contains("附加")) Data.Contract="RA3Manager Connector v1 / v2（使用外部位置时必须用 v2）";
            var stable=new HashSet<string>(Data.Final.Changes.Select(x=>x.Path),Scope.Eq);
            Data.Temporary=touched.Where(p=>!stable.Contains(p)).OrderBy(k=>k,Scope.Eq).ToList();
            if(Data.LostEvents!=0)Warn("本轮事件量超过上限，时间线不完整。");
            ExecutorProbe.Inspect(scope.Roots[0].Directory,Data,Warn);
            return Report.Write(scope.Output,Data);
        }
        public void Dispose() {
            if(closed)return;
            closed=true;CloseWatchers();Tree.Dispose();done.Dispose();
        }
    }
}
