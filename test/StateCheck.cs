using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using QueensMap;
using V=System.Numerics.Vector3;

class StateCheck {
    static void Expect(bool ok,string reason) {
        if(!ok)throw new Exception(reason);
    }
    // Only the fields consumed by Progress.Load, with synthetic positions and no user data.
    static FileInfo Fixture(string root,string account,string name,float east) {
        var dir=Directory.CreateDirectory(Path.Combine(root,account));
        var bytes=new byte[2048];
        void Tag(int offset,string value)=>Encoding.ASCII.GetBytes(value+"\0").CopyTo(bytes,offset);
        Tag(0,"GVAS");Tag(64,"SaveLocation");Tag(96,"Quat");
        BitConverter.GetBytes(1f).CopyTo(bytes,130);
        Tag(142,"Translation");Tag(170,"Vector");BitConverter.GetBytes(east*100).CopyTo(bytes,198);
        Tag(256,"SavableActorStates");
        string path=Path.Combine(dir.FullName,name);File.WriteAllBytes(path,bytes);return new FileInfo(path);
    }
    static void Main() {
        string dir=Path.Combine(Path.GetTempPath(),"QueensMapTests-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try {
            var p=new V(1,2,3);var q=new V(3,2,3);
            var tr=new Trail(dir);
            Expect(!tr.Keep && tr.Load("World04"),"new installation defaults");
            int t=int.MaxValue-900;
            tr.Add(p,t);tr.Add(q,unchecked(t+1000));tr.Add(p,unchecked(t+2000));
            Expect(tr.Save() && !File.Exists(Path.Combine(dir,"World04.track")) && tr.Samples.Count==0,"temporary trace written");
            Expect(Trail.Alpha(unchecked(t+7000),t)==255 && Trail.Alpha(unchecked(t+8500),t)==127 &&
                   Trail.Alpha(unchecked(t+10000),t)==0,"fade or tick wrap");
            Expect(tr.Expire(unchecked(t+10000)) && tr.Recent.Count==2,"oldest first");
            Expect(tr.Expire(unchecked(t+12000)) && tr.Recent.Count==0,"standing still");
            Expect(tr.SetKeep(true) && new Trail(dir).Keep,"remember opt-in");
            tr.Add(p);tr.Add(q);tr.Pin(p);
            Expect(tr.SetKeep(false) && !new Trail(dir).Keep,"remember opt-out");
            tr.Add(new V(11,2,3));tr.Save();
            var hidden=new Trail(dir);
            Expect(hidden.Load("World04") && hidden.Samples.Count==2 && hidden.Pins.Count==1,"old history and pins");
            Expect(tr.SetKeep(true),"re-enable");
            tr.Add(new V(12,2,3));
            Expect(tr.Samples.Count==4 && tr.Samples[2]==V.Zero,"bridged private movement");
            Console.WriteLine("PASS temporary trail, 10s timeout, fade, timer wrap, persisted preference and manual pins");
            Expect(tr.Load("Pending-test"),"start");
            tr.Add(p);tr.Add(q);tr.Pin(p);
            Expect(tr.Bind("World01"),"first merge");
            Expect(!File.Exists(Path.Combine(dir,"Pending-test.track")),"stale pending record");
            Expect(tr.Load("Pending-test") && tr.Bind("World01"),"reopen");
            Expect(tr.Samples.SequenceEqual(new[]{p,q}) && tr.Pins.Count==1,"duplicate after reopening");
            Expect(tr.Load("World02"),"long trail");
            for(int i=0;i<40000;i++)tr.Add(i%2==0?p:q);
            Expect(tr.Load("Pending-long"),"second trail");
            for(int i=0;i<40000;i++)tr.Add(i%2==0?p:q);
            Expect(tr.Bind("World02"),"large merge");
            var read=new Trail(dir);
            Expect(read.Load("World02") && read.Samples.Count==60000 && read.Samples.Contains(V.Zero),"reload or gap");
            var corrupt=Path.Combine(dir,"World03.track");
            File.WriteAllBytes(corrupt,new byte[14]);
            Expect(tr.Load("Pending-retry"),"pending");
            tr.Add(p);
            Expect(!tr.Bind("World03") && tr.Slot=="Pending-retry" && tr.Samples.Count==1,"failed merge lost pending");
            Expect(File.ReadAllBytes(corrupt).Length==14 && File.Exists(Path.Combine(dir,"Pending-retry.track")),"overwrote invalid file");
            Expect(read.Load("profile-World01","World01") && read.Pins.Count==1,"legacy pins");
            var first=Fixture(dir,"a","World0.sav",5);
            var second=Fixture(dir,"b","World0.sav",5);
            var other=Fixture(dir,"a","World1.sav",5);
            var suspend=Fixture(dir,"a","World0_Suspend_1.sav",5);
            var pos=new V(5,0,0);
            Expect(Progress.SlotOf(first)!=Progress.SlotOf(second),"account collision");
            Expect(Progress.Match(pos,new[]{first,suspend})?.Slot==Progress.SlotOf(first),"suspend mismatch");
            Expect(Progress.Match(pos,new[]{first,second})==null && Progress.Match(pos,new[]{first,other})==null,"ambiguous binding");
            Expect(Progress.Match(pos+new V(20,0,0),new[]{first})==null,"unrelated save");
            Console.WriteLine("PASS profiles, overlapping slots, suspend, migration, merge, retry and 60000-point reload");
        } finally {
            foreach(var file in Directory.GetFiles(dir,"*",SearchOption.AllDirectories))File.Delete(file);
            foreach(var folder in Directory.GetDirectories(dir))Directory.Delete(folder);
            Directory.Delete(dir);
        }
    }
}
