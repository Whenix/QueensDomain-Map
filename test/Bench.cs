using System;
using System.Linq;
using System.Numerics;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using QueensMap;
using V=System.Numerics.Vector3;
class Bench {
 static void Time(string title,int n,Action task) {
     for(int i=0;i<3;i++)task();
     var times=new double[n]; var timer=new Stopwatch();
     for(int i=0;i<n;i++){timer.Restart();task();timer.Stop();times[i]=timer.Elapsed.TotalMilliseconds;}
     Array.Sort(times);
     Console.WriteLine($"{title} n={n} median={(times[(n-1)/2]+times[n/2])/2:F3} p95={times[(int)Math.Ceiling(n*.95)-1]:F3} max={times[n-1]:F3} ms");
 }
 static void Main(string[] args){

    var timer=Stopwatch.StartNew();
    var world=new World(args[0]);timer.Stop();
    Console.WriteLine($"load {timer.ElapsedMilliseconds} ms faces={world.Ground.Count} POIs={world.Marks.Count} heap={GC.GetTotalMemory(true)/1048576}MiB");
    var p=new Pose(495,430,168,125);var t=new Trail(keep:true);var r=new Route(world);
    using var a=new MapArt(world,t,r,true){Loot=true,Live=true,Player=p,Center=p.Point,FloorZ=p.Point.Z-.9f,Scale=316/90f};
    a.Stack.Update(p.Point);
    using(var buf=new Bitmap(632,632))using(var final=new Bitmap(316,316))
    using(var g=Graphics.FromImage(buf))using(var outer=Graphics.FromImage(final)) {
       g.ScaleTransform(2,2); outer.InterpolationMode=InterpolationMode.Bilinear;outer.PixelOffsetMode=PixelOffsetMode.Half;
       void Mini(){p.Yaw+=1;a.Draw(g,final.Size);outer.DrawImage(buf,new Rectangle(0,0,316,316));}
       Time("Mini316_2x",40,Mini);
       for(int i=0;i<60000;i++)t.Samples.Add(p.Point+new V(i%140-70,i/140%140-70,0));
       Time("Mini_stress60k",16,Mini);t.Samples.Clear();
       for(int i=0;i<60000;i++){
           float s=i*.036f;
           t.Samples.Add(p.Point+new V((float)(33*Math.Cos(s)),(float)(29*Math.Sin(1.5*s)),0));
       }
       Time("Mini_curve60k",16,Mini);
       var origin=p.Point;float floor=a.FloorZ;
       Time("Mini_curve60k_walk",60,()=>{a.Center.X+=.5f;p.Point=a.Center;Mini();});
       a.Center=p.Point=origin;
       Time("Mini_curve60k_floor",16,()=>{a.FloorZ=a.FloorZ==floor?floor+.25f:floor;Mini();});
       a.FloorZ=floor;
       Time("Mini_curve60k_rebuild",16,()=>{
           a.Center.X=origin.X+(a.Center.X>origin.X?-12:12);p.Point=a.Center;Mini();
       });
       a.Center=p.Point=origin;t.Samples.Clear();
    }
    a.Mini=false; a.Scale=5.25f;
    using(var b=new Bitmap(1493,949))using(var g=Graphics.FromImage(b)){
       void Paint(){a.Draw(g,b.Size);}
       Time("Big1493x949",40,Paint);
       a.Items=ItemIcons.Choices.Aggregate(ItemGroup.None,(all,item)=>all|item.group);
       Time("BigAllItems",40,Paint);
       a.Center=new V(108,270,p.Point.Z);a.Scale=Math.Min((1493-24)/1350f,(949-24)/1320f);
       Time("Overview",30,Paint);
       a.ThisFloorOnly=true;Time("OverviewThisFloor",30,Paint);
    }
    var from=world.Locations["AI_Ossi_Save"].Point;
    foreach(string k in new[]{"Autumn_Teleporter","Castle_Start_Save"}){
        var target=world.Locations[k].Point;
        Console.WriteLine($"from={r.Nearest(from)} to={r.Nearest(target)}");
        Time("A*_"+k,28,()=>{r.Set(target);r.Update(from);}); Console.WriteLine("path "+r.Path.Count);
    }
    int missing=0;
    foreach(var m in world.Locations.Values){if(r.Nearest(m.Point)<0)missing++;}
    Console.WriteLine("unmapped locations "+missing);
    Time("100xArea",15,()=> {for(int i=0;i<100;i++) world.AreaAt(p.Point);});
    Console.WriteLine("peakWS "+Process.GetCurrentProcess().PeakWorkingSet64/1048576+"MiB");
 }
}
