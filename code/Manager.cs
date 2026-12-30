using System;
using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Diagnostics;
using System.Windows.Forms;
using System.ComponentModel;
using System.Threading;
using System.Reflection;
[assembly: AssemblyVersion("2.2.0.0")]
[assembly: AssemblyTitle("红警 3 综合插件管理器")]
namespace CoronaPack {
class Manager:Form{
 static Color bg=Color.FromArgb(31,32,36),red=Color.FromArgb(159,34,39),gold=Palette.Accent,white=Palette.Ink,gray=Palette.Muted;
 readonly Button[] tabs=new Button[3];readonly Toggle[] sw=new Toggle[6];Toggle adjSw;Button adjConsole;
 readonly Profile[] modes={new Profile(0),new Profile(1),new Profile(2)};
 readonly ChoiceBox edition=new ChoiceBox();
 readonly System.Collections.Generic.Dictionary<Control,int> positions=new System.Collections.Generic.Dictionary<Control,int>();
 Label mtDesc,mtOn,modDesc;
 Button advanced;
 string EditionPath{get{return Path.Combine(Engine.Config,Path.GetFileName(game.root)+".edition");}}
 readonly ChoiceBox fps=new ChoiceBox(),zoom=new ChoiceBox();
 readonly ToolTip tips=new ToolTip();
 Label path,status,info,hot;Button apply,restore;Engine game;int mode;bool updating,busy;float scale;
 Profile P{get{return modes[mode];}}
 string settings=Path.Combine(Engine.Config,"Settings.ini");
 string ini(int i){return Path.Combine(Engine.Config,new[]{"SinglePlayer","Multiplayer","Custom"}[i]+".ini");}
 int S(int i){return (int)Math.Round(i*scale);}
 Font Face(int n,bool bold){return new Font("Microsoft YaHei UI",n*scale,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);}
 T Put<T>(T c,int x,int y,int w,int h,int size=14,bool bold=false) where T:Control{
 positions[c]=y;c.Font=Face(size,bold);c.Bounds=new Rectangle(S(x),S(y),S(w),S(h));Controls.Add(c);return c;}
 Label L(string t,int x,int y,int w,int h,Color co,int n=14,bool bold=false){
 return Put(new Label{Text=t,ForeColor=co,UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft},x,y,w,h,n,bold);}
 Button B(string t,int x,int y,int w,int h,Action click){
 var b=Put(new Button{Text=t,FlatStyle=FlatStyle.Flat,ForeColor=white,BackColor=Color.FromArgb(48,49,54),Cursor=Cursors.Hand,UseVisualStyleBackColor=false},x,y,w,h,14,true);
 b.FlatAppearance.BorderColor=Palette.Edge;b.FlatAppearance.MouseOverBackColor=Color.FromArgb(102,48,48);b.Click+=delegate{Try(click);};return b;}
 void Try(Action action){try{action();}catch(Exception e){Error(e);}}
 void Error(Exception e){Engine.Log(e.ToString());MessageBox.Show(this,e.Message,"操作未完成",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
 void Section(string title,int y){L("",24,y+6,4,17,red).BackColor=red;L(title,36,y,165,28,white,16,true);}
 void Line(int y){L("",24,y,706,1,gray).BackColor=Color.FromArgb(64,65,69);}
 Manager(){
 AutoScaleMode=AutoScaleMode.None;StartPosition=FormStartPosition.CenterScreen;Text="红警 3   |   综合插件管理器";BackColor=bg;ForeColor=white;
 FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;DoubleBuffered=true;Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
 var area=Screen.PrimaryScreen.WorkingArea;using(var g=CreateGraphics())scale=Math.Min(g.DpiX/96f,Math.Min((area.Height-56)/880f,(area.Width-32)/756f));
 ClientSize=new Size(S(756),S(880));Font=Face(14,false);
 var header=Put(new Panel(),0,0,756,82);header.Paint+=delegate(object o,PaintEventArgs a){
 var g=a.Graphics;g.ScaleTransform(scale,scale);g.SmoothingMode=SmoothingMode.AntiAlias;
 using(var fill=new LinearGradientBrush(new Rectangle(0,0,756,82),Color.FromArgb(139,27,35),Color.FromArgb(38,23,28),0f))g.FillRectangle(fill,0,0,756,82);
 using(var pen=new Pen(Color.FromArgb(35,gold))){for(int i=1;i<7;i++)g.DrawEllipse(pen,602-i*23,42-i*23,i*46,i*46);g.DrawLine(pen,446,42,756,42);g.DrawLine(pen,602,0,602,82);}
 using(var ink=new SolidBrush(gold))using(var big=new Font("Microsoft YaHei UI",23,FontStyle.Bold,GraphicsUnit.Pixel))using(var little=new Font("Microsoft YaHei UI",13,GraphicsUnit.Pixel)){
 var star=Enumerable.Range(0,10).Select(k=>{double v=k*Math.PI/5,r=k%2==0?22:10;return new PointF(47+(float)(r*Math.Sin(v)),41-(float)(r*Math.Cos(v)));}).ToArray();
 g.FillPolygon(ink,star);g.DrawEllipse(Pens.BurlyWood,20,14,54,54);
 g.DrawString("红警 3  综合插件管理器",big,Brushes.White,88,11);g.DrawString("RA3  1.12     /     v2.2.0",little,ink,91,49);
 g.DrawLine(Pens.BurlyWood,0,81,756,81);}};
 Section("游戏目录",93);info=L("",266,93,463,28,gold,13);info.TextAlign=ContentAlignment.MiddleRight;
 path=L("首次使用请手动选择游戏目录",25,125,587,34,white);path.BackColor=Color.FromArgb(20,21,24);path.Padding=new Padding(S(8),0,0,0);
 B("选择目录",621,125,109,34,Pick);
 L("游戏版本",26,166,120,32,white,15,true);L("按目录记忆，仅用于选择魔改 60 帧文件",147,166,370,32,gray,13);
 Put(edition,527,166,203,32,14,true);edition.Items.AddRange(new object[]{"请选择游戏版本","学习版","Steam 版"});
 edition.SelectedIndex=0;edition.AccessibleName="游戏版本";
 edition.SelectedIndexChanged+=delegate{if(!updating&&game!=null)Try(delegate{Engine.Save(EditionPath,edition.SelectedIndex.ToString());UpdateUI();});};
 for(int i=0;i<3;i++){int k=i;tabs[i]=B(Profile.Titles[i]+"模式",25+i*236,207,233,40,delegate{mode=k;UpdateUI();Persist();});}
 Section("游戏性能",226);B("恢复本页默认",601,225,129,29,delegate{modes[mode]=new Profile(mode);UpdateUI();Persist();});
 string[] titles={"魔改.game文件60帧","小琪原生高刷补丁","CoronaMT 性能优化","单机视距","开局自动拉远","建筑自动维修"};
 string[] desc={"使用独立的 60 帧游戏文件","基于原版游戏文件，和魔改 60 帧互斥","优化渲染、粒子、输入与寻路计算","设置滚轮能拉到的最远距离","开局拉到所选视距，仍可用滚轮调整","按游戏原有费用和速度维修己方建筑"};
 Section("单机辅助",439);
 for(int i=0;i<6;i++){int k=i,y=258+58*i+(i>=3?40:0);Line(y);
 Put(new SettingIcon(new[]{0,0,2,1,2,3}[i]),25,y+10,38,38);var name=L(titles[i],76,y+5,393,25,white,15,true);
 var detail=L(desc[i],76,y+29,415,23,gray,13);if(i==2)mtDesc=detail;if(i==0)modDesc=detail;var c=sw[i]=Put(new Toggle(titles[i]),667,y+10,60,38);
 c.CheckedChanged+=delegate{if(updating)return;P.Toggle(k,c.Checked);UpdateUI();Try(Persist);};
 name.Click+=delegate{if(c.Enabled)c.Checked=!c.Checked;};
 }
 foreach(var f in Profile.Rates)fps.Items.Add(f==0?"不限制":f+" FPS");
 for(int i=100;i<=150;i+=5)zoom.Items.Add((i/100m).ToString("0.00")+" 倍");
 Put(fps,502,331,138,31,15,true);Put(zoom,502,487,138,31,15,true);
 fps.AccessibleName="高刷帧率";zoom.AccessibleName="单机视距倍数";
 fps.SelectedIndexChanged+=delegate{if(!updating&&fps.SelectedIndex>=0){P.fps=Profile.Rates[fps.SelectedIndex];Try(Persist);}};
 zoom.SelectedIndexChanged+=delegate{if(!updating&&zoom.SelectedIndex>=0){P.zoom=100+5*zoom.SelectedIndex;P.far=P.zoom>100;UpdateUI();Try(Persist);}};
 advanced=B("高级配置",502,387,138,32,Advanced);
 mtOn=L("已启用",590,387,137,32,gold,15,true);mtOn.TextAlign=ContentAlignment.MiddleRight;
 hot=L("Ctrl + Alt + R",502,602,138,27,gold,13,true);hot.TextAlign=ContentAlignment.MiddleCenter;
 Section("游戏增强",652);
 int adjY=684;Line(adjY);
 Put(new SettingIcon(4),25,adjY+10,38,38);
 var adjName=L("RA3 副官",76,adjY+5,393,25,white,15,true);
 var adjDetail=L("随游戏启动自动加载；按当前档位自动选版本",76,adjY+29,415,23,gray,13);
 adjConsole=B("副官控制台",502,adjY+13,138,32,AdjutantConsole);
 adjSw=Put(new Toggle("启用副官"),667,adjY+10,60,38);
 adjSw.CheckedChanged+=delegate{if(updating)return;P.adjutant=adjSw.Checked;UpdateUI();Try(Persist);};
 adjName.Click+=delegate{if(adjSw.Enabled)adjSw.Checked=!adjSw.Checked;};
 tips.SetToolTip(adjSw,"随游戏启动自动加载副官。单机档加载非联机版，联机档加载联机版；关闭后不加载。更改后需应用配置。");
 tips.SetToolTip(adjDetail,"随游戏启动自动加载副官。单机档加载非联机版，联机档加载联机版；关闭后不加载。更改后需应用配置。");
 tips.SetToolTip(adjConsole,"先启动游戏并进入主菜单，再打开与当前已部署版本匹配的副官控制台。");
 Line(748);status=L("",25,751,705,30,gold,13);
 restore=B("还原初始备份",25,783,135,39,Restore);B("插件目录",171,783,105,39,delegate{Process.Start("explorer.exe","\""+Engine.Plugins+"\"");});
 apply=B("应用配置",556,783,174,39,Apply);apply.BackColor=red;apply.FlatAppearance.BorderColor=gold;
 FormClosing+=delegate(object o,FormClosingEventArgs a){if(busy)a.Cancel=true;};
 Shown+=delegate{Try(LoadAll);};
 }
 Form Popup(string title,int height){
  return new Form{Text=title,Font=Face(14,false),ForeColor=white,BackColor=bg,StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,ClientSize=new Size(S(540),S(height))};
 }
 Button PopButton(Form d,string t,int x,int y,int w,DialogResult r){
  var b=new Button{Text=t,DialogResult=r,Bounds=new Rectangle(S(x),S(y),S(w),S(36)),FlatStyle=FlatStyle.Flat,ForeColor=white,BackColor=r==DialogResult.OK?red:bg};
  d.Controls.Add(b);return b;
 }
 bool ConfirmUI(string text){
  using(var d=Popup("插件文件冲突",408)){
   d.Controls.Add(new Label{Text=text,Bounds=new Rectangle(S(20),S(16),S(500),S(327)),UseMnemonic=false});
   d.CancelButton=PopButton(d,"取消",20,355,110,DialogResult.Cancel);
   PopButton(d,"备份并强制替换",319,355,200,DialogResult.OK);
   return d.ShowDialog(this)==DialogResult.OK;
  }
 }
 void Advanced(){
  using(var d=Popup("CoronaMT 高级配置",367)){
   var labels=new[]{"TLS 内存分配器","流水线钩子","子系统钩子","多线程碰撞检测","屏外绘制对象剔除"};
   d.Controls.Add(new Label{Text="以下优化可能影响联机同步。单机固定开启，自定义可调整。",ForeColor=gold,Bounds=new Rectangle(S(18),S(15),S(510),S(35))});
   var boxes=new CheckBox[5];
   for(int i=0;i<5;i++){
    if(mode!=2){
     d.Controls.Add(new Label{Text=(P.mask&(1<<i))!=0?"已开启":"已关闭",ForeColor=gold,BackColor=bg,TextAlign=ContentAlignment.MiddleLeft,Bounds=new Rectangle(S(20),S(52+i*45),S(62),S(40))});
     d.Controls.Add(new Label{Text=labels[i]+"    /    "+Engine.Keys[i],UseMnemonic=false,ForeColor=white,BackColor=bg,TextAlign=ContentAlignment.MiddleLeft,Bounds=new Rectangle(S(84),S(52+i*45),S(450),S(40))});
     continue;
    }
    boxes[i]=new CheckBox{Text=labels[i]+"    /    "+Engine.Keys[i],ForeColor=white,BackColor=bg,UseMnemonic=false,Checked=(P.mask&(1<<i))!=0,Bounds=new Rectangle(S(22),S(52+i*45),S(505),S(40))};
    d.Controls.Add(boxes[i]);
   }
   var edit=PopButton(d,"编辑基础 INI",18,309,150,DialogResult.None);
   edit.Click+=delegate{Try(delegate{Process.Start("notepad.exe","\""+Path.Combine(Engine.Plugins,"CoronaMT","CoronaMT.ini")+"\"");});};
   d.CancelButton=PopButton(d,"取消",294,309,105,DialogResult.Cancel);
   PopButton(d,"确定",412,309,105,DialogResult.OK);
   if(d.ShowDialog(this)==DialogResult.OK&&mode==2){P.mask=0;for(int i=0;i<5;i++)if(boxes[i].Checked)P.mask|=1<<i;UpdateUI();Persist();}
  }
 }
 void LayoutMode(){
  bool net=mode==1;
  SuspendLayout();
  foreach(var item in positions){
   Control c=item.Key;int y=item.Value;
   bool hide=net&&((y>=258&&y<316)||(y>=432&&y<652)||c==sw[1]||c==sw[2]||c==advanced);
   c.Visible=!hide&&(c!=mtOn||net);
   c.Top=S(y+(y>=225?42:0)-(net?(y>=652?278:y>=316?58:0):0));
  }
  fps.Left=S(net?590:502);
   ClientSize=new Size(S(756),S(net?602:880));
  if(Visible&&Bottom>Screen.FromControl(this).WorkingArea.Bottom)Top=Math.Max(Screen.FromControl(this).WorkingArea.Top,Screen.FromControl(this).WorkingArea.Bottom-Height);
  ResumeLayout();
 }
 void UpdateUI(){
  updating=true;LayoutMode();
  edition.Enabled=game!=null;
  modDesc.Text=edition.SelectedIndex>0?edition.Text+" · 独立 60 帧游戏文件":"请先选择游戏版本";
  mtDesc.Text=!P.mt?"已关闭":mode==1?"联机时关闭可能影响同步的 5 项额外优化":"可能影响联机同步的优化已开 "+Enumerable.Range(0,5).Count(i=>(P.mask&(1<<i))!=0)+" / 5 项";
  advanced.Enabled=P.mt;
  for(int i=0;i<3;i++){tabs[i].BackColor=i==mode?red:Color.FromArgb(45,46,50);tabs[i].FlatAppearance.BorderColor=i==mode?gold:Palette.Edge;}
  for(int i=0;i<6;i++){sw[i].Checked=P.Flags[i];sw[i].Enabled=mode==2&&(i!=4||P.far);}
  fps.Enabled=P.high;fps.SelectedIndex=Array.IndexOf(Profile.Rates,P.fps);
  zoom.Enabled=mode==0||mode==2&&P.far;zoom.SelectedIndex=P.far?(P.zoom-100)/5:0;
  hot.ForeColor=P.repair?gold:gray;adjSw.Checked=P.adjutant;updating=false;
  bool rec=game!=null&&game.Recovering;
  apply.Enabled=game!=null&&edition.SelectedIndex>0&&!rec;apply.Text="应用"+Profile.Titles[mode]+"配置";
  restore.Text=rec?"恢复上次现场":"还原初始备份";restore.Enabled=game!=null&&(rec||Directory.Exists(game.first));
  info.Text=game==null?"请选择目录":rec?"切换未完成":edition.SelectedIndex<1?"请指定游戏版本":"已选择  RA3 1.12";
 }
 void Persist(){
  for(int i=0;i<3;i++)Engine.Save(ini(i),"Profile="+modes[i].Encode());
  Engine.Save(settings,"Mode="+mode+"\r\nData="+(game==null?"":game.data));
 }
 void LoadAll(){
  Directory.CreateDirectory(Engine.Config);string d="";
  for(int i=0;i<3;i++)if(File.Exists(ini(i))){try{var q=Profile.Decode(File.ReadAllText(ini(i)).Substring(8));if(q.mode==i)modes[i]=q;}catch{Engine.Log("Invalid profile "+i);}}
  if(File.Exists(settings))foreach(var l in File.ReadAllLines(settings)){if(l.StartsWith("Data="))d=l.Substring(5);if(l.StartsWith("Mode="))int.TryParse(l.Substring(5),out mode);}
  if(mode<0||mode>2)mode=0;UpdateUI();status.Text="尚未选择目录。切换页签不会更改游戏文件。";
  if(d.Length==0)Pick();else Connect(d);
 }
 void Pick(){using(var dlg=new FolderBrowserDialog{Description="请选择红警 3 根目录或 Data 目录",ShowNewFolderButton=false,SelectedPath=game==null?"":game.data})if(dlg.ShowDialog(this)==DialogResult.OK)Connect(dlg.SelectedPath);}
 void Connect(string d){var next=new Engine(d);game=next;game.Confirm=msg=>(bool)Invoke(new Func<bool>(()=>ConfirmUI(msg)));
 int v=0;if(File.Exists(EditionPath))int.TryParse(File.ReadAllText(EditionPath),out v);
 updating=true;edition.SelectedIndex=v==1||v==2?v:0;updating=false;path.Text=game.data;tips.SetToolTip(path,game.data);UpdateUI();Persist();Run(null);}
 bool Ask(string s){return MessageBox.Show(this,s,Text,MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;}
 void Restore(){bool rec=game.Recovering;if(Ask(rec?"恢复到上次操作之前的状态？":"将还原首次接管此目录时的文件和配置，确定继续？"))Run(delegate{if(rec)game.Recover();else game.Apply(null,null);});}
 void Apply(){
  P.steam=edition.SelectedIndex==2;string sha=P.high?Engine.Hash(Engine.Read(Engine.Exe())):"";
  if(P.high&&sha!=Engine.Tool&&!Ask("检测到替换过的第三方 EXE，将调用它处理原版副本。仅在信任其来源时继续。\n"+Engine.Exe()+"\nSHA256 "+sha))return;
  Persist();Run(delegate{game.Apply(P,sha);});
 }
 void AdjutantConsole(){
  if(game==null)throw new IOException("请先选择游戏目录。");
  if(!Engine.Running())throw new IOException("请先启动游戏并进入主菜单，再打开副官控制台。\n副官会随游戏启动自动加载，不需要再手动注入。");
  string variant=game.AdjutantVariant();
  if(variant==null)throw new IOException("当前游戏目录没有部署副官，或副官未启用。\n请先勾选“启用副官”并应用配置。");
  string launcher=Path.Combine(Engine.Plugins,"Adjutant",variant,"adjutant_launcher.exe");
  if(!File.Exists(launcher))throw new IOException("缺少副官控制台 "+launcher);
  Process.Start(new ProcessStartInfo(launcher){WorkingDirectory=Path.GetDirectoryName(launcher),UseShellExecute=true});
 }
 void Run(Action work){
  busy=true;Enabled=false;UseWaitCursor=true;status.Text=work==null?"正在核对当前文件…":"正在备份并校验文件，请勿启动游戏…";
  var bgw=new BackgroundWorker();bgw.DoWork+=delegate(object o,DoWorkEventArgs a){if(work!=null)work();a.Result=game.Status();};
  bgw.RunWorkerCompleted+=delegate(object o,RunWorkerCompletedEventArgs a){
   busy=false;Enabled=true;UseWaitCursor=false;UpdateUI();
   if(a.Error is OperationCanceledException)status.Text="已取消，未更改游戏文件。";else if(a.Error!=null){status.Text="操作未完成，请查看提示。";Error(a.Error);}
   else{status.Text="当前环境   /   "+a.Result+"     ·     更改选项后请点应用配置";Engine.Log(game.data+" "+a.Result);}
   bgw.Dispose();};bgw.RunWorkerAsync();
 }
 [STAThread] static void Main(){bool owns;using(var gate=new Mutex(true,@"Local\RA3LocalManagerV2",out owns)){
 if(!owns){MessageBox.Show("管理器已打开。");return;}Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Application.Run(new Manager());}}
}
}
