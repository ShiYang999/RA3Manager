using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Diagnostics;
using System.Windows.Forms;
using System.ComponentModel;
using System.Reflection;
using System.Collections.Generic;

[assembly: AssemblyVersion("3.0.0.0")]
[assembly: AssemblyInformationalVersion("3.0.0-preview.1")]
[assembly: AssemblyTitle("红警 3 综合插件管理器")]
namespace CoronaPack {
    internal sealed class Manager : Form {
        static readonly Color Bg=Color.FromArgb(26,27,31),Card=Color.FromArgb(38,40,46),
            Raised=Color.FromArgb(49,51,58),Red=Color.FromArgb(164,38,46),White=Palette.Ink,
            Gold=Palette.Accent,Gray=Palette.Muted,Green=Color.FromArgb(141,213,172);
        readonly ToolTip tips=new ToolTip();
        readonly Timer timer=new Timer{Interval=3000};
        readonly List<Button> needsGame=new List<Button>();
        readonly string location=Path.Combine(Engine.Config,"Game.v1.json");
        Profiles book;
        Deployment game;
        LocationStore locations;
        Catalog catalog;
        Map applied=new Map();
        string selected;
        bool busy,updating;
        float scale;
        Panel list,details;
        Label path,status,summary,count;
        ChoiceBox profiles;
        Button apply,restore,locationButton;
        Map Current { get { return book.Current; } }
        int S(int n) {return (int)Math.Round(n*scale);}
        Font Face(int n,bool bold=false) {
            return new Font("Microsoft YaHei UI",n*scale,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
        }
        T Add<T>(Control parent,T c,int x,int y,int w,int h,int size=14,bool bold=false) where T:Control {
            c.Font=Face(size,bold);
            c.SetBounds(S(x),S(y),S(w),S(h));
            parent.Controls.Add(c);
            return c;
        }
        Label LabelAt(Control parent,string text,int x,int y,int w,int h,Color color,int size=14,bool bold=false) {
            return Add(parent,new Label{Text=text,UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,
                ForeColor=color,BackColor=Color.Transparent},x,y,w,h,size,bold);
        }
        Button ButtonAt(Control parent,string text,int x,int y,int w,int h,Action handler,bool primary=false) {
            var b=Add(parent,new Button{Text=text,FlatStyle=FlatStyle.Flat,ForeColor=White,BackColor=primary?Red:Raised,
                Cursor=Cursors.Hand,UseMnemonic=false,UseVisualStyleBackColor=false},x,y,w,h,14,primary);
            b.FlatAppearance.BorderColor=primary?Color.FromArgb(217,86,77):Palette.Edge;
            b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(190,47,53):Color.FromArgb(75,61,59);
            b.Paint+=delegate(object sender,PaintEventArgs e) {
                if(b.Enabled) return;
                e.Graphics.Clear(Raised);
                TextRenderer.DrawText(e.Graphics,b.Text,b.Font,b.ClientRectangle,Gray,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
            };
            b.Click+=delegate {Try(handler);};
            return b;
        }
        Panel Area(int x,int y,int width,int height,bool scroll=false) {
            return Add(this,new Panel{AutoScroll=scroll,BackColor=Card},x,y,width,height);
        }
        void Try(Action task) {
            try {task();}
            catch(Exception ex) {Error(ex);}
        }
        void Error(Exception e) {
            Engine.Log(e.ToString());
            MessageBox.Show(this,e.Message,"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        bool Confirm(string text) {
            return MessageBox.Show(this,text,Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
        }
        internal Manager() {
            AutoScaleMode=AutoScaleMode.None;
            StartPosition=FormStartPosition.CenterScreen;
            Text="红警 3  ·  综合插件管理器";
            FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false;
            DoubleBuffered=true;
            BackColor=Bg; ForeColor=White;
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            var screen=Screen.PrimaryScreen.WorkingArea;
            using(var g=CreateGraphics()) scale=Math.Min(g.DpiX/96f,Math.Min((screen.Width-26)/1000f,(screen.Height-50)/720f));
            Font=Face(14);
            ClientSize=new Size(S(1000),S(720));
            var banner=Area(0,0,1000,80);
            banner.Paint+=Banner;
            locationButton=ButtonAt(banner,"外部目录",600,22,122,36,delegate {EditLocations();});
            ButtonAt(banner,"插件目录",734,22,106,36,delegate {OpenFolder(Engine.Plugins);});
            ButtonAt(banner,"刷新插件",852,22,122,36,delegate {Reload();status.Text="已刷新插件目录，未执行任何脚本。";});
            LabelAt(this,"游戏目录",26,94,85,34,Gray,14,true);
            path=LabelAt(this,"尚未选择游戏目录",118,94,714,34,White);
            ButtonAt(this,"选择目录",852,94,122,34,Choose);
            var strip=Area(26,142,948,62);
            LabelAt(strip,"当前档位",15,12,78,38,Gold,14,true);
            profiles=Add(strip,new ChoiceBox{AccessibleName="当前档位"},98,14,257,34,15,true);
            profiles.SelectedIndexChanged+=delegate {
                if(updating||profiles.SelectedIndex<0) return;
                Try(delegate {
                    book.Selected=book.List[profiles.SelectedIndex].Text("id");
                    book.Save(); Render();
                    status.Text="已切换档位，点击“应用配置”后生效。";
                });
            };
            ButtonAt(strip,"新建",378,14,72,34,delegate {EditName(0);});
            ButtonAt(strip,"复制",457,14,72,34,delegate {EditName(1);});
            ButtonAt(strip,"重命名",536,14,84,34,delegate {EditName(2);});
            ButtonAt(strip,"导入",648,14,72,34,Import);
            ButtonAt(strip,"导出",727,14,72,34,Export);
            ButtonAt(strip,"恢复默认",815,14,116,34,delegate {
                if(Confirm("恢复此档位默认值？新建档位会清空启用项和设置。")) {book.Reset(); Render();}
            });
            LabelAt(this,"插件列表",26,214,120,38,White,17,true);
            count=LabelAt(this,"",139,215,278,36,Gray,13);
            LabelAt(this,"插件设置",443,214,155,38,White,17,true);
            summary=LabelAt(this,"",595,215,377,36,Gray,13);
            summary.TextAlign=ContentAlignment.MiddleRight;
            list=Area(26,260,400,355,true);
            details=Area(442,260,532,355,true);
            var footer=Area(0,635,1000,85);
            status=LabelAt(footer,"",26,12,475,61,Gold,13);
            ButtonAt(footer,"日志",511,21,76,43,delegate {OpenFolder(Path.Combine(Engine.Home,"Logs"));});
            restore=ButtonAt(footer,"还原初始备份",599,21,151,43,Restore);
            apply=ButtonAt(footer,"应用配置",770,18,204,49,Apply,true);
            FormClosing+=delegate(object o,FormClosingEventArgs a) {a.Cancel=busy;};
            FormClosed+=delegate {timer.Dispose();tips.Dispose();};
            timer.Tick+=delegate {if(!busy && needsGame.Count!=0) RefreshActions();};
            Initialize();
            timer.Start();
        }
        void Banner(object sender,PaintEventArgs e) {
            var g=e.Graphics;g.ScaleTransform(scale,scale);g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var brush=new LinearGradientBrush(new Rectangle(0,0,1000,80),Color.FromArgb(141,29,37),Color.FromArgb(40,28,35),0f))
                g.FillRectangle(brush,0,0,1000,80);
            using(var pen=new Pen(Color.FromArgb(44,Gold))) {
                for(int n=1;n<=6;n++)g.DrawEllipse(pen,591-23*n,40-23*n,n*46,n*46);
                g.DrawLine(pen,440,40,720,40);g.DrawLine(pen,591,0,591,80);
            }
            var star=Enumerable.Range(0,10).Select(i=>{
                double a=i*Math.PI/5,r=i%2==0?22:10;
                return new PointF(49+(float)(r*Math.Sin(a)),40-(float)(r*Math.Cos(a)));
            }).ToArray();
            using(var ink=new SolidBrush(Gold))
            using(var big=new Font("Microsoft YaHei UI",23,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var small=new Font("Microsoft YaHei UI",12,FontStyle.Regular,GraphicsUnit.Pixel)) {
                g.FillPolygon(ink,star);g.DrawEllipse(Pens.BurlyWood,22,13,54,54);
                g.DrawString("红警 3  综合插件管理器",big,Brushes.White,88,10);
                g.DrawString("RA3  1.12      /      3.0  预览版",small,ink,90,48);
            }
        }
        void OpenFolder(string folder) {
            Directory.CreateDirectory(folder);
            Process.Start("explorer.exe",Paths.Quote(folder));
        }
        void Initialize() {
            string last="";
            if(File.Exists(location)) last=Json.Read(location).Text("data");
            else {
                string old=Path.Combine(Engine.Config,"Settings.ini");
                if(File.Exists(old)) last=File.ReadAllLines(old).Where(l=>l.StartsWith("Data=")).Select(l=>l.Substring(5)).FirstOrDefault();
            }
            if(!String.IsNullOrEmpty(last)) {
                try { Connect(last); } catch(Exception e) {Engine.Log(e.Message);game=null;}
            }
            bool steam=false;
            if(game!=null) {
                string key=Path.Combine(Engine.Config,Path.GetFileName(game.Tx.Legacy.root)+".edition");
                steam=File.Exists(key) && File.ReadAllText(key).Trim()=="2";
            }
            book=new Profiles(steam);
            Reload();
            status.Text=game==null?"选择含 Data 的游戏目录。切换档位不会修改游戏文件。":"配置保存在本机，应用后生效。";
        }
        void Connect(string dir) {
            var engine=new Engine(dir);
            engine.Confirm=message=>(bool)Invoke(new Func<bool>(()=>Confirm(message)));
            var next=new Deployment(engine);
            var nextLocations=new LocationStore(Path.GetFileName(engine.root));
            game=next; locations=nextLocations;
            path.Text=game.Tx.Game;
            tips.SetToolTip(path,path.Text);
        }
        List<LocationRequirement> Requirements() {
            var set=catalog.Closure(Current.Strings("enabled"),false);
            var enabled=new List<Plugin>();
            foreach(string id in set) {
                Plugin plugin;
                if(catalog.All.TryGetValue(id,out plugin)) enabled.Add(plugin);
            }
            return LocationRequirements.Collect(enabled);
        }
        void UpdateLocationButton() {
            if(locationButton==null) return;
            List<LocationRequirement> requirements=null;
            try { requirements=Requirements(); }
            catch(Exception) {
                locationButton.Text="外部目录 (!)";
                tips.SetToolTip(locationButton,"外部位置声明冲突，请刷新插件并检查清单");
                return;
            }
            int outstanding=0;
            foreach(var requirement in requirements) {
                string value=locations==null?"":locations.Get(requirement.Id);
                if(String.IsNullOrEmpty(value)) { outstanding++; continue; }
                try { requirement.ValidateBinding(value); }
                catch(Exception) { outstanding++; }
            }
            locationButton.Text=outstanding==0?"外部目录":"外部目录 ("+outstanding+")";
            tips.SetToolTip(locationButton,outstanding==0?"绑定插件声明的外部目录":"有 "+outstanding+" 个外部目录未绑定或校验失败");
        }
        void EditLocations() {
            if(game==null) throw new IOException("请先选择游戏目录。");
            var requirements=Requirements();
            if(requirements.Count==0) {
                MessageBox.Show(this,"当前档位没有插件声明外部目录。","外部目录",MessageBoxButtons.OK,MessageBoxIcon.Information);
                return;
            }
            using(var dialog=new Form{Text="外部目录",BackColor=Bg,ForeColor=White,StartPosition=FormStartPosition.CenterParent,
                    ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,
                    AutoScaleMode=AutoScaleMode.None,ClientSize=new Size(S(720),S(520))}) {
                LabelAt(dialog,"外部目录",22,12,300,32,White,18,true);
                LabelAt(dialog,"路径只对本机游戏目录生效，不写入导出档位。插件只拥有 claims 中声明的文件。",22,48,660,26,Gray,13);
                var rows=Add(dialog,new Panel{AutoScroll=true,BackColor=Card},18,84,684,356);
                var close=ButtonAt(dialog,"关闭",590,456,112,40,delegate {dialog.DialogResult=DialogResult.Cancel;});
                close.DialogResult=DialogResult.Cancel; dialog.CancelButton=close;
                Action render=null;
                render=delegate {
                    ResetPanel(rows);
                    int rowY=0;
                    foreach(var item in requirements) {
                        var requirement=item;
                        string current=locations.Get(requirement.Id);
                        string problem=null;
                        if(String.IsNullOrEmpty(current)) problem="未绑定";
                        else {
                            try { requirement.ValidateBinding(current); }
                            catch(Exception e) { problem=e.Message; }
                            if(problem==null) problem="已就绪";
                        }
                        var row=Add(rows,new Panel{BackColor=Card},0,rowY,660,104);
                        var title=LabelAt(row,requirement.Label+"  ·  "+requirement.Id,16,10,400,28,White,15,true);
                        string detail=(requirement.Target&&requirement.Reference?"target + reference":requirement.Target?"target":"reference")+
                            " / "+requirement.Kind+
                            (requirement.Markers.Count==0?"":"  ·  需包含 "+String.Join("、",requirement.Markers.ToArray()));
                        var summary=LabelAt(row,detail,16,38,400,22,Gray,13);
                        var input=Add(row,new TextBox{Text=current,BackColor=Bg,ForeColor=White,BorderStyle=BorderStyle.FixedSingle,
                            AccessibleName=requirement.Label},16,64,400,27,13);
                        LabelAt(row,problem,426,56,216,26,
                            problem=="未绑定"?Gray:problem=="已就绪"?Green:Palette.Error,12,true);
                        tips.SetToolTip(title,requirement.Id+"  /  插件: "+String.Join("、",requirement.Plugins.ToArray()));
                        tips.SetToolTip(summary,detail);
                        tips.SetToolTip(input,"可直接粘贴带盘符的绝对路径，点击“保存”生效");
                        ButtonAt(row,"选择…",426,14,74,32,delegate {
                            string selected=null;
                            if(requirement.Kind=="directory") {
                                using(var picker=new FolderBrowserDialog{Description=requirement.Label,ShowNewFolderButton=false,
                                        SelectedPath=Directory.Exists(current)?current:""}) {
                                    if(picker.ShowDialog(dialog)==DialogResult.OK) selected=picker.SelectedPath;
                                }
                            } else {
                                using(var picker=new OpenFileDialog{Title=requirement.Label,CheckFileExists=true,Filter="所有文件|*.*",
                                        FileName=File.Exists(current)?current:""}) {
                                    if(picker.ShowDialog(dialog)==DialogResult.OK) selected=picker.FileName;
                                }
                            }
                            if(selected==null) return;
                            try { locations.Set(requirement.Id,selected); }
                            catch(Exception e) { MessageBox.Show(dialog,e.Message,"外部目录",MessageBoxButtons.OK,MessageBoxIcon.Warning); return; }
                            render();
                        });
                        var save=ButtonAt(row,"保存",508,14,62,32,delegate {
                            string value=input.Text.Trim();
                            if(value==current) return;
                            try { locations.Set(requirement.Id,value); }
                            catch(Exception e) { MessageBox.Show(dialog,e.Message,"外部目录",MessageBoxButtons.OK,MessageBoxIcon.Warning); return; }
                            render();
                        });
                        input.KeyDown+=delegate(object sender,KeyEventArgs e) {
                            if(e.KeyCode!=Keys.Enter) return;
                            e.SuppressKeyPress=true;
                            save.PerformClick();
                        };
                        var clear=ButtonAt(row,"清除",578,14,64,32,delegate {
                            locations.Set(requirement.Id,"");
                            render();
                        });
                        clear.Enabled=!String.IsNullOrEmpty(current);
                        rowY+=110;
                    }
                };
                render();
                dialog.ShowDialog(this);
            }
            Render();
        }
        void Choose() {
            using(var dlg=new FolderBrowserDialog{Description="请选择游戏根目录或 Data 文件夹",ShowNewFolderButton=false,
                    SelectedPath=game==null?"":game.Tx.Game}) {
                if(dlg.ShowDialog(this)!=DialogResult.OK) return;
                Connect(dlg.SelectedPath);
                Json.Save(location,new Map{{"data",game.Tx.Legacy.data}});
                Render();
                status.Text="已连接。使用魔改 60 帧时，请核对插件设置中的游戏发行版。";
            }
        }
        void EditName(int operation) {
            using(var dialog=new Form{Text=operation==0?"新建档位":operation==1?"复制档位":"重命名档位",
                BackColor=Bg,ForeColor=White,StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,
                MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,ClientSize=new Size(S(390),S(155))}) {
                LabelAt(dialog,"档位名称",18,10,335,30,Gold);
                var input=Add(dialog,new TextBox{MaxLength=64,Text=operation==0?"":Current.Text("name")+(operation==1?" 副本":"")},18,45,350,34);
                var cancel=ButtonAt(dialog,"取消",163,99,92,36,delegate {});
                cancel.DialogResult=DialogResult.Cancel;
                var ok=ButtonAt(dialog,"保存",267,99,101,36,delegate {},true);
                ok.DialogResult=DialogResult.OK;dialog.AcceptButton=ok;dialog.CancelButton=cancel;
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                string name=input.Text.Trim();
                Json.Check(name!="" && !name.Any(Char.IsControl),"请输入有效名称");
                if(operation==2) {Current["name"]=name;book.Save();}
                else book.Add(operation==0?Profiles.Empty(name):Current,name);
                Render();
            }
        }
        void Import() {
            using(var dlg=new OpenFileDialog{Filter="档位文件|*.json"}) {
                if(dlg.ShowDialog(this)==DialogResult.OK) {book.Import(dlg.FileName);Render();}
            }
        }
        void Export() {
            using(var dlg=new SaveFileDialog{Filter="档位文件|*.json",FileName="profile.json"}) {
                if(dlg.ShowDialog(this)==DialogResult.OK) book.Export(dlg.FileName);
            }
        }
        void Reload() {
            catalog=new Catalog(Engine.Plugins);
            Render();
        }
        void ResetPanel(Panel pane) {
            pane.AutoScrollPosition=Point.Empty;
            while(pane.Controls.Count>0) pane.Controls[0].Dispose();
        }
        void Render() {
            updating=true;
            try {
                profiles.Items.Clear();
                foreach(var profile in book.List) profiles.Items.Add(profile.Text("name"));
                profiles.SelectedIndex=book.List.IndexOf(Current);
                applied=game==null?new Map():game.Tx.Applied;
                bool recovery=game!=null && game.Tx.Pending;
                apply.Enabled=game!=null && !recovery;
                restore.Text=recovery?"恢复上次现场":"还原初始备份";
                restore.Enabled=game!=null && (recovery||game.Tx.HasBackup);
                summary.Text=recovery?"上次切换中断，请先恢复":game==null?"未选择游戏目录":
                    "已应用  /  "+applied.Text("name",Directory.Exists(game.Tx.Legacy.first)?"旧版配置":"尚未部署");
                var enabled=catalog.Closure(Current.Strings("enabled"),false);
                var ids=catalog.All.Keys.Concat(enabled).Concat(applied.Strings("enabled")).Distinct().ToArray();
                if(selected==null||!ids.Contains(selected)) selected=ids.FirstOrDefault();
                count.Text=enabled.Count+" 项已选    /    "+catalog.All.Count+" 项可用"+
                    (catalog.Errors.Count>0?"    /    "+catalog.Errors.Count+" 项异常":"");
                UpdateLocationButton();
                list.SuspendLayout();
                int scroll=-list.AutoScrollPosition.Y;
                ResetPanel(list);
                int y=0;
                foreach(string id in ids) {
                    Plugin p;
                    catalog.All.TryGetValue(id,out p);
                    bool active=enabled.Contains(id),installed=applied.Strings("enabled").Contains(id);
                    var row=Add(list,new Panel{BackColor=id==selected?Color.FromArgb(69,47,47):Card,Cursor=Cursors.Hand},
                        0,y,375,72);
                    if(id==selected) LabelAt(row,"",0,7,4,57,Gold).BackColor=Gold;
                    var icon=Add(row,new SettingIcon(p==null?0:p.Runtime!="none"?2:p.Buttons.Any()?4:p.Doc.ContainsKey("settings")?1:0),
                        14,17,38,38);
                    string title=p==null?id:p.Name;
                    var label=LabelAt(row,title,64,7,240,29,p==null?Palette.Error:White,15,true);
                    var note=LabelAt(row,(p==null?"不可用":p.Kind+"   ·   v"+p.Version)+"   /   "+
                        (installed?"已部署":active?"待应用":"未启用"),64,36,238,26,installed?Green:Gray,13);
                    tips.SetToolTip(label,title+"  /  "+id);
                    EventHandler pick=delegate {if(selected!=id){selected=id;Render();}};
                    row.Click+=pick;icon.Click+=pick;label.Click+=pick;note.Click+=pick;
                    var toggle=Add(row,new Toggle(title){Checked=active,Enabled=p!=null||active},307,18,58,36);
                    toggle.CheckedChanged+=delegate {
                        if(updating)return;
                        bool on=toggle.Checked;
                        Try(delegate {TogglePlugin(id,on);});
                        Render();
                    };
                    LabelAt(list,"",0,y+72,375,1,Gray).BackColor=Palette.Edge;
                    y+=73;
                }
                foreach(string message in catalog.Errors) {
                    var problem=LabelAt(list,message,14,y,350,58,Palette.Error,13);
                    tips.SetToolTip(problem,message);
                    y+=60;
                }
                list.ResumeLayout(true);
                list.AutoScrollPosition=new Point(0,scroll);
                RenderDetails();
            } finally {updating=false;}
        }
        void TogglePlugin(string id,bool on) {
            var set=catalog.Closure(Current.Strings("enabled"),false);
            if(on) {
                foreach(string value in catalog.Closure(new[]{id},true)) set.Add(value);
            } else {
                var children=set.Where(other=>other!=id && catalog.Closure(new[]{other},false).Contains(id)).ToArray();
                if(children.Length!=0 && !Confirm("以下插件依赖此项，是否一起停用？\n"+String.Join("、",children)))return;
                set.ExceptWith(children);
                set.Remove(id);
            }
            Current["enabled"]=set.OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            book.Save();
            selected=id;
            status.Text="档位已保存，应用后生效。";
        }
        void RenderDetails() {
            needsGame.Clear();
            ResetPanel(details);
            if(selected==null) {
                LabelAt(details,"未发现插件",22,16,452,40,White,18,true);
                LabelAt(details,"将带有 plugin.json 的插件文件夹放入插件目录，再点击刷新。",22,68,455,65,Gray);
                return;
            }
            string id=selected;
            Plugin p;
            catalog.All.TryGetValue(id,out p);
            int y=12;
            LabelAt(details,p==null?id:p.Name,20,y,466,32,Gold,18,true);
            y+=36;
            string subtitle=p==null?"插件源文件缺失或清单无效，可关闭该项后重新应用":
                (p.Static?"应用配置时部署":"")+(p.Static&&p.Runtime!="none"?"  ·  ":"")+
                (p.Runtime=="early"?"游戏启动前执行":p.Runtime=="late"?"游戏启动后执行":"");
            LabelAt(details,subtitle,21,y,466,24,Gray,13);
            y+=34;
            var saved=Current.Child("settings");
            if(p!=null) {
                try {
                    var values=p.Settings(saved.Child(id));
                    foreach(var field in p.Doc.Child("settings")) {
                        string key=field.Key;
                        Map spec=(Map)field.Value;
                        string title=spec.Text("label");
                        var name=LabelAt(details,title,21,y,240,34,White);
                        tips.SetToolTip(name,title);
                        Action<object> put=value=>{
                            if(updating)return;
                            values[key]=value;
                            saved[id]=values;
                            Try(book.Save);
                            status.Text="设置已保存，应用后生效。";
                        };
                        if(spec.Text("type")=="boolean") {
                            var toggle=Add(details,new Toggle(title){Checked=(bool)values[key]},434,y,56,34);
                            toggle.CheckedChanged+=delegate {put(toggle.Checked);};
                        } else if(spec.Text("type")=="enum") {
                            var box=Add(details,new ChoiceBox{AccessibleName=title},266,y+1,224,32);
                            box.Items.AddRange(spec.Items("options"));
                            box.SelectedItem=values[key];
                            box.SelectedIndexChanged+=delegate {if(box.SelectedItem!=null)put(box.SelectedItem);};
                        } else {
                            var number=Add(details,new NumericUpDown{AccessibleName=title,Minimum=spec.Number("min"),Maximum=spec.Number("max"),
                                Increment=spec.Number("step",1),Value=values.Number(key),BackColor=Bg,ForeColor=White,BorderStyle=BorderStyle.FixedSingle},
                                266,y+2,224,31,15);
                            number.ValueChanged+=delegate {
                                int n=(int)number.Value,min=spec.Number("min"),step=spec.Number("step",1);
                                if(((long)n-min)%step==0) put(n);
                            };
                            number.Leave+=delegate {number.Value=values.Number(key);};
                        }
                        y+=43;
                    }
                    if(p.Dependencies.Any() || p.Doc.ContainsKey("conflicts")) {
                        var info=String.Join("    ",new[]{
                            p.Dependencies.Any()?"依赖  "+String.Join("、",p.Dependencies.Select(e=>e.Text("id"))):"",
                            p.Doc.ContainsKey("conflicts")?"互斥  "+String.Join("、",p.Doc.Strings("conflicts")):""}.Where(v=>v!=""));
                        tips.SetToolTip(LabelAt(details,info,21,y,464,27,Gray,13),info);
                        y+=32;
                    }
                } catch(Exception e) {
                    LabelAt(details,e.Message,21,y,445,50,Palette.Error);
                    ButtonAt(details,"重置此插件",21,y+52,131,34,delegate {saved.Remove(id);book.Save();Render();});
                    y+=99;
                }
            }
            if(p!=null && p.Locations.Count>0) {
                var parts=new List<string>();
                foreach(var locationSpec in p.Locations) {
                    string bound=locations==null?"":locations.Get(locationSpec.Id);
                    parts.Add(locationSpec.Label+" ("+locationSpec.Id+", "+(locationSpec.IsTarget?"target":"reference")+"/"+locationSpec.Kind+") · "+
                        (String.IsNullOrEmpty(bound)?"未绑定":"已绑定"));
                }
                string locationInfo=String.Join("；",parts.ToArray());
                var locationLabel=LabelAt(details,locationInfo,21,y,464,27,Gray,13);
                tips.SetToolTip(locationLabel,locationInfo);
                y+=32;
            }
            var frozen=applied.Rows("retained").FirstOrDefault(row=>row.Text("id")==id);
            Plugin active=null;
            if(frozen!=null && game!=null) {
                try {active=game.Snapshot(applied,frozen);}
                catch(Exception e) {LabelAt(details,e.Message,21,y,455,48,Palette.Error);y+=52;}
            }
            var displayed=active??p;
            if(displayed==null)return;
            foreach(var button in displayed.Buttons) {
                string action=button.Text("action");
                var b=ButtonAt(details,button.Text("label"),21,y,147,35,delegate {Operate(id,action);});
                b.Enabled=active!=null && !game.Tx.Pending;
                if(b.Enabled && button.Flag("requiresGame")) needsGame.Add(b);
                LabelAt(details,active==null?"应用配置后可用":button.Flag("requiresGame")?"进入游戏主菜单后可用":"已应用版本 "+active.Version,
                    183,y,302,35,Gray,13);
                y+=43;
            }
            if(displayed.Life.Flag("status")) ButtonAt(details,"检查状态",21,y,147,35,delegate {Operate(id,null);}).Enabled=active!=null && !game.Tx.Pending;
            RefreshActions();
        }
        void RefreshActions() {
            if(needsGame.Count==0) return;
            bool running=game!=null && Deployment.GamePid(game.Tx.Game).HasValue;
            foreach(var button in needsGame) button.Enabled=running;
        }
        void Operate(string id,string action) {
            Work("正在调用已部署的插件…",()=>game.Operate(id,action));
        }
        void Apply() {
            if(locations==null) throw new IOException("请先选择游戏目录。");
            var plan=new Plan(catalog,Current,game.Tx.Game,locations.Values);
            if(plan.Values.ContainsKey("game60fps") && !Confirm("将使用 "+
                (plan.Values["game60fps"].Text("edition")=="Steam"?"Steam 版":"标准零售版")+
                " 60 帧文件。请确认游戏发行版匹配，或取消并在插件设置中修改。"))return;
            if(plan.UsesRuntime && !Confirm("此档位含启动任务。管理器将备份原 RA3.exe，并部署启动器和运行资源；含 B2 时还会登记并启动独立监听器。确定应用？"))return;
            book.Save();
            Work("正在校验文件并应用配置，请勿启动游戏…",delegate {
                RuntimeWatch.Stop(game.Tx.Game);
                try { game.Apply(plan); }
                finally {
                    if(game.Tx.Pending) RuntimeWatch.Stop(game.Tx.Game);
                    else RuntimeWatch.Refresh(game.Tx.Game);
                }
                return "已应用  /  "+plan.Name+"    ·    "+plan.Plugins.Count+" 项插件";
            });
        }
        void Restore() {
            bool pending=game.Tx.Pending;
            if(!Confirm(pending?"恢复上次中断前的状态？":"还原原始文件和启动器？已保存的档位不会删除。")) return;
            Work("正在检查和恢复备份…",delegate {
                RuntimeWatch.Stop(game.Tx.Game);
                try {
                    if(pending)game.Tx.Recover();else game.Apply(null);
                } finally {
                    if(game.Tx.Pending) RuntimeWatch.Stop(game.Tx.Game);
                    else RuntimeWatch.Refresh(game.Tx.Game);
                }
                return "恢复完成，已保留档位设置。";
            });
        }
        void Work(string text,Func<string> task) {
            busy=true; Enabled=false; UseWaitCursor=true; status.Text=text;
            var worker=new BackgroundWorker();
            worker.DoWork+=delegate(object sender,DoWorkEventArgs e){e.Result=task();};
            worker.RunWorkerCompleted+=delegate(object sender,RunWorkerCompletedEventArgs e) {
                busy=false; Enabled=true; UseWaitCursor=false;
                worker.Dispose();
                Try(Render);
                if(e.Error is OperationCanceledException)status.Text="已取消操作。";
                else if(e.Error!=null) {status.Text="操作未完成，请查看日志。";Error(e.Error);}
                else {status.Text=(string)e.Result;tips.SetToolTip(status,status.Text);}
            };
            worker.RunWorkerAsync();
        }

        [STAThread] static void Main() {
            bool owns;
            using(var gate=new System.Threading.Mutex(true,@"Local\RA3LocalManagerV2",out owns)) {
                if(!owns){MessageBox.Show("管理器已打开。");return;}
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try {Application.Run(new Manager());}
                catch(Exception e) {Engine.Log(e.ToString());MessageBox.Show(e.Message,"启动管理器失败");}
            }
        }
    }
}
