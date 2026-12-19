using System;
using System.Linq;
using System.Numerics;
using QueensMap;
using System.Drawing;
using System.IO;
using System.Collections.Generic;
class Check {
    static void Main(string[] args){try{Test(args);}catch(Exception ex){Console.WriteLine(ex.Message+" @ "+ex.StackTrace);Environment.ExitCode=1;}}
    static void Test(string[] args){
       var sw = System.Diagnostics.Stopwatch.StartNew();
       var m=new World(args[0]);
       Console.WriteLine($"{sw.ElapsedMilliseconds} ms {m.Ground.Count} faces {m.Ground.Sum(x=>x.Next.Count)/2} connections");
       Console.WriteLine(string.Join(", ",m.Ground.GroupBy(f=>f.Material).Select(g=>$"{g.Key} {g.Count()}")));
       foreach(var land in new[]{new Vector3(4,-5,1),new Vector3(60,585,-329),new Vector3(24,-49,2)}){
           var local=m.Ground.Where(f=>Vector3.DistanceSquared(f.Center,land)<400);
           Console.WriteLine(land+" "+string.Join(", ",local.GroupBy(f=>f.Material).Select(g=>$"{g.Key} {g.Count()}")));
       }
       foreach(var g in m.Marks.GroupBy(p=>p.Kind))Console.WriteLine($"{g.Key} {g.Count()}");
       var items=m.Marks.Where(p=>p.Kind==Kind.Item).Concat(m.Marks.Where(p=>p.Contents!=null).SelectMany(p=>p.Contents)).ToList();
       if(items.Any(p=>p.Name.Contains("{") || p.Name.Contains("}")))throw new Exception("Unresolved item label");
       if(items.Any(p=>p.Name.Contains("古币") || p.Group==ItemGroup.None))throw new Exception("Currency or missing item category");
       foreach(var g in items.GroupBy(p=>p.Group))Console.WriteLine($"{g.Key} {g.Count()}  {g.First().Title}");
       foreach(var group in new[]{ItemGroup.Consumable,ItemGroup.Weapon,ItemGroup.Thrown,ItemGroup.Accessory,ItemGroup.Key,ItemGroup.Treasure})
           if(!m.Marks.Any(p=>p.Kind==Kind.Item && p.Group==group))throw new Exception($"No loose items for {group}");
       if(!items.Any(p=>p.Name=="特大灵药" && p.Group==ItemGroup.Consumable))throw new Exception("Wrong potion");
       var focus=new MapArt(m,new Trail(),new Route(m),false){Player=new Pose(495,430,168,125),Scale=9};
       var npcs=m.Marks.Where(p=>p.Kind==Kind.Npc).ToList();
       var knight=npcs.Single(p=>p.Name=="阿尔乔特");
       if(npcs.Count!=39 || !npcs.Any(p=>p.Name=="商人翁巴达") ||
          Vector3.Distance(knight.Point,new Vector3(26.033f,-45.2f,2.821f))>.05f)throw new Exception("NPC name or camp transform");
       using(var screen=new Bitmap(720,460))
       using(var gfx=Graphics.FromImage(screen)) {
           focus.Center=knight.Point;focus.FloorZ=knight.Point.Z;
           foreach(bool mini in new[]{true,false}){
               focus.Mini=mini;focus.Items=ItemGroup.None;focus.Draw(gfx,screen.Size);
               if(focus.Hits.Any(h=>h.mark.IsLoot || h.mark.Kind==Kind.Npc))throw new Exception("Spoilers before opt-in");
               focus.Items=ItemGroup.Npc;focus.Draw(gfx,screen.Size);
               if(!focus.Hits.Any(h=>h.mark==knight) || focus.Hits.Any(h=>h.mark.IsLoot))throw new Exception("NPC filter");
           }
           screen.Save("test/npcs.png");
           foreach(var entry in ItemIcons.Choices.Where(c=>c.group!=ItemGroup.Npc)) {
               var pick=m.Marks.First(p=>p.Group==entry.group);
               focus.Center=pick.Point;focus.FloorZ=pick.Point.Z;focus.Items=entry.group;
               focus.Draw(gfx,screen.Size);
               if(!focus.Hits.Any(h=>h.mark==pick) || focus.Hits.Any(h=>h.mark.Kind==Kind.Item && (h.mark.Group&entry.group)==0))
                   throw new Exception("Filter failed for "+entry.name);
               focus.ThisFloorOnly=true;focus.FloorZ+=8;focus.Draw(gfx,screen.Size);
               if(focus.Hits.Any(h=>h.mark==pick))throw new Exception("Item leaked into other floor");
               focus.ThisFloorOnly=false;focus.Draw(gfx,screen.Size);
               if(!focus.Hits.Any(h=>h.mark==pick))throw new Exception("Auto floor missed adjacent pickup");
           }
           foreach(float zoom in new[]{.4f,5.25f}) {
               var lift=m.Marks.First(p=>p.Kind==Kind.Lift);
               focus.Scale=zoom;focus.Items=ItemGroup.None;focus.Loot=false;
               focus.Center=lift.Point;focus.FloorZ=lift.Point.Z;focus.Draw(gfx,screen.Size);
               if(!focus.Hits.Any(h=>h.mark==lift) || focus.Hits.Any(h=>h.mark.IsLoot))throw new Exception("Lift/loot visibility");
           }
       }
       foreach(var l in m.Locations.Values.Take(3)) Console.WriteLine(l.Title+" "+l.Point);
       var home=m.Locations["AI_Ossi_Save"];
       var wall=m.Marks.Single(mark=>mark.Kind==Kind.Secret && Vector3.Distance(mark.Point,new Vector3(4.03f,-4.07f,2.26f))<.08f);
       Console.WriteLine($"{wall.Title} · matches {m.Marks.Count(x=>x.Contents!=null)} containers");
       if(!wall.Title.Contains("女巫魔导书"))throw new Exception("Missing Grimoire");
       var opened=new Progress();opened.Unlocked.Add(wall.Id);opened.Apply(m);
       if(!wall.Remaining)throw new Exception("Uncollected item was hidden");
       opened.Unlocked.Add(wall.Contents.First().Id);opened.Apply(m);
       if(wall.Remaining)throw new Exception("Collected item should be gone");
       new Progress().Apply(m);
       var fresh=new Pose(495,430,168,125);
       var sample=new MapArt(m,new Trail(),new Route(m),true){Live=true,Loot=true,Player=fresh,Center=fresh.Point,FloorZ=fresh.Point.Z-.9f,Scale=3.51f};
       sample.Stack.Update(fresh.Point);
       float baseZ=sample.Stack.Height;
       for(int i=0;i<45;i++)sample.Stack.Update(fresh.Point+new Vector3(0,0,i%2==0?1.3f:-1.3f));
       if(sample.Stack.Height!=baseZ)throw new Exception("Floor jitter");
       if(m.AreaAt(fresh.Point)!="尼亚希德岛")throw new Exception("Area mismatch");
       for(int x=-4;x<=5;x++)for(int y=-10;y<=16;y++)
           if(m.AreaAt(new Vector3(x,y,1.3f))!="尼亚希德岛")throw new Exception($"Start area mismatch {x} {y}");
       if(m.AreaAt(new Vector3(107,555,-331))!="上古界域")throw new Exception("Autumn mismatch");
       using(var pic=new Bitmap(316,316))using(var g=Graphics.FromImage(pic)){
          sample.Draw(g,pic.Size);pic.Save("test/secret.png");
          if(!sample.Hits.Any(h=>h.mark==wall))throw new Exception("Hidden secret");
       }
       for(int i=0;i<28;i++){
           float before=sample.Stack.Height;
           sample.Stack.Update(fresh.Point+new Vector3(0,0,4));
           if(Math.Abs(before-sample.Stack.Height)>.401f)throw new Exception("Floor jumped during climb");
       }
       if(Math.Abs(sample.Stack.Height-baseZ-4)>.1)throw new Exception("Floor locked");
       sample.Stack.Update(fresh.Point-new Vector3(0,0,60));
       if(Math.Abs(sample.Stack.Height-baseZ+60)>.1f)throw new Exception("Slow teleport");
       Console.WriteLine($"{home.Title} {home.Point}");
       int wrong=m.Ground.Where((f,i)=>!m.Blocks.TryGetValue(((int)Math.Floor(f.Center.X/10),(int)Math.Floor(f.Center.Y/10)),out var block) || !block.Contains(i)).Count();
       Console.WriteLine("bad cells "+wrong);
       var s=new Progress();
       s.Unlocked.Add(home.Id);s.Apply(m);
       if(!home.Seen)throw new Exception("Save point missing");
       var walk=new Trail(keep:true);var r=new Route(m);
       r.Set(m.Locations["Autumn_Teleporter"].Point);r.Update(home.Point);
       Console.WriteLine(r.Status+" "+r.Path.Count);
       if(r.Path.Count<3)throw new Exception("Missing connected route");
       r.Set(m.Locations["Castle_Start_Save"].Point);r.Update(home.Point);
       if(r.Path.Count>0)throw new Exception("Unexpected route across separate floors");
       r.Set(null);
       walk.Add(fresh.Point);walk.Add(home.Point);
       if(walk.Samples.Count!=3 || walk.Samples[1]!=Vector3.Zero) throw new Exception("Teleport joined");
       using(var image=new Bitmap(240,240))
       using(var g=Graphics.FromImage(image)) {
           var center=new Vector3(1500,1500,50);
           var line=new Trail(keep:true);
           var art=new MapArt(m,line,new Route(m),false){Live=true,Player=fresh,Center=center,FloorZ=50,Scale=10,ThisFloorOnly=true};
           for(int i=-80;i<=0;i++)line.Samples.Add(center+new Vector3(i*.1f,-7,0));
           line.Samples.AddRange(new[]{center,Vector3.Zero,center+new Vector3(8,0,0),
              center+new Vector3(8,6,0),center+new Vector3(8,6,8),center+new Vector3(-8,6,8)});
           art.Draw(g,image.Size);
           bool TrackAt(int x,int y)=>image.GetPixel(x,y).G>180;
           if(!TrackAt(80,50) || !TrackAt(120,85) || !TrackAt(200,150) ||
              TrackAt(80,85) || TrackAt(160,120) || TrackAt(120,180))throw new Exception("Trail bend, break or height");
       }
       foreach(bool mini in new[]{true,false}) {
         var p=fresh;
         var a=new MapArt(m,walk,r,mini){Live=true,Player=p,Center=p.Point,FloorZ=p.Point.Z-.9f,Scale=mini?8:5};
         using (var pic=new Bitmap(mini?340:1080,mini?340:740))
         using (var g=Graphics.FromImage(pic)) {
           var watch=System.Diagnostics.Stopwatch.StartNew();
           for(int i=0;i<10;i++)a.Draw(g,pic.Size);
           Console.WriteLine("Average draw " + watch.ElapsedMilliseconds/10f+" ms");
           pic.Save(mini?"test/mini.png":"test/map.png");
         }
       }
       if(wrong>0 || m.Locations.Count!=41 || m.Ground.Count!=120572 || home.Name!="奥西的实验室")throw new Exception("Unexpected world");
    }
}
