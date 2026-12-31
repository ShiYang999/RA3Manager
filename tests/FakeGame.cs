using System;
using System.IO;
using System.Threading;

class FakeGame {
    static int Main(string[] args) {
        if(Array.IndexOf(args,"-win")<0 || Array.IndexOf(args,"-config")<0) return 2;
        File.WriteAllLines("received.txt",args);
        File.AppendAllText("created.txt","created\n");
        int hold=100;
        for(int i=0;i<args.Length-1;i++)
            if(args[i]=="-hold") Int32.TryParse(args[i+1],out hold);
        if(hold<0) hold=0;
        for(int i=0;i<hold && !File.Exists("end-round");i++) Thread.Sleep(50);
        File.AppendAllText("created.txt","exited\n");
        return 0;
    }
}
