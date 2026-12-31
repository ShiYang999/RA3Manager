using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Diagnostics;
using System.Reflection;

// Load the distributed EXE alone, without access to any files from the source kit.
class UiFlow {
    static Form form;
    static T Field<T>(string key) {
        return (T)form.GetType().GetField(key,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form);
    }
    static void Wait(Func<bool> predicate,string message) {
        var elapsed=Stopwatch.StartNew();
        while(!predicate() && elapsed.ElapsedMilliseconds<12000) {
            Application.DoEvents();
            Thread.Sleep(15);
        }
        if(!predicate())throw new Exception("Timed out: "+message);
        Console.WriteLine("PASS "+message);
    }
    [STAThread] static int Main() {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string home=AppDomain.CurrentDomain.BaseDirectory;
        string root=Path.Combine(home,"模拟 01");
        string game=Path.Combine(root,"Game"),p=Path.Combine(root,"Plugin");
        try {
            var app=Assembly.LoadFrom(Path.Combine(home,"connector_generator.exe"));
            using(form=(Form)Activator.CreateInstance(app.GetType("ConnectorGenerator.MainForm",true),true)) {
                form.StartPosition=FormStartPosition.Manual;form.Location=new Point(-20000,-20000);
                form.ShowInTaskbar=false;form.Opacity=0;form.Show();Application.DoEvents();
                var plugin=Field<TextBox>("plugin");
                var gameInput=Field<TextBox>("game");
                var main=Field<Button>("main");
                var share=Field<Button>("share");
                plugin.Text=@"D:\Tools\DemoPlugin\DemoPlugin.exe";
                gameInput.Text=@"D:\Games\Red Alert 3";
                using(var img=new Bitmap(form.Width,form.Height)) {
                    form.DrawToBitmap(img,new Rectangle(Point.Empty,img.Size));img.Save(Path.Combine(home,"preview.png"));
                }
                Wait(()=>main.Enabled && !share.Enabled,"UI initial state");
                plugin.Text=Path.Combine(p,"DemoPlugin.exe");
                gameInput.Text=game;
                main.PerformClick();
                Wait(()=>main.Enabled && Field<Button>("point").Enabled,"EXE started recording");
                Field<TextBox>("remark").Text="测试标记";
                Field<Button>("mark").PerformClick();
                string example=Path.Combine(game,"临时 示例.ini");
                File.WriteAllText(example,"[Test]\r\nCheck=1\r\n");
                Field<ComboBox>("kinds").SelectedIndex=1;
                Field<Button>("point").PerformClick();
                Wait(()=>main.Enabled && Field<ListView>("timeline").Items.Count>=4,"UI mark and snapshot");
                File.Delete(example);
                main.PerformClick();
                Wait(()=>main.Enabled && share.Enabled && Field<Button>("open").Enabled,"EXE exported a report");
                var last=Field<string>("last");
                string report=File.ReadAllText(Path.Combine(last,"report.md"));
                Wait(()=>File.Exists(last+".zip") && report.Contains("临时 示例.ini") && report.Contains("测试标记")
                    && report.Contains("RA3_RESULT") && report.Contains("Connector v1 固定规范"),"standalone kit and recorded evidence");
                form.Close();
            }
            return 0;
        } catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
