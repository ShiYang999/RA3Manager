using System;
using System.IO;
using System.Linq;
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
    static void TryDialog(string field,string home) {
        using(var timer=new System.Windows.Forms.Timer {Interval=150}) {
            int attempts=0; bool clicked=false,passed=false;
            timer.Tick+=delegate {
                if(++attempts>60){Console.Error.WriteLine("dialog timeout "+field);Environment.Exit(3);}
                var w=Application.OpenForms.Cast<Form>().FirstOrDefault(x=>x!=form);
                if(w==null)return;
                w.Opacity=0;w.Location=new Point(-18000,-18000);
                var list=w.Controls.OfType<ListView>().Single();
                if(list.Items.Count<1)return;
                if(field=="processView"){passed=true;w.Close();return;}
                var save=w.Controls.OfType<Button>().SingleOrDefault(x=>x.Text=="生成适配包");
                if(!clicked&&save!=null&&save.Enabled) {
                    list.Items[0].Checked=true;
                    var confirm=w.Controls.OfType<CheckBox>().Single();
                    confirm.Checked=true;
                    using(var img=new Bitmap(w.Width,w.Height)) {
                        w.DrawToBitmap(img,new Rectangle(Point.Empty,img.Size));img.Save(Path.Combine(home,"generate.png"));
                    }
                    clicked=true;save.PerformClick();
                } else if(clicked&&w.Controls.OfType<Button>().Any(x=>x.Text=="打开输出目录")) {
                    passed=true;w.Close();
                }
            };
            timer.Start();Field<Button>(field).PerformClick();timer.Stop();
            if(!passed)throw new Exception("Dialog failed: "+field);
            Console.WriteLine("PASS "+field+" dialog");
        }
    }
    [STAThread] static int Main() {
        Application.ThreadException+=(sender,ev)=>{Console.Error.WriteLine(ev.Exception);Environment.Exit(2);};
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
                File.Copy(Path.Combine(p,"payload","Rules.ini"),Path.Combine(game,"Data","Export.ini"));
                main.PerformClick();
                Wait(()=>main.Enabled && share.Enabled && Field<Button>("open").Enabled,"EXE exported a report");
                var last=Field<string>("last");
                string report=File.ReadAllText(Path.Combine(last,"report.md"));
                Wait(()=>File.Exists(last+".zip") && report.Contains("临时 示例.ini") && report.Contains("测试标记")
                    && report.Contains("RA3_RESULT") && report.Contains("Connector v1 固定规范"),"standalone kit and recorded evidence");
                TryDialog("processView",home);
                TryDialog("generate",home);
                var packages=Directory.GetFiles(Path.Combine(home,"Connectors"),"plugin.json",SearchOption.AllDirectories);
                Wait(()=>packages.Length==1 && File.ReadAllText(packages[0]).Contains("Data/Export.ini"),"UI exported usable static package");
                for(int i=0;i<10;++i){Application.DoEvents();Thread.Sleep(25);} form.Close();
            }
            return 0;
        } catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
}
