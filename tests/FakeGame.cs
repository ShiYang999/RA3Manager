using System;
using System.IO;
using System.Threading;

class FakeGame {
    static int Main(string[] args) {
        if(Array.IndexOf(args,"-win")<0 || Array.IndexOf(args,"-config")<0) return 2;
        File.WriteAllLines("received.txt",args);
        File.AppendAllText("created.txt","created\n");
        for(int i=0;i<100 && !File.Exists("end-round");i++) Thread.Sleep(50);
        File.AppendAllText("created.txt","exited\n");
        return 0;
    }
}
