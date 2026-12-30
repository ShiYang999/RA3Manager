using System;
using System.IO;
using System.Linq;
using CoronaPack;
class Tests{
 static void Assert(bool f){if(!f)throw new Exception("Test failed");}
 static void Reject(Action f){try{f();}catch(IOException){return;}throw new Exception("unexpected success");}
 static void Main(){
 var d=Path.Combine(Engine.Home,"中文 Test"+Guid.NewGuid(),"Data");Directory.CreateDirectory(d);string f=Path.Combine(d,Engine.Game);var initial=Engine.Base(false); initial[128]^=1; File.WriteAllBytes(f,initial);var e=new Engine(Path.GetDirectoryName(d));
 var online=new Profile(1);online.adjutant=false;e.Apply(online,Engine.Tool);
 Assert(File.ReadAllBytes(Path.Combine(e.first,Engine.Game)).SequenceEqual(initial));
 Assert(Engine.Hash(File.ReadAllBytes(f))==Engine.Patched);Console.WriteLine("Unknown hash -> backed up -> stock-based Disengage OK");
 var p=new Profile(0);p.zoom=135;e.Apply(p,null);Assert(Engine.Hash(File.ReadAllBytes(f))==Engine.Sixty&&File.ReadAllText(Path.Combine(d,"RA3Local.ini")).Contains("1.35"));Console.WriteLine(e.Status());
 var q=new Profile(1);q.adjutant=false;foreach(int cap in Profile.Rates){
 q.fps=cap;e.Apply(q,Engine.Tool);Console.WriteLine(e.Status());var b=File.ReadAllBytes(f);
 Assert(!File.Exists(Path.Combine(d,"d3d9.dll"))&&File.Exists(Path.Combine(d,"winmm.dll")));
 if(cap==0)Assert(Engine.Hash(b)==Engine.Patched);
 else Assert(BitConverter.ToInt32(b,b.Length-4096+1152+8)==cap);
 File.WriteAllBytes(Path.Combine(Engine.Home,"fps"+cap),b);}
 var t=new Profile(2);t.Toggle(0,true);t.Toggle(1,true);Assert(!t.mod&&t.high);t.Toggle(0,true);Assert(!t.high&&t.mod);
 t.adjutant=false;t.mod=t.mt=t.far=t.repair=false;e.Apply(t,null);Assert(Directory.GetFiles(d).Length==1&&Engine.Hash(File.ReadAllBytes(f))==Engine.Original);
 t.repair=true;e.Apply(t,null);Assert(File.ReadAllText(Path.Combine(d,"RA3Local.ini")).Contains("zoom=1.00"));
 Engine.TestPoint=i=>{Engine.TestPoint=null;throw new IOException("Test");};Reject(()=>e.Apply(p,null));Assert(!e.Recovering&&e.Status()==t.Name);
 e.Apply(null,null);Assert(Directory.GetFiles(d).Length==1&&File.ReadAllBytes(f).SequenceEqual(initial));
 File.WriteAllText(Path.Combine(d,"winmm.dll"),"unknown");Reject(()=>e.Apply(q,Engine.Tool));
 e.Confirm=msg=>msg.Contains("winmm.dll");e.Apply(q,Engine.Tool);
 Assert(Directory.GetDirectories(e.root,"Conflict-*").Length==1);
 e.Apply(null,null);Assert(!File.Exists(Path.Combine(d,"winmm.dll")));
 string d2=Path.Combine(Engine.Home,"old"+Guid.NewGuid(),"Data");Directory.CreateDirectory(d2);
 File.WriteAllBytes(Path.Combine(d2,Engine.Game),initial);
 foreach(string name in Engine.Names.Skip(1))File.WriteAllText(Path.Combine(d2,name),"old");
 var g=new Engine(d2);g.Confirm=msg=>false;
 try{g.Apply(p,null);throw new Exception("cancel");}catch(OperationCanceledException){}
 Assert(!Directory.Exists(g.first));g.Confirm=msg=>Engine.Names.Skip(1).All(n=>msg.Contains(n));
 p.steam=true;g.Apply(p,null);Assert(Engine.Hash(File.ReadAllBytes(Path.Combine(d2,Engine.Game)))==Engine.Steam);
 string ini=Path.Combine(d2,"CoronaMT.ini");
 Assert(Engine.Keys.All(k=>File.ReadAllText(ini).Contains(k+"=1")));
 g.Apply(q,Engine.Tool);Assert(Engine.Keys.All(k=>File.ReadAllText(ini).Contains(k+"=0")));
 t.mask=21;t.mt=true;g.Apply(Profile.Decode(t.Encode()),null);
 for(int i=0;i<5;i++)Assert(File.ReadAllText(ini).Contains(Engine.Keys[i]+"="+((21>>i)&1)));
 g.Apply(null,null);
 Assert(Engine.Names.Skip(1).All(n=>File.ReadAllText(Path.Combine(d2,n))=="old"));
 Assert(File.ReadAllBytes(Path.Combine(d2,Engine.Game)).SequenceEqual(initial));
 string d3=Path.Combine(Engine.Home,"adj"+Guid.NewGuid(),"Data");Directory.CreateDirectory(d3);
 File.WriteAllBytes(Path.Combine(d3,Engine.Game),Engine.Base(false));
 var adjEngine=new Engine(Path.GetDirectoryName(d3));var adjProfile=new Profile(0);Assert(adjProfile.adjutant);
 adjEngine.Apply(adjProfile,null);
 Assert(adjEngine.AdjutantVariant()=="Single");
 Assert(Engine.Hash(File.ReadAllBytes(Path.Combine(d3,"CnCFpsUnlocker.dll")))==Engine.Hash(File.ReadAllBytes(Path.Combine(Engine.Plugins,"Adjutant","Single","CnCFpsUnlocker.dll"))));
 Assert(File.ReadAllText(Path.Combine(d3,"RA3Local.ini")).Contains("zoom=1.35")||File.ReadAllText(Path.Combine(d3,"RA3Local.ini")).Contains("zoom=1.50"));
 var adjOnline=new Profile(1);adjOnline.adjutant=true;adjEngine.Apply(adjOnline,Engine.Tool);
 Assert(adjEngine.AdjutantVariant()=="Online");
 Assert(File.ReadAllText(Path.Combine(d3,"RA3Local.ini")).Contains("zoom=1.00")&&File.ReadAllText(Path.Combine(d3,"RA3Local.ini")).Contains("autorepair=0"));
 var adjOff=new Profile(1);adjOff.adjutant=false;adjEngine.Apply(adjOff,Engine.Tool);
 Assert(adjEngine.AdjutantVariant()==null&&!File.Exists(Path.Combine(d3,"d3d9.dll")));
 Assert(Profile.Decode("0,True,False,True,True,True,True,0,150,31").adjutant);
 Assert(!Profile.Decode(new Profile(2).Encode()).adjutant);
 Console.WriteLine("PASS adjutant loader variants, neutral online ini, old-config default and Steam / cancel / conflict / restore / rollback / all masks");
 }}
