using System;
using System.IO;
using System.Threading;
class Mock {
#if NATIVE_DEMO
    [System.Runtime.InteropServices.DllImport("NativeDemo.dll",CallingConvention=System.Runtime.InteropServices.CallingConvention.Cdecl)]
    static extern int demo_value();
#endif
    static void Main(string[] args) {
        if(args.Length!=1)return;
        if(args[0]=="outside"){Thread.Sleep(900);return;}
        if(args[0]=="game") {
            Console.WriteLine(DemoLibrary.Name());
#if NATIVE_DEMO
            if(demo_value()!=42)throw new Exception("Native test fixture failed");
#endif
            Thread.Sleep(3200);
            return;
        }
        string root=args[0],data=Path.Combine(root,"Game","Data");
        File.Copy(Path.Combine(root,"Plugin","payload","Rules.ini"),Path.Combine(data,"Rules.ini"));
        File.Copy(Path.Combine(root,"Plugin","payload","Rules.ini"),Path.Combine(root,"Extra","Target.ini"));
        File.WriteAllText(Path.Combine(data,"Options.ini"),"[Example]\r\nenabled=1\r\nsecret=NEVER_EXPORT_THIS_VALUE\r\n");
        File.WriteAllText(Path.Combine(data,"temporary.log"),"dummy");
        File.Move(Path.Combine(data,"temporary.log"),Path.Combine(data,"ready.log"));
        using(var helper=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Path.GetDirectoryName(root),"Mock.exe"),"outside"){UseShellExecute=false,CreateNoWindow=true})) {
            Thread.Sleep(1600);
        }
    }
}
