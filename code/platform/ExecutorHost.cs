using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Diagnostics;

namespace CoronaPack {
    // One instance per final launch. Only the native launcher creates the .game
    // process. The control pipe carries ASCII READY, PID and EXIT lines.
    internal sealed class ExecutorHost {
        readonly string runtime=AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        readonly string session=Json.Id().Substring(0,16);
        RuntimeExecution exec;
        RuntimeIdentity identity;
        string launchFile;
        int pid;
        bool intent;

        void Log(string message) { RuntimeLog.Write(runtime,session,message); }
        void Load(string[] args) {
            Json.Check(args.Length==4,"缺少启动参数");
            launchFile=Path.GetFullPath(args[0]);
            var launch=new Map{{"gameFile",launchFile},{"arguments",args[1]}};
            if(args[2]!="") launch["mod"]=args[2];
            if(args[3]!="") launch["replay"]=args[3];
            exec=new RuntimeExecution(runtime,session,launch,0,"launcher");
            Log("begin "+session+" "+exec.Config.Text("deploymentId")+" "+args[0]+" source=launcher");
            if(exec.HasLate) {
                try {
                    Sessions.CreateIntent(runtime,launchFile,exec.Config.Text("deploymentId"),session);
                    intent=true;
                    Log("intent "+session+" game="+launchFile);
                } catch(Exception e) { Log("intent failed "+e.Message); }
            }
        }
        void ScheduleLate() {
            if(!exec.HasLate) return;
            string error;
            if(!RuntimeIdentity.TryRead(pid,launchFile,out identity,out error)) {
                Log("late skipped all "+error);
                exec.Skip("late","identity");
                return;
            }
            exec.Alive=delegate { return ProcessFacts.Alive(identity.Pid,identity.Created); };
            Map claim;
            bool claimed;
            try {
                claimed=Sessions.TryClaim(runtime,identity,exec.Config.Text("deploymentId"),
                    "launcher",session,exec.CleanupRecords,out claim);
            } catch(Exception e) {
                Log("late skipped all claim failed "+e.Message);
                exec.Skip("late","claim_failed");
                return;
            }
            if(!claimed) {
                Map existing;
                string owner="unknown",ownerSession="unknown";
                try {
                    if(Sessions.TryReadClaim(runtime,identity.Key,out existing)) {
                        owner=existing.Text("source");
                        ownerSession=existing.Text("sessionId");
                    }
                } catch(Exception e) {
                    owner="invalid";
                    ownerSession=e.Message;
                }
                Log("late skipped all claimed owner="+owner+" session="+ownerSession);
                exec.Skip("late","claimed owner="+owner+" session="+ownerSession);
                return;
            }
            exec.AdoptClaim(claim,identity.Key);
            Log("schedule owner=launcher session="+session+" pid="+pid+" game="+identity.GameFile+
                " created="+identity.Created);
            exec.Run("late");
            exec.SetClaimState("late_done");
        }
        int Execute(string[] args) {
            try {
                Load(args);
                if(!exec.Run("early")) return 1;
                Console.WriteLine("READY"); Console.Out.Flush();
                string line=Console.ReadLine();
                int value;
                if(!Int32.TryParse(line,out value)||value<=0) {
                    Log("game creation failed"); return 1;
                }
                pid=value; Log("created "+pid); exec.Pid=pid;
                ScheduleLate();
                if(Console.ReadLine()!="EXIT") {
                    // The launcher closed unexpectedly. Do not clean up a live game.
                    try {
                        if(identity!=null && ProcessFacts.Alive(identity.Pid,identity.Created)) {
                            while(ProcessFacts.Alive(identity.Pid,identity.Created)) System.Threading.Thread.Sleep(250);
                        } else if(identity==null) {
                            using(var proc=Process.GetProcessById(pid)) {
                                if(Paths.Windows.Equals(proc.MainModule.FileName,launchFile)) proc.WaitForExit();
                            }
                        }
                    } catch(Exception e) { Log("launcher disconnected "+e.Message); }
                }
                return 0;
            } catch(Exception e) { Log("session failed "+e.Message); return 1; }
            finally {
                if(intent) Sessions.RemoveIntent(runtime,session);
                if(exec!=null) {
                    try { exec.RunCleanup(false); }
                    catch(Exception e) { Log("cleanup failed "+e.Message); }
                }
                Log("end");
            }
        }
        static int Main(string[] args) { return new ExecutorHost().Execute(args); }
    }
}
