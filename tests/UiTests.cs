using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Reflection;
using CoronaPack;

class UiTests {
    static T Field<T>(Manager form,string name) {
        return (T)typeof(Manager).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form);
    }
    [STAThread] static int Main() {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try {
            using(var form=new Manager()) {
                form.StartPosition=FormStartPosition.Manual;
                form.Location=new Point(-20000,-20000);
                form.ShowInTaskbar=false;
                form.Opacity=0;
                form.Show();
                Application.DoEvents();
                form.PerformLayout();
                var book=Field<Profiles>(form,"book");
                var tabs=Field<ChoiceBox>(form,"profiles");
                var list=Field<Panel>(form,"list");
                var details=Field<Panel>(form,"details");
                if(list.Controls.OfType<Panel>().Count()!=4 || tabs.Items.Count!=3) throw new Exception("Wrong plugin or profile count");
                tabs.SelectedIndex=2;
                if(book.Selected!="Custom")throw new Exception("Profile did not switch");
                var toggle=list.Controls.OfType<Panel>().First().Controls.OfType<Toggle>().Single();
                toggle.Checked=false;
                if(book.Current.Strings("enabled").Contains("adjutant"))throw new Exception("Toggle not applied");
                tabs.SelectedIndex=0;
                var variant=details.Controls.OfType<ChoiceBox>().Single();
                if((string)variant.SelectedItem!="Single")throw new Exception("Profile leaked changes");
                if(!details.Controls.OfType<Button>().Any(b=>b.Text=="监视器" && !b.Enabled))throw new Exception("Monitor was not gated");
                Application.DoEvents();
                using(var snapshot=new Bitmap(form.Width,form.Height)) {
                    form.DrawToBitmap(snapshot,new Rectangle(0,0,form.Width,form.Height));
                    snapshot.Save(Path.Combine(Engine.Home,"preview.png"));
                }
            }
            Console.WriteLine("PASS UI: profile switch, dynamic rows, toggle, setting isolation and action gating");
            return 0;
        } catch(Exception e) {Console.Error.WriteLine(e);return 1;}
    }
}
