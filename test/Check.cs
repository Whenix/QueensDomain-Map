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
       if(m.Ground.Count(f=>f.Material!=Surface.Unknown)<.7*m.Ground.Count)throw new Exception("Material coverage");
       bool Has(Vector3 p,Surface type)=>m.Ground.Any(f=>f.Material==type && Vector3.DistanceSquared(f.Center,p)<400);
       if(!Has(new Vector3(4,-5,1),Surface.Sand) || !Has(new Vector3(24,-49,2),Surface.Tile)
          || !Has(new Vector3(60,585,-329),Surface.Metal))throw new Exception("Incorrect local ground");
       foreach(Surface material in Enum.GetValues(typeof(Surface))) {
           var c=TerrainInk.Fill(material,0);
           for(int i=1;i<=TerrainInk.Steps;i++){
               var next=TerrainInk.Fill(material,i);
               if(i<=12 && next!=c || Math.Abs(next.R-c.R)>9 || Math.Abs(next.G-c.G)>9 || Math.Abs(next.B-c.B)>9)
                   throw new Exception("Abrupt ground colour change");
               c=next;
           }
       }
       foreach(var g in m.Marks.GroupBy(p=>p.Kind))Console.WriteLine($"{g.Key} {g.Count()}");
       var items=m.Marks.Where(p=>p.Kind==Kind.Item).Concat(m.Marks.Where(p=>p.Contents!=null).SelectMany(p=>p.Contents)).ToList();
       if(items.Any(p=>p.Name.Contains("{") || p.Name.Contains("}")))throw new Exception("Unresolved item label");
       if(items.Any(p=>p.Name.Contains("古币") || p.Group==ItemGroup.None))throw new Exception("Currency or missing item category");
       foreach(var g in items.GroupBy(p=>p.Group))Console.WriteLine($"{g.Key} {g.Count()}  {g.First().Title}");
       foreach(var group in new[]{ItemGroup.Consumable,ItemGroup.Weapon,ItemGroup.Thrown,ItemGroup.Accessory,ItemGroup.Key,ItemGroup.Treasure})
           if(!m.Marks.Any(p=>p.Kind==Kind.Item && p.Group==group))throw new Exception($"No loose items for {group}");
       if(!items.Any(p=>p.Name=="特大灵药" && p.Group==ItemGroup.Consumable))throw new Exception("Wrong potion");
       var focus=new MapArt(m,new Trail(keep:false),new Route(m),false){Player=new Pose(495,430,168,125),Scale=9};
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
       var overviewRoute=new Route(m);
       var viewSize=new Size(1707,1144);
       var lab=Floors.Frame(overviewRoute,home.Point,false,viewSize);
       bool Fits(Vector3 v,Vector3 center,float zoom)=>
           Math.Abs(v.X-center.X)*zoom<viewSize.Width*.5f && Math.Abs(v.Y-center.Y)*zoom<viewSize.Height*.5f;
       if(lab.zoom<5 || !Fits(m.Locations["Autumn_Teleporter"].Point,lab.center,lab.zoom) ||
          Fits(m.Locations["AI_Scrap_Save"].Point,lab.center,lab.zoom))
          throw new Exception("Lab floor framed remote islands or lost the connected shrine");
       foreach(var spot in m.Locations.Values)foreach(bool only in new[]{true,false}) {
           var frame=Floors.Frame(overviewRoute,spot.Point,only,viewSize);
           if(!Fits(spot.Point,frame.center,frame.zoom) || frame.center.Z!=spot.Point.Z)
               throw new Exception("Current floor anchor outside the map: "+spot.Id);
       }
       var gap=new Vector3(1500,1500,-140);
       var empty=Floors.Frame(overviewRoute,gap,false,viewSize);
       if(empty.center!=gap || empty.zoom<=0)throw new Exception("No navmesh fallback");
       var world=Floors.WorldFrame(m,home.Point.Z,viewSize);
       if(world.center.Z!=home.Point.Z || world.zoom>=lab.zoom ||
          m.Ground.SelectMany(f=>f.Corners).Any(v=>!Fits(v,world.center,world.zoom)))
           throw new Exception("World map cropped terrain");
       Console.WriteLine("Floor frames OK: 41 landmarks x 2 modes, lab and lift fallback");
       var wall=m.Marks.Single(mark=>mark.Kind==Kind.Secret && Vector3.Distance(mark.Point,new Vector3(4.03f,-4.07f,2.26f))<.08f);
       Console.WriteLine($"{wall.Title} · matches {m.Marks.Count(x=>x.Contents!=null)} containers");
       if(!wall.Title.Contains("女巫魔导书"))throw new Exception("Missing Grimoire");
       var opened=new Progress();opened.Unlocked.Add(wall.Id);opened.Apply(m);
       if(!wall.Remaining)throw new Exception("Uncollected item was hidden");
       opened.Unlocked.Add(wall.Contents.First().Id);opened.Apply(m);
       if(wall.Remaining)throw new Exception("Collected item should be gone");
       new Progress().Apply(m);
       string temp=Path.Combine(Path.GetTempPath(),"QueensMapLoot-"+Guid.NewGuid().ToString("N"));
       string allowlist=Path.Combine(temp,"loot-watch.bin");
       using(var feed=new LootFeed(m,temp)) {
           if(!feed.Enable())throw new Exception("Loot feed");
           var ids=File.ReadAllBytes(allowlist);
           var packet=new byte[16+ids.Length/16-1];
           Array.Copy(ids,packet,16);
           var lookup=new Dictionary<string,int>();
           for(int i=16;i<ids.Length;i+=16)lookup[BitConverter.ToString(ids,i,16)]=15+i/16;
           var box=m.Marks.First(x=>x.Kind==Kind.Chest && x.Contents!=null && x.Contents.Count>1);
           var loose=m.Marks.First(x=>x.Kind==Kind.Item);
           void Seen(Landmark target) {
               packet[lookup[target.Id]]=1;
               feed.Apply((byte[])packet.Clone());
           }
           Seen(box);Seen(box.Contents.First());
           if(!box.Remaining)throw new Exception("Partially looted chest hidden");
           foreach(var child in box.Contents)Seen(child);
           Seen(loose);Seen(wall);Seen(wall.Contents.First());
           if(wall.Remaining || box.Remaining || loose.Remaining)throw new Exception("Collected marker visible");
           Array.Clear(packet,16,packet.Length-16);
           packet[0]^=1;
           if(feed.Apply(packet) || wall.Remaining)throw new Exception("Accepted another session");
           packet[0]^=1;
           if(!feed.Apply(packet) || !wall.Remaining || !box.Remaining || !loose.Remaining)throw new Exception("Older save");
           Console.WriteLine("Loot snapshots OK, IDs="+lookup.Count);
       }
       if(File.Exists(allowlist))throw new Exception("Loot session was not cleared");
       Directory.Delete(temp);
       var fresh=new Pose(495,430,168,125);
       var sample=new MapArt(m,new Trail(keep:false),new Route(m),true){Live=true,Loot=true,Player=fresh,Center=fresh.Point,FloorZ=fresh.Point.Z-.9f,Scale=3.51f};
       sample.Stack.Update(fresh.Point);
       float baseZ=sample.Stack.Height;
       for(int i=0;i<45;i++)sample.Stack.Update(fresh.Point+new Vector3(0,0,i%2==0?1.3f:-1.3f));
       if(sample.Stack.Height!=baseZ)throw new Exception("Floor jitter");
       if(m.AreaAt(fresh.Point)!="尼亚希德岛")throw new Exception("Area mismatch");
       for(int x=-4;x<=5;x++)for(int y=-10;y<=16;y++)
           if(m.AreaAt(new Vector3(x,y,1.3f))!="尼亚希德岛")throw new Exception($"Start area mismatch {x} {y}");
       if(m.AreaAt(new Vector3(106.8069f,555.3359f,-331.312f))!="上古界域")throw new Exception("Autumn mismatch");
       using(var pic=new Bitmap(316,316))using(var g=Graphics.FromImage(pic)){
          sample.Draw(g,pic.Size);pic.Save("test/secret.png");
          foreach(bool mini in new[]{true,false}) {
              sample.Mini=mini;
              foreach(int step in new[]{-2,0,2}) {
                  sample.Center=wall.Point+new Vector3(step,0,0);
                  sample.Player=new Pose(0,0,0,0){Point=sample.Center};
                  sample.Draw(g,pic.Size);
                  if(sample.Hits.Single(h=>h.mark==wall).pixel!=sample.Screen(wall.Point))
                      throw new Exception("Secret moved away from the player");
              }
          }
          sample.Mini=true;
       }
       for(int i=0;i<28;i++){
           float before=sample.Stack.Height;
           sample.Stack.Update(fresh.Point+new Vector3(0,0,4));
           if(Math.Abs(before-sample.Stack.Height)>.401f)throw new Exception("Floor jumped during climb");
       }
       if(Math.Abs(sample.Stack.Height-baseZ-4)>.1)throw new Exception("Floor locked");
       sample.Stack.Update(fresh.Point-new Vector3(0,0,60));
       if(Math.Abs(sample.Stack.Height-baseZ+60)>.1f)throw new Exception("Slow teleport");
       var slope=new Floors();
       sample.Player=new Pose(495,430,168,125);
       using(var bitmap=new Bitmap(316,316))using(var g=Graphics.FromImage(bitmap)){
           sample.Loot=false;
           for(int i=0;i<120;i++){
               // Walk 24 m up and back down a 6 m rise, with slight head movement.
               float step=Math.Min(i,120-i)*.4f;
               var feet=fresh.Point+new Vector3(0,-step,step*.25f+.1f*(float)Math.Sin(i));
               float prev=slope.Height;
               slope.Update(feet);
               if(i>0 && Math.Abs(slope.Height-prev)>.401f)throw new Exception("Slope discontinuity");
               if(Math.Abs(slope.Height-feet.Z+.9f)>2.25f)throw new Exception("Lost the active floor");
               sample.Center=sample.Player.Point=feet;sample.FloorZ=slope.Height;
               sample.Draw(g,bitmap.Size);
           }
       }
       Console.WriteLine("120 slope frames OK");
       Console.WriteLine($"{home.Title} {home.Point}");
       int wrong=m.Ground.Where((f,i)=>!m.Blocks.TryGetValue(((int)Math.Floor(f.Center.X/10),(int)Math.Floor(f.Center.Y/10)),out var block) || !block.Contains(i)).Count();
       Console.WriteLine("bad cells "+wrong);
       var s=new Progress{Anchor=new Pose(-59729,7109,-32777,0)};
       s.Unlocked.Add(home.Id);s.Apply(m);
       if(!home.Seen)throw new Exception("Save point missing");
       var walk=new Trail(keep:true);var r=new Route(m);
       r.Set(m.Locations["Autumn_Teleporter"].Point);r.Update(s.Anchor.Point);
       Console.WriteLine(r.Status+" "+r.Path.Count);
       if(r.Path.Count<3)throw new Exception("Missing connected route");
       if(!System.Text.RegularExpressions.Regex.IsMatch(r.Status,@"^路线约 \d+ 米$"))throw new Exception("Route label");
       r.Set(m.Locations["Castle_Start_Save"].Point);r.Update(s.Anchor.Point);
       if(r.Path.Count>0)throw new Exception("Unexpected route across separate floors");
       if(!Floors.Visible(-450,false) || !Floors.Visible(12,false) || Floors.Visible(12.01f,false) ||
          Floors.Visible(-2.51f,true) || !Floors.Visible(2.5f,true))throw new Exception("Signed height limits");
       foreach(Surface material in Enum.GetValues(typeof(Surface)))
           if(TerrainInk.Fill(material,TerrainInk.Depth(-800,false)).G<MapArt.Sea.G+20)
               throw new Exception("Deep ground indistinguishable from empty space");
       var bend=m.Ground.Select(f=>f.Center).Where(v=>v.X>202 && v.X<245 && v.Y>609 && v.Y<679 &&
           v.Z< -341 && v.Z> -351).ToList();
       using(var art=new MapArt(m,walk,r,false){Live=true,Player=fresh,Center=new Vector3(224,644,-329),FloorZ=-329,Scale=7})
       using(var b=new Bitmap(520,600))using(var g=Graphics.FromImage(b)){
           art.Draw(g,b.Size);
           bool Painted(Vector3 v) {
               var p=art.Screen(v);
               return b.GetPixel((int)p.X,(int)p.Y).G>=MapArt.Sea.G+20;
           }
           int visible=bend.Count(Painted);
           if(bend.Count<20 || visible<.9f*bend.Count)throw new Exception("Deep road vanished at bend");
           var landing=new Vector3(177,535,-343);
           var surface=r.SurfaceAt(landing,false);
           if(surface==null || surface.Material!=Surface.Metal || surface.Center.Z< -350 || surface.Center.Z> -347 ||
              m.Ground.Contains(surface) || r.Snap(landing,false).Z!=surface.Center.Z)
               throw new Exception("Metal landing missing or linked into navigation");
           art.Center=landing;art.FloorZ=landing.Z;art.Scale=316/90f;
           art.Draw(g,b.Size);
           if(!Painted(landing))throw new Exception("Pipe hidden on approach");
           art.FloorZ=landing.Z+80;art.Draw(g,b.Size);
           if(!Painted(landing))throw new Exception("Pipe hidden below cliff");
           Console.WriteLine($"Deep bend {visible}/{bend.Count}, metal landing and 80 m drop OK");
       }
       if(r.Snap(gap,false)!=gap)throw new Exception("Snapped outside the map");
       // On this beach the navigation mesh jumps from wet sand to a tunnel 200 m below.
       var shore=new Vector3(-1.31f,15.86f,-1.31f);
       var seaPoint=shore+new Vector3(1.44f,6,0);
       var seaLevel=m.Water.At(seaPoint,float.MinValue,0);
       if(Math.Abs(seaLevel+1.125f)>.02f || m.Ground.Any(f=>f.Material==Surface.DeepWater || f.Material==Surface.Water) ||
          m.Water.Below(gap,r)!=float.MinValue)throw new Exception("Ocean geometry or dry fallback");
       // Check independent water heights, including a translated pool and small collision meshes.
       foreach(var p in new[]{new Vector3(69.9f,-125.8f,-18.925f),new Vector3(-138.2f,-1.5f,-48.556f),
           new Vector3(201.1f,19.4f,-75.225f),new Vector3(125.5f,-243,-92.493f),new Vector3(243.7f,188,-181.955f),
           new Vector3(-448.3f,564.8f,-442.949f)}) {
           if(Math.Abs(m.Water.At(p,p.Z-1,p.Z+1)-p.Z)>.02f)throw new Exception("Water placement "+p);
       }
       var waterFaces=new List<(Face face,Surface paint)>();
       for(int high=-530;high<=240;high++) {
           var range=m.Water.Range(high-1,high,0,false);
           waterFaces.Clear();
           m.Water.Collect(waterFaces,Vector3.Zero,2200,2200,range.bottom,range.top);
           if(waterFaces.Any(f=>f.face.Corners.Any(v=>v.Z<high-1 || v.Z>high)))throw new Exception("Water outside slider at "+high);
       }
       void CheckDrop(Vector3 ledge,Vector3 pool,int low) {
           using(var cliff=new MapArt(m,walk,r,false) {
               Center=ledge,FloorZ=ledge.Z,Depth=new DepthRange(r),Scale=8,Live=true,
               Player=new Pose(0,0,0,0){Point=ledge+new Vector3(0,0,.9f)}})
           using(var image=new Bitmap(720,580))using(var g=Graphics.FromImage(image)) {
               var depth=cliff.Depth;
               depth.Layout(image.Size);depth.Track(ledge);
               var color=TerrainInk.Fill(Surface.DeepWater,TerrainInk.Depth(pool.Z-ledge.Z,false));
               if(depth.Low!=low || color.G<MapArt.Sea.G+40)throw new Exception("Cliff depth or contrast "+ledge);
               foreach(bool mini in new[]{true,false}) {
                   cliff.Mini=mini;cliff.Draw(g,image.Size);
                   var pixel=Point.Round(cliff.Screen(pool));
                   if(cliff.Lower!=low || image.GetPixel(pixel.X,pixel.Y)!=color || cliff.Target(pixel)!=null)
                       throw new Exception("Pool hidden or clickable below cliff "+ledge);
                   if(!cliff.Target(Point.Round(cliff.Screen(ledge))).HasValue)
                       throw new Exception("Water covered ledge "+ledge);
               }
               depth.Wheel(new Point(depth.Rail,depth.Y(depth.Low)),3*120);
               cliff.Draw(g,image.Size);
               var spot=Point.Round(cliff.Screen(pool));
               if(depth.Automatic || depth.Low<=pool.Z || image.GetPixel(spot.X,spot.Y)==color)
                   throw new Exception("Excluded pool survived manual depth change");
           }
       }
       // A deeper pool under a platform must not open the range into the basement.
       CheckDrop(new Vector3(188.233f,24.433f,-44.671f),new Vector3(184.755f,26.692f,-75.225f),-76);
       // An exposed lower pool beside a shelf of shallow water.
       CheckDrop(new Vector3(99.3f,679.3f,-349.971f),new Vector3(103.896f,683.029f,-429.347f),-430);
       CheckDrop(new Vector3(-434.8f,529.033f,-349.238f),new Vector3(-439.304f,539.81f,-442.949f),-444);
       Console.WriteLine("Cliff pools, ledges and 771 manual bands OK");
       var slopeCenter=new Vector3(-67,-133,-.7f);
       using(var coast=new MapArt(m,new Trail(keep:false),new Route(m),true) {
           Center=slopeCenter,FloorZ=slopeCenter.Z,Scale=12,Live=true,
           Player=new Pose(0,0,0,-45){Point=slopeCenter+new Vector3(0,0,.9f)}})
       using(var image=new Bitmap(632,632))using(var g=Graphics.FromImage(image)) {
           coast.Draw(g,image.Size);
           void ShorePoint(int x,int y,Surface expected,float? height) {
               var pixel=Point.Round(coast.Screen(new Vector3(x,y,0)));
               var target=coast.Target(pixel);
               if(image.GetPixel(pixel.X,pixel.Y)!=TerrainInk.Fill(expected,0) || height.HasValue!=target.HasValue ||
                  height.HasValue && Math.Abs(target.Value.Z-height.Value)>.04f)
                   throw new Exception("Shore colour or target at "+pixel);
           }
           // All three points are inside the same ten-metre navigation polygon.
           ShorePoint(-62,-141,Surface.Sand,-.83f);
           ShorePoint(-65,-144,Surface.Water,-1.38f);
           ShorePoint(-68,-149,Surface.DeepWater,null);
           Console.WriteLine("One sloping sand polygon: dry sand, shallows and deep water OK");
       }
       using(var beach=new MapArt(m,new Trail(keep:false),new Route(m),false) {
           Player=new Pose(0,0,0,166){Point=shore+new Vector3(0,0,.9f)},Live=true,
           Center=shore,FloorZ=shore.Z,Scale=9,Depth=new DepthRange(r)})
       using(var image=new Bitmap(720,580))using(var g=Graphics.FromImage(image)) {
           var d=beach.Depth;
           d.Layout(image.Size);d.Track(shore);
           void Paint()=>beach.Draw(g,image.Size);
           Paint();
           var seaPixel=Point.Round(beach.Screen(seaPoint));
           foreach(bool mini in new[]{true,false}) {
               beach.Mini=mini;Paint();
               if(beach.Lower!=-2 || Math.Abs(beach.Upper-shore.Z-12)>.01f || beach.Target(seaPixel)!=null ||
                  image.GetPixel(seaPixel.X,seaPixel.Y)!=TerrainInk.Fill(Surface.DeepWater,0) ||
                  beach.Hits.Any(h=>h.mark.Point.Z<beach.Lower))throw new Exception("Basement visible through sea");
               int sand=0;
               for(int y=240;y<320;y+=2)for(int x=308;x<412;x+=2)
                   if(image.GetPixel(x,y)==TerrainInk.Fill(Surface.Water,0))sand++;
               if(sand<20 || !beach.Target(Point.Round(beach.Screen(shore))).HasValue)
                   throw new Exception("Missing walkable shallows");
           }
           // Including the tunnel in the range must not punch a hole through the sea.
           d.Begin(new Point(d.Rail+40,d.Y(d.Low)+12));d.Move(d.Y(-230)+12);d.End();Paint();
           if(d.Automatic || Math.Abs(d.Low+230)>3)throw new Exception("Narrow lower grip");
           if(beach.Target(seaPixel)!=null)throw new Exception("Water no longer occludes");
           d.Begin(new Point(d.Rail,d.Y(d.High)));d.Move(d.Y(-6));d.End();Paint();
           bool Tunnel()=>beach.Target(seaPixel)?.Z< -190 && image.GetPixel(seaPixel.X,seaPixel.Y)!=TerrainInk.Fill(Surface.DeepWater,0);
           if(!Tunnel())throw new Exception("Manual depth hid tunnel");
           beach.Mini=true;Paint();
           if(beach.Target(seaPixel)!=null)throw new Exception("Manual depth changed the minimap");
           beach.Mini=false;d.Reset();Paint();
           if(beach.Target(seaPixel)!=null || d.High!=11 || d.Low!=-2)throw new Exception("Reset lost water");
           beach.FloorZ=-202;d.Track(new Vector3(shore.X,shore.Y,-202));Paint();
           if(!Tunnel() || d.High!=-190)throw new Exception("Sea followed player underground");
           Console.WriteLine("Beach, water occlusion, shallows, manual dive, reset and underground OK");
       }
       // Moving either world-depth handle must not switch the ocean back on.
       using(var atlas=new MapArt(m,walk,r,false) {
           Live=true,WorldView=true,Depth=new DepthRange(r),Scale=.49f,FloorZ=home.Point.Z,
           Center=home.Point,Player=new Pose(0,0,0,0){Point=home.Point+new Vector3(0,0,.9f)}})
       using(var image=new Bitmap(988,829))using(var g=Graphics.FromImage(image)) {
           var d=atlas.Depth;
           d.Layout(image.Size);d.Track(home.Point);d.ShowAll();
           void CheckWorld() {
               atlas.Draw(g,image.Size);
               if(!atlas.Hits.Any(h=>h.mark==home) || atlas.Target(Point.Round(atlas.Screen(home.Point)))!=home.Point)
                   throw new Exception("Ocean blocked an underground landmark on the world map");
               if(image.GetPixel(80,260)!=MapArt.Sea)throw new Exception("Ocean flooded the world map");
           }
           CheckWorld();
           d.Wheel(new Point(d.Rail,d.Top),-120);
           if(!d.Limited)throw new Exception("World depth did not change");
           CheckWorld();
           d.Wheel(new Point(d.Rail,d.Bottom),120);
           CheckWorld();
           d.Wheel(new Point(d.Rail,d.Y(d.Low)),(-100-d.Low)*120);
           atlas.Draw(g,image.Size);
           if(atlas.Hits.Any(h=>h.mark==home))throw new Exception("World depth ignored the lower handle");
           Console.WriteLine("World overview keeps terrain and landmark picking when either handle moves");
       }
       // The castle used to disappear at the old 1.4x detail threshold.
       var castle=m.Locations["Castle_Start_Save"].Point;
       castle.Z=-348;
       using(var art=new MapArt(m,walk,r,false){Live=true,Player=fresh,Center=castle,FloorZ=castle.Z,Depth=new DepthRange(r)})
       using(var b=new Bitmap(764,832))using(var g=Graphics.FromImage(b)) {
           var depth=art.Depth;
           depth.Track(castle);
           depth.Layout(b.Size);
           int Coverage(){
               art.Draw(g,b.Size);
               int lit=0;
               for(int y=150;y<295;y+=2)for(int x=275;x<412;x+=2)
                   if(b.GetPixel(x,y).G>=MapArt.Sea.G+20)lit++;
               return lit;
           }
           art.Scale=1.39f;int local=Coverage();
           art.Scale=1.41f;int zoomed=Coverage();
           if(zoomed<local*.90f || !depth.Automatic || art.Upper!=-336 || zoomed==0)
               throw new Exception("Castle clipped by zoom in automatic range");
           // The upper castle is more than 12 m above the sample. Check it at full depth too.
           depth.ShowAll();
           art.Scale=1.39f;int before=Coverage();
           art.Scale=1.41f;int after=Coverage();
           if(before<2300 || after<before*.90f)throw new Exception("Castle clipped by zoom");
           depth.Begin(new Point(depth.Rail,depth.Top));depth.Move(depth.Y(-400));depth.End();
           int hidden=Coverage();
           if(hidden>=after*.5f || art.Hits.Any(h=>h.mark.Point.Z>depth.High))throw new Exception("Upper bound ignored");
           var above=r.Snap(castle,false,depth.Low,depth.High);
           if(above.Z>depth.High && above!=castle)throw new Exception("Snap picked outside depth range");
           depth.Reset();if(Coverage()!=zoomed)throw new Exception("Terrain cache not restored");
           depth.ShowAll();
           depth.Begin(new Point(depth.Rail,depth.Bottom));depth.Move(depth.Y(-100));depth.End();
           Coverage();
           if(art.Hits.Any(h=>h.mark.Point.Z<depth.Low))throw new Exception("Lower bound ignored");
           Console.WriteLine($"Castle road samples zoom in {before} -> {after}, limited {hidden}");
       }
       var wide=m.Ground.First(f=>Vector3.DistanceSquared(f.Center,f.Corners[0])>16 &&
           r.Nearest(f.Center)==r.Nearest(Vector3.Lerp(f.Center,f.Corners[0],.5f)));
       r.Set(wide.Center);r.Update(Vector3.Lerp(wide.Center,wide.Corners[0],.5f));
       if(r.Path.Count!=2 || r.Status=="路线约 0 米")throw new Exception("Same face route");
       r.Update(wide.Center);
       if(r.Status!="路线约 0 米" || r.Path[0]!=wide.Center)throw new Exception("Stale distance after move");
       r.Set(null);
       walk.Add(fresh.Point);walk.Add(s.Anchor.Point);
       if(walk.Samples.Count!=3 || walk.Samples[1]!=Vector3.Zero) throw new Exception("Teleport joined");
       using(var image=new Bitmap(240,240))
       using(var g=Graphics.FromImage(image)) {
           var center=new Vector3(1500,1500,50);
           var line=new Trail(keep:true);
           var art=new MapArt(m,line,new Route(m),false){Live=true,Player=fresh,Center=center,FloorZ=50,Scale=10,ThisFloorOnly=true};
           line.Samples.AddRange(new[]{center+new Vector3(-8,-7,0),center+new Vector3(-4,-7,0),
              center+new Vector3(0,-7,0),center,Vector3.Zero,center+new Vector3(8,0,0),
              center+new Vector3(8,6,0),center+new Vector3(8,6,8),center+new Vector3(-8,6,8)});
           art.Draw(g,image.Size);
           bool TrackAt(int x,int y)=>image.GetPixel(x,y).G>180;
           if(!TrackAt(80,50) || !TrackAt(120,85) || !TrackAt(200,150) ||
              TrackAt(80,85) || TrackAt(160,120) || TrackAt(120,180))throw new Exception("Trail bend, break or height");
           line.Samples.Clear();art.Scale=50;
           line.Samples.AddRange(new[]{center-4*Vector3.UnitX,center+4*Vector3.UnitX});
           art.Draw(g,image.Size);
           if(!TrackAt(120,120))throw new Exception("Dropped trail with both endpoints off screen");
           art.Route.Path.AddRange(line.Samples);line.Samples.Clear();
           art.Draw(g,image.Size);
           if(image.GetPixel(120,120).R<200)throw new Exception("Dropped route crossing viewport");
       }
       using(var image=new Bitmap(632,632))
       using(var g=Graphics.FromImage(image))
       using(var art=new MapArt(m,new Trail(keep:true),new Route(m),true)) {
           var center=new Vector3(1500,1500,50);
           art.Player=fresh;art.Center=center;art.Scale=10;art.FloorZ=50;art.ThisFloorOnly=true;
           var points=art.Trail.Samples;
           for(int i=0;i<2050;i++)points.Add(Vector3.Zero);
           points.Add(center-6*Vector3.UnitX);points.Add(center);
           g.ScaleTransform(2,2);
           void Paint()=>art.Draw(g,new Size(316,316));
           bool TrackAt(int x,int y)=>image.GetPixel(316+x*20,316+y*20).G>180;
           Paint();
           if(!TrackAt(-3,0) || TrackAt(3,0))throw new Exception("Initial trail cache");
           points.Add(center+6*Vector3.UnitX);art.Center+=Vector3.UnitY;Paint();
           if(!TrackAt(-3,-1) || !TrackAt(3,-1) || TrackAt(-3,0))throw new Exception("Cached trail lost tail or failed to scroll");
           points[points.Count-3]=center-6*Vector3.UnitY;Paint();
           if(TrackAt(-3,-1) || !TrackAt(0,-4))throw new Exception("Replaced trail left stale pixels");
           art.FloorZ+=6;Paint();
           if(TrackAt(0,-4) || TrackAt(3,-1))throw new Exception("Old floor leaked");
           art.FloorZ=50;Paint();
           if(!TrackAt(0,-4) || !TrackAt(3,-1))throw new Exception("Returning to floor lost trail");
           points.Clear();Paint();
           if(TrackAt(3,-1))throw new Exception("Cleared trail leaked");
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
