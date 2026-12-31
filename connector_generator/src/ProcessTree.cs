using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ConnectorGenerator {
    public sealed class ProcessInfo {
        public int Pid,ParentPid;
        public string Name,Source,Relation;
        public long StartMs;
        public long? EndMs;
        public bool Baseline;
        internal ProcessInfo Parent;
        internal bool Selected,Scoped;
        internal long Sequence;
        internal ProcessInfo Copy() {
            var result=(ProcessInfo)MemberwiseClone();
            result.Parent=null;
            return result;
        }
    }
    // Name and parent PID for this desktop session only. Keep the unfiltered
    // history in memory. Only confirmed, selected or descendant rows may leave it.
    internal sealed class ProcessTree : IDisposable {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Entry {
            public uint Size,Usage,Pid;
            public IntPtr Heap;
            public uint Module,Threads,Parent;
            public int Priority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Exe;
        }
        [DllImport("kernel32.dll",SetLastError=true)] static extern SafeFileHandle CreateToolhelp32Snapshot(uint flags,uint pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool Process32FirstW(SafeFileHandle h,ref Entry entry);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern bool Process32NextW(SafeFileHandle h,ref Entry entry);
        [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(uint pid,out uint session);

        readonly object gate=new object();
        readonly Dictionary<int,ProcessInfo> active=new Dictionary<int,ProcessInfo>();
        readonly List<ProcessInfo> history=new List<ProcessInfo>();
        readonly uint session;
        readonly int self;
        readonly Func<long> clock;
        readonly Action<string> warn;
        ManagementEventWatcher listener;
        bool stopped,overflow;
        public string Mode {get;private set;}
        public ProcessTree(Func<long> time,Action<string> warning) {
            clock=time;warn=warning;
            using(var me=Process.GetCurrentProcess()){session=(uint)me.SessionId;self=me.Id;}
            Mode="进程快照";
        }
        public void Start() {
            Snapshot(true);
            try {
                listener=new ManagementEventWatcher(new WqlEventQuery("SELECT * FROM Win32_ProcessStartTrace WHERE SessionID = "+session));
                listener.EventArrived+=OnStart;
                listener.Start();
                Mode="WMI 启动事件 + 进程快照";
            } catch(Exception) {
                Mode="进程快照（系统未提供 WMI 启动事件）";
                if(listener!=null)listener.Dispose();
                listener=null;
            }
        }
        void OnStart(object sender,EventArrivedEventArgs args) {
            try {
                using(var e=args.NewEvent) {
                    if(Convert.ToUInt32(e["SessionID"])!=session)return;
                    int pid=Convert.ToInt32(e["ProcessID"]);
                    int parent=Convert.ToInt32(e["ParentProcessID"]);
                    string name=System.IO.Path.GetFileName(Convert.ToString(e["ProcessName"]));
                    lock(gate)if(!stopped)Observe(pid,parent,name,false,true);
                }
            } catch(Exception){warn("有启动事件未能读取，仍使用进程快照。");}
        }
        void Observe(int pid,int ppid,string name,bool initial,bool fromEvent) {
            if(pid<=0||pid==self||String.IsNullOrEmpty(name))return;
            ProcessInfo item;
            if(active.TryGetValue(pid,out item)) {
                if(item.ParentPid==ppid&&Scope.Eq.Equals(System.IO.Path.GetFileName(item.Name),name)) {
                    if(fromEvent&&!item.Baseline)item.Source="启动事件 + 快照";
                    else if(!fromEvent&&item.Source=="启动事件")item.Source="启动事件 + 快照";
                    return;
                }
                item.EndMs=clock();active.Remove(pid);
            }
            if(history.Count>=12000) {
                if(!overflow)warn("本机会话进程列表达到 12000 条上限，部分记录被省略。");
                overflow=true;return;
            }
            item=new ProcessInfo{Pid=pid,ParentPid=ppid,Name=name,Baseline=initial,StartMs=clock(),Sequence=history.Count+1,
                Source=fromEvent?"启动事件":"快照",Relation="本机可见"};
            ProcessInfo parent;
            if(active.TryGetValue(ppid,out parent))item.Parent=parent;
            active.Add(pid,item);
            history.Add(item);
        }
        public void Snapshot(bool initial) {
            var data=new List<Entry>();
            using(var handle=CreateToolhelp32Snapshot(2,0)) {
                var e=new Entry{Size=(uint)Marshal.SizeOf(typeof(Entry))};
                if(handle.IsInvalid||!Process32FirstW(handle,ref e)){warn("当前会话进程快照不可用。");return;}
                do {
                    uint sid;
                    if(e.Pid>0&&ProcessIdToSessionId(e.Pid,out sid)&&sid==session)data.Add(e);
                } while(Process32NextW(handle,ref e));
                if(Marshal.GetLastWin32Error()!=18){warn("当前会话进程快照不完整。");return;}
            }
            lock(gate) {
                if(stopped)return;
                var ids=new HashSet<int>(data.Select(p=>(int)p.Pid));
                int first=history.Count;
                foreach(var row in data)Observe((int)row.Pid,(int)row.Parent,row.Exe,initial,false);
                for(int i=first;i<history.Count;i++) {
                    var row=history[i];
                    ProcessInfo parent;
                    if(row.Parent==null && active.TryGetValue(row.ParentPid,out parent))row.Parent=parent;
                }
                foreach(int key in active.Keys.Where(k=>!ids.Contains(k)).ToArray()){
                    active[key].EndMs=clock();
                    active.Remove(key);
                }
            }
        }
        public void Confirm(int pid,string relative) {
            lock(gate) {
                ProcessInfo row;
                if(!active.TryGetValue(pid,out row))return;
                row.Scoped=true;row.Relation="观察目录";
                row.Name=relative;
            }
        }
        public void Select(long sequence,bool selected) {
            lock(gate)if(!stopped&&sequence>0&&sequence<=history.Count)
                history[(int)sequence-1].Selected=selected;
        }
        public List<ProcessInfo> Rows(bool relatedOnly) {
            lock(gate) {
                var result=new List<ProcessInfo>();
                foreach(var row in history) {
                    string reason=row.Scoped?"观察目录":row.Selected?"手动关联":null;
                    if(reason==null && !row.Baseline) {
                        var parent=row.Parent;
                        for(int i=0;i<64&&parent!=null;i++,parent=parent.Parent)
                            if(parent.Selected||parent.Scoped){reason="关联子进程";break;}
                    }
                    if(reason==null&&relatedOnly)continue;
                    var copy=row.Copy();
                    copy.Relation=reason??"仅本机";
                    result.Add(copy);
                }
                return result;
            }
        }
        public void Dispose() {
            lock(gate){if(stopped)return;stopped=true;}
            if(listener!=null) {
                listener.EventArrived-=OnStart;
                try {listener.Stop();}catch(Exception){}
                listener.Dispose();listener=null;
            }
        }
    }
}
