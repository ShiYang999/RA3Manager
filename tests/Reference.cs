using System;
using System.IO;
using System.Linq;
using CoronaPack;
class Reference {
    public static void Main() {
        for(int i=0;i<4;i++) {
            var p=new Profile(i==3?0:i);
            p.steam=i==3;
            if(i==1) {p.adjutant=true; p.fps=120;}
            File.WriteAllLines(Path.Combine(Engine.Home,i+".txt"),Engine.Plan(p,Engine.Tool).Select(Engine.Hash));
        }
    }
}
