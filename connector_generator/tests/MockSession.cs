using System;
using System.IO;
using System.Threading;
class TestApp {
    static void Main() {
        string root=AppDomain.CurrentDomain.BaseDirectory;
        if(!File.Exists(Path.Combine(root,"mock-pid"))){Thread.Sleep(8500);return;}
        string pid=File.ReadAllText(Path.Combine(root,"mock-pid"));
        string log=Path.Combine(root,"adjutant_launcher.log");
        File.WriteAllText(log,"start: version=2.9.1\r\n");
        Thread.Sleep(400);
        File.AppendAllText(log,"status: pid="+pid+" read=0 version=32 owner="+pid+" installed=0 seq=0\r\n");
        Thread.Sleep(450);
        File.AppendAllText(log,"status: pid=555555 read=0 version=49 owner=555555 installed=1 seq=0\r\n");
        Thread.Sleep(600);
        File.AppendAllText(log,"status: pid="+pid+" read=0 version=49 owner="+pid+" installed=1 seq=0\r\n");
        Thread.Sleep(1800);
    }
}
