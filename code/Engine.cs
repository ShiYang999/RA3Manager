using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Globalization;
using System.Collections.Generic;
using System.Threading;
namespace CoronaPack {
public class Profile {
 public int mask; public bool steam; public int mode, fps, zoom=150;
 public bool mod,high,mt=true,far,auto,repair,adjutant=false;
 public static readonly string[] Titles={"单机","联机","自定义"};
 public static readonly int[] Rates={0,60,90,120,144};
 public Profile(int m){adjutant=m==0;mask=m==0?31:0;mode=m;mod=m==0;high=m==1;far=auto=repair=m!=1;}
 public void Toggle(int i,bool v){
  switch(i){case 0:mod=v;if(v)high=false;break;case 1:high=v;if(v)mod=false;break;case 2:mt=v;break;
  case 3:far=v;if(v&&zoom<=100)zoom=150;break;case 4:auto=v;break;case 5:repair=v;break;}
 }
 public bool[] Flags{get{return new[]{mod,high,mt,far,auto&&far,repair};}}
 public void Check(){
  if(mask<0||mask>31||mode==0&&mask!=31||mode==1&&mask!=0||mode<0||mode>2||!Rates.Contains(fps)||zoom<100||zoom>150||zoom%5!=0||mod&&high||far&&zoom==100)throw new IOException("配置不合法，请恢复默认。");
  if(mode==1&&(!high||!mt||far||repair||auto)||mode==0&&(!mod||!mt||!repair||!auto))throw new IOException("预设开关异常。");
 }
  public string Encode(){return String.Join(",",mode,mod,high,mt,far,auto,repair,fps,zoom,mask,adjutant);}
 public static Profile Decode(string s){
  var x=s.Split(new[]{','});var p=new Profile(int.Parse(x[0]));
  p.mod=bool.Parse(x[1]);p.high=bool.Parse(x[2]);p.mt=bool.Parse(x[3]);p.far=bool.Parse(x[4]);p.auto=bool.Parse(x[5]);p.repair=bool.Parse(x[6]);p.fps=int.Parse(x[7]);p.zoom=int.Parse(x[8]);if(x.Length>9&&p.mode==2)p.mask=int.Parse(x[9]);if(x.Length>10)p.adjutant=bool.Parse(x[10]);p.Check();return p;
 }
 public string Name{get{return Titles[mode]+" · "+(mod?(steam?"Steam 60 帧":"学习版 60 帧"):high?"小琪 "+(fps==0?"不限帧":fps+" FPS"):"原版")+(far?" · "+(zoom/100m).ToString("0.00")+" 倍":"")+(adjutant?" · 副官"+(mode==1?"联机版":"非联机版"):"");}}
}
public class Engine {
 public static readonly string Home=AppDomain.CurrentDomain.BaseDirectory,Plugins=Path.Combine(Home,"Plugins"),Config=Path.Combine(Home,"Config");
 public const string Game="ra3_1.12.game";
 public static string[] Names={Game,"RA3Frame112.dll","RA3Frame112.patcher-owner","CoronaMT.dll","CoronaMT.ini","winmm.dll","CnCFpsUnlocker.dll","RA3Local.ini","d3d9.dll"};
 public const string Original="48784ab658eaf8adcb4b368ae4b6fdee5283c352f3430d6e565aa8ebe4f5b110",Patched="cdcf4500c4ddafbe1f4a5969219da7d62fb699d54d42fa9eaa28b7cd278f2bc1",Sixty="f719dea09efa7594e63891e2ee5bbcd659b3d65fd50e396183762584629addbc",Tool="6c40bf72f72056cbd6a3a88efedc90ead7fae06fa754a48144a5306350bd7a09";
 public string data,root,first,pending,state;
 public static string Hash(byte[] b){if(b==null)return "-";using(var s=SHA256.Create())return BitConverter.ToString(s.ComputeHash(b)).Replace("-","").ToLowerInvariant();}
 public static void Require(bool ok,string msg){if(!ok)throw new IOException(msg);}
 public static string Normalize(string folder){
  string p=Path.GetFullPath(folder.Trim().Trim(new[]{'"'})).TrimEnd(Path.DirectorySeparatorChar);
  if(!Path.GetFileName(p).Equals("Data",StringComparison.OrdinalIgnoreCase))p=Path.Combine(p,"Data");
  Require(Directory.Exists(p)&&File.Exists(Path.Combine(p,Game)),"请选择含 ra3_1.12.game 的 Data 目录或它的上级目录。");
  Require(!p.StartsWith(Plugins+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase),"不能选择插件资源目录。");return p;
 }
 public Engine(string d){
  data=Normalize(d);root=Path.Combine(Home,"Backup",Hash(Encoding.UTF8.GetBytes(data.ToUpperInvariant())).Substring(0,24));first=Path.Combine(root,"Original");pending=Path.Combine(root,"Rollback");state=Path.Combine(root,"Applied.txt");
 }
 static void Safe(string p){if(File.Exists(p)||Directory.Exists(p))Require((File.GetAttributes(p)&FileAttributes.ReparsePoint)==0,"不处理链接文件或目录 "+p);}
 public static byte[] Read(string f){Safe(f);Require(!Directory.Exists(f),"存在同名目录 "+f);if(!File.Exists(f))return null;Require(new FileInfo(f).Length<67108864,"文件过大 "+f);return File.ReadAllBytes(f);}
 public static void Atomic(string p,byte[] b){
  Safe(p);if(b==null){File.Delete(p);return;}
  Directory.CreateDirectory(Path.GetDirectoryName(p));string tmp=Path.Combine(Path.GetDirectoryName(p),Guid.NewGuid().ToString("N")+".tmp");
  Exception last=null;
  try{
   for(int attempt=0;attempt<5;attempt++){
    try{
     if(!File.Exists(tmp))using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){f.Write(b,0,b.Length);f.Flush(true);}
     if(File.Exists(p))File.Replace(tmp,p,null);else File.Move(tmp,p);
     return;
    }catch(IOException e){last=e;}
    catch(UnauthorizedAccessException e){last=e;}
    if(attempt<4)Thread.Sleep(100*(attempt+1));
   }
   throw new IOException("无法替换 "+p+"（文件可能正被占用或没有权限）。"+last.Message,last);
  }finally{if(File.Exists(tmp))try{File.Delete(tmp);}catch{}}
 }
 public static void Save(string p,string s){
  var b=Encoding.UTF8.GetBytes(s);
  try{Atomic(p,b);return;}
  catch(IOException){}
  catch(UnauthorizedAccessException){}
  // Configuration/state files do not need ReplaceFile's delete step. Keep
  // saving if a scanner or sync client briefly holds the old file open.
  Safe(p);Require(!Directory.Exists(p),"存在同名目录 "+p);
  Directory.CreateDirectory(Path.GetDirectoryName(p));
  for(int attempt=0;attempt<5;attempt++){
   try{
    using(var f=new FileStream(p,FileMode.Create,FileAccess.Write,FileShare.ReadWrite)){f.Write(b,0,b.Length);f.Flush(true);}
    return;
   }catch(Exception e){
    if(!(e is IOException)&&!(e is UnauthorizedAccessException))throw;
    if(attempt==4)throw new IOException("无法保存 "+p+"（文件可能正被占用或没有权限）。"+e.Message,e);
    Thread.Sleep(100*(attempt+1));
   }
  }
 }
 public static byte[] Asset(string dir,string name){
  string p=Path.Combine(Plugins,dir,name);var b=Read(p);Require(b!=null&&b.Length>0,"缺少插件文件 "+p);
  if(name.EndsWith(".dll"))Require(b.Length>512&&b[0]==77&&b[1]==90&&BitConverter.ToUInt16(b,BitConverter.ToInt32(b,60)+4)==332,"需要 32 位 DLL "+name);return b;
 }
 public const string Steam="359eaedb6ca8f2a81d402f39e49f27c2aebd5af0d5c8867bc76a6f9d68a4057f";
 public static readonly string[] Keys={"enable_tls_allocator","enable_pipeline_hooks","enable_subsystem_hooks","enable_mt_collision","enable_offscreen_drawable_cull"};
 public static byte[] Tune(byte[] b,int mask){
  var text=new UTF8Encoding(false,true).GetString(b);
  for(int i=0;i<Keys.Length;i++){
   var r=new System.Text.RegularExpressions.Regex(@"(?im)^([ 	]*"+Keys[i]+@"[ 	]*=[ 	]*)[01](?=[ 	]*(?:[;#]|?$))");
   Require(r.Matches(text).Count==1,"CoronaMT.ini 配置缺失或重复 "+Keys[i]);
   text=r.Replace(text,"${1}"+((mask>>i)&1));
  }
  return Encoding.UTF8.GetBytes(text);
 }
 public static byte[] Base(bool mod,bool steam=false){
  string folder=Path.Combine(Plugins,mod?Path.Combine("Game60FPS",steam?"Steam":"Standard"):"GameOriginal");var all=Directory.GetFiles(folder).Where(f=>Path.GetFileName(f).StartsWith(Game,StringComparison.OrdinalIgnoreCase)).ToArray();
  Require(all.Length==1,"目录只应有一个游戏主文件 "+folder);var b=Read(all[0]);Require(Hash(b)==(mod?(steam?Steam:Sixty):Original),"游戏资源与核验版本不符，请检查 "+folder);return b;
 }
 public static string Exe(){var f=Directory.GetFiles(Path.Combine(Plugins,"Disengage"),"*.exe");Require(f.Length==1,"Disengage 文件夹中需要且只能有一个补丁 EXE。");return f[0];}
 public static byte[] Cap(byte[] b,int fps){
  Require(Profile.Rates.Contains(fps),"无效帧率");
  int pe=BitConverter.ToInt32(b,60),n=BitConverter.ToUInt16(b,pe+6),h=pe+24+BitConverter.ToUInt16(b,pe+20)+(n-1)*40;
  Require(Encoding.ASCII.GetString(b,h,8).TrimEnd(new[]{'\0'})==".ra3fps","高刷文件格式不兼容。");
  int size=BitConverter.ToInt32(b,h+8),start=BitConverter.ToInt32(b,h+20),end=start+size;
  Require(size>=56&&end+16<=b.Length&&Encoding.ASCII.GetString(b,end-56,7)=="R3UNDO2"&&b.Skip(end).Take(16).All(k=>k==0),"无法识别高刷版本的限帧记录。");
  if(fps!=0){Encoding.ASCII.GetBytes("R3CAP1\0\0").CopyTo(b,end);BitConverter.GetBytes(fps).CopyTo(b,end+8);BitConverter.GetBytes(~fps).CopyTo(b,end+12);BitConverter.GetBytes(size+16).CopyTo(b,h+8);}
  return b;
 }
 internal static void High(byte[][] a,int fps,string approved){
  string exe=Exe(),sha=Hash(Read(exe));Require(sha==approved,"补丁程序已变化，请重新确认。");
  if(sha==Tool){
   var delta=Asset("Disengage","1.6.1.delta");Require(delta.Length==9442,"高刷差异文件损坏");
   int len=a[0].Length;Array.Resize(ref a[0],len+8192);
   for(int i=0;i<1250;i+=5)a[0][BitConverter.ToInt32(delta,i)]=delta[i+4];
   Buffer.BlockCopy(delta,1250,a[0],len,8192);Require(Hash(a[0])==Patched,"小琪高刷模板校验失败。");
   a[1]=Asset("Disengage",Names[1]);a[2]=Asset("Disengage",Names[2]);
   Require(Hash(a[1])=="3a48466b9ebb4c5eaf6b74e0e700b28ffebcfa85821a4c99b90cb7a20d39cb4e","高刷 DLL 版本不匹配。");
  }else{
   var tmp=Directory.CreateDirectory(Path.Combine(Home,"Temp",Guid.NewGuid().ToString("N"))).FullName;
   string file=Path.Combine(tmp,Game);File.WriteAllBytes(file,a[0]);
   using(var proc=Process.Start(new ProcessStartInfo(exe,"--patch \""+file+"\""){UseShellExecute=false,WorkingDirectory=tmp})){
    Require(proc.WaitForExit(60000)&&proc.ExitCode==0,"新版补丁没有成功生成文件，请确认支持 --patch。");}
   for(int i=0;i<3;i++){var path=Path.Combine(tmp,Names[i]);a[i]=Read(path);Require(a[i]!=null,"新版本未生成 "+Names[i]);File.Delete(path);}
   if(!Directory.EnumerateFileSystemEntries(tmp).Any())Directory.Delete(tmp);
  }
  Require(a[2].Length==64&&Hash(a[1])==BitConverter.ToString(a[2],32,32).Replace("-","").ToLowerInvariant(),"高刷 DLL 与归属标记不一致。");
  Cap(a[0],fps);
 }
 public static byte[][] Plan(Profile p,string approved){
  p.Check();var a=new byte[Names.Length][];a[0]=Base(p.mod,p.steam);if(p.high)High(a,p.fps,approved);
  if(p.mt){for(int i=3;i<=5;i++)a[i]=Asset("CoronaMT",Names[i]);a[4]=Tune(a[4],p.mask);}
  if(p.far||p.repair||p.adjutant)LocalFiles(a,p);
  return a;
 }
 internal static void LocalFiles(byte[][] a,Profile p){
   string variant=Path.Combine("Adjutant",p.mode==1?"Online":"Single");
   a[6]=p.adjutant?Asset(variant,Names[6]):Asset("SinglePlayerTools",Names[6]);a[8]=Asset("SinglePlayerTools",Names[8]);
   var lines=Encoding.UTF8.GetString(Asset("SinglePlayerTools",Names[7])).TrimStart(new[]{'\ufeff'}).Split(new[]{'\n'}).Where(l=>!new[]{"zoom","autozoom","autorepair"}.Contains(l.Split(new[]{'='})[0].Trim().ToLowerInvariant())).Select(l=>l.TrimEnd(new[]{'\r'}));
   a[7]=Encoding.UTF8.GetBytes(String.Join("\r\n",lines)+"\r\nzoom="+((p.far?p.zoom:100)/100m).ToString("0.00",CultureInfo.InvariantCulture)+"\r\nautozoom="+(p.far&&p.auto?1:0)+"\r\nautorepair="+(p.repair?1:0)+"\r\n");
 }
 byte[][] Current(){Safe(data);return Names.Select(n=>Read(Path.Combine(data,n))).ToArray();}
 static string Sig(byte[][] a){return String.Join("|",a.Select(Hash));}
 void Snapshot(string dest,byte[][] a,string label){
  string tmp=dest+"-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(tmp);
  for(int i=0;i<a.Length;i++)if(a[i]!=null)Atomic(Path.Combine(tmp,Names[i]),a[i]);
  Save(Path.Combine(tmp,"manifest.txt"),Sig(a)+"\n"+label);Directory.Move(tmp,dest);
 }
 internal byte[][] Load(string folder,out string label){
  Safe(folder);var m=File.ReadAllText(Path.Combine(folder,"manifest.txt")).Split(new[]{'\n'},2);
  var a=Names.Select(n=>Read(Path.Combine(folder,n))).ToArray();
  Require(a[0]!=null&&Sig(a)==m[0],"备份不完整或被改动，已停止。");label=m[1];return a;
 }
 public bool Recovering {get{return Directory.Exists(pending);}}
 public string AdjutantVariant(){
  try{
   byte[] current=Read(Path.Combine(data,Names[6]));if(current==null)return null;
   string hash=Hash(current);
   foreach(string variant in new[]{"Single","Online"}){
    byte[] candidate=Read(Path.Combine(Plugins,"Adjutant",variant,Names[6]));
    if(candidate!=null&&Hash(candidate)==hash)return variant;
   }
  }catch{}
  return null;
 }
 public string Status(){
  if(Recovering)return "上次切换未完成，请先恢复现场";
  if(!File.Exists(state))return "尚未接管此目录";
  var x=File.ReadAllLines(state);return Sig(Current())==x[0]?x[1]:"检测到外部改动，请检查文件";
 }
 public static bool Running(){
  foreach(string s in new[]{"RA3","ra3_1.12","ra3_1.12.game","RA3_1.13","RA3_1.13.game"})
   if(Process.GetProcessesByName(s).Length!=0)return true;
  return false;
 }
 static void Idle(){Require(!Running(),"请退出红警 3 后再切换。");}
 internal static void Initial(byte[][] a){
  // The existing game is backup material only. Never patch it in place.
  var b=a[0];
  Require(b!=null && b.Length>=256 && b[0]==77 && b[1]==90,"原文件不是有效的 Windows 游戏程序，未更改。");
  int pe=BitConverter.ToInt32(b,60);
  Require(pe>=64 && pe<=b.Length-248 && BitConverter.ToUInt32(b,pe)==0x4550 &&
          BitConverter.ToUInt16(b,pe+4)==332 && BitConverter.ToUInt16(b,pe+24)==0x10b &&
          (BitConverter.ToUInt16(b,pe+22)&0x2002)==2,"请选择含 32 位红警 3 主程序的 Data 目录。");
 }
 public Func<string,bool> Confirm;
 public static Action<int> TestPoint;
 void WriteSet(byte[][] before,byte[][] after){
  foreach(int i in new[]{1,2,3,4,5,6,7,8,0}){
   if(Hash(before[i])==Hash(after[i]))continue;
   string p=Path.Combine(data,Names[i]);Require(Hash(Read(p))==Hash(before[i]),"操作中发现外部修改 "+Names[i]);
   Atomic(p,after[i]);if(TestPoint!=null)TestPoint(i);
  }
  Require(Sig(Current())==Sig(after),"写入校验失败。");
 }
 void Retire(){
  var dir=pending+"-done-"+Guid.NewGuid().ToString("N");Directory.Move(pending,dir);
  try{foreach(var n in Names.Concat(new[]{"manifest.txt"}))File.Delete(Path.Combine(dir,n));Directory.Delete(dir);}catch{}
 }
 public void Recover(){
  Idle();string label;var a=Load(pending,out label);var p=label.Split(new[]{'\n'},2);var allowed=p[0].Split(new[]{'|'});var cur=Current();
  for(int i=0;i<a.Length;i++)Require(Hash(cur[i])==Hash(a[i])||Hash(cur[i])==allowed[i],"现场另有改动，需手动核对 "+Names[i]);
  WriteSet(cur,a);Save(state,Sig(a)+"\n"+p[1]);Retire();
 }
 public void Apply(Profile p,string approved){
  Idle();Require(!Recovering,"请先恢复上次切换。");Directory.CreateDirectory(root);Safe(root);
  var before=Current();string prev="初始环境",dummy;string[] known=null;
  if(File.Exists(state)){
   var s=File.ReadAllLines(state);prev=s[1];known=s[0].Split(new[]{'|'});Require(known.Length==Names.Length,"状态记录损坏");
   Require(Directory.Exists(first),"找不到初始备份，已停止。");
  }else Initial(before);
  byte[][] orig=Directory.Exists(first)?Load(first,out dummy):before;
  if(p==null)Require(Directory.Exists(first),"此目录没有初始备份。");
  var target=p==null?orig:Plan(p,approved);
  var conflicts=new System.Collections.Generic.List<string>();
  for(int i=0;i<Names.Length;i++){
   var hash=Hash(before[i]);
   if(hash==Hash(target[i]))continue;
   if(known==null?(i==0||before[i]==null):hash==known[i])continue;
   conflicts.Add(Names[i]+"    "+(target[i]==null?"备份后移出":before[i]==null?"重新写入":"备份后替换"));
  }
  bool force=conflicts.Count>0;
  if(force){
   Require(Confirm!=null,"发现冲突文件");
   if(!Confirm("检测到已有插件或外部更改\n\n"+String.Join("\n",conflicts)+"\n\n仅处理上述冲突及本次配置涉及的文件。替换可能影响其他插件。\n将先备份并校验，保留首次备份。"))throw new OperationCanceledException();
  }
  Idle();Require(Sig(Current())==Sig(before),"准备时游戏目录发生变化。");
  if(!Directory.Exists(first)){
   Snapshot(first,before,data);
   Require(Sig(Load(first,out dummy))==Sig(before),"首次备份回读不一致，未替换游戏文件。");
  }else if(!File.Exists(state))Require(Sig(orig)==Sig(before),"目录已有不同的初始备份，已停止以免覆盖。");
  if(force){
   string saved=Path.Combine(root,"Conflict-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
   Snapshot(saved,before,data);
   Require(Sig(Load(saved,out dummy))==Sig(before),"冲突备份校验失败");Log(saved);
  }
  Idle();Require(Sig(Current())==Sig(before),"备份期间游戏文件发生变化");
  Snapshot(pending,before,Sig(target)+"\n"+prev);
  Require(Sig(Load(pending,out dummy))==Sig(before),"临时备份校验失败");
  try{
   WriteSet(before,target);Save(state,Sig(target)+"\n"+(p==null?"初始环境":p.Name));Retire();
  }catch(Exception e){
   Log("apply failed: "+e);
   try{Recover();}catch(Exception ex){throw new IOException("切换中断，备份保留在 "+pending+"。"+ex.Message);}
   throw new IOException("已回滚。"+e.Message);
  }
 }
 public static void Log(string s){try{Directory.CreateDirectory(Path.Combine(Home,"Logs"));File.AppendAllText(Path.Combine(Home,"Logs","Manager.log"),DateTime.Now+" "+s+Environment.NewLine);}catch{}}
}
}
