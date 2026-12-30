using System;
using System.Text;
using CoronaPack;
class ProfileTests {
    static void Assert(bool ok) { if(!ok) throw new Exception("Profile test failed"); }
    static void Main() {
        var custom = new Profile(2);
        foreach(int m in new[]{0,1,2}){var a=new Profile(m);Assert(a.adjutant==(m==0)&&a.zoom==150&&a.fps==0);string s=a.Encode();Assert(Profile.Decode(s.Substring(0,s.LastIndexOf(","))).adjutant==(m==0));a.adjutant=!a.adjutant;Assert(Profile.Decode(a.Encode()).adjutant==(m!=0));}
        custom.Toggle(0,true);
        custom.Toggle(1,true);
        Assert(!custom.mod && custom.high);
        custom.Toggle(0,true);
        Assert(custom.mod && !custom.high);
        string sample = String.Join("=0\r\n",Engine.Keys)+"=0\r\nparticle_max_per_template=24\r\n";
        foreach(int mode in new[]{0,1,0}) {
            var p = Profile.Decode(new Profile(mode).Encode());
            Assert(p.mt && p.mod==(mode==0) && p.high==(mode==1));
            var actual = Encoding.UTF8.GetString(Engine.Tune(Encoding.UTF8.GetBytes(sample),p.mask));
            Assert(actual==(mode==0 ? sample.Replace("=0","=1") : sample));
        }
        for(int i=0;i<32;i++){
            custom.mask=i;
            Assert(Profile.Decode(custom.Encode()).mask==i);
        }
        Console.WriteLine("Profile tests passed");
    }
}
