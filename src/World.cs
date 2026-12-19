using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Numerics;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace QueensMap {
using V = Vector3;

enum Kind { Crystal, Gate, Lift, Npc, Chest, Secret, Pin, Item }
[Flags]
enum ItemGroup { None=0, Consumable=1, Weapon=2, Thrown=4, Accessory=8, Key=16, Treasure=32, Npc=64 }
class Landmark {
    public V Point;
    public Kind Kind;
    public ItemGroup Group;
    public string Id, Area, Name;
    public bool Seen;
    public List<Landmark> Contents;
    public bool IsLoot=>Kind==Kind.Chest || Kind==Kind.Secret || Kind==Kind.Item;
    public bool Remaining=>Contents!=null && Contents.Count>0?Contents.Any(x=>!x.Seen):!Seen;
    public string Title {
        get {
            if(Contents==null)return string.IsNullOrEmpty(Area)?Name:Area+" · "+Name;
            var names=Contents.Where(x=>!x.Seen).Select(x=>x.Name).Distinct().ToArray();
            if(names.Length==0)return Name;
            return (Seen?"可拾取":Kind==Kind.Secret?"暗格":Name)+" · "+string.Join("、",names);
        }
    }
}
class Face {
    public V[] Corners;
    public V Center;
    public Surface Material;
    public Color[] CornerColors;
    public int Border;
    public List<(int index,V through)> Next = new List<(int,V)>(3);
}

// UE 4.27, uncompressed entries with a full directory index.
sealed class GamePak : IDisposable {
    readonly FileStream file;
    readonly Dictionary<string,(int offset,int length)> entries = new Dictionary<string,(int,int)>();
    public IEnumerable<string> Paths => entries.Keys;
    public bool Has(string key)=>entries.ContainsKey(key);
    public void Dispose() => file.Dispose();
    public static int I(byte[] a,int p) => BitConverter.ToInt32(a,p);
    public static float F(byte[] a,int p) => BitConverter.ToSingle(a,p);
    public static string Str(byte[] a,ref int p) {
        if(p<0 || p>a.Length-4)throw new InvalidDataException("地图字符串缺少长度。");
        int n=I(a,p); p+=4;
        if (n==0) return "";
        if (n < -100000 || n > 100000) throw new InvalidDataException("地图字符串长度异常。");
        int size=n<0?-2*n:n;
        if(size>a.Length-p)throw new InvalidDataException("地图字符串不完整。");
        string s=n<0 ? Encoding.Unicode.GetString(a,p,size-2) : Encoding.UTF8.GetString(a,p,size-1);
        p+=size; return s;
    }
    byte[] Read(long offset,long length) {
        if(offset<0 || length<0 || length>128*1024*1024 || offset>file.Length-length)
            throw new InvalidDataException("地图数据范围不正确。");
        byte[] b=new byte[(int)length];
        file.Position=offset;
        for(int p=0;p<length;) {
            int n=file.Read(b,p,b.Length-p);
            if(n==0) throw new EndOfStreamException(); p+=n;
        }
        return b;
    }
    public GamePak(string path) {
        file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        try {
            byte[] ft=Read(file.Length-221,221);
            if (ft[16]!=0 || I(ft,17)!=0x5a6f12e1 || I(ft,21)!=11)
                throw new InvalidDataException("不支持这个版本的地图包。");
            byte[] idx=Read(BitConverter.ToInt64(ft,25),BitConverter.ToInt64(ft,33));
            int cursor=0;
            Str(idx,ref cursor); cursor+=12;
            if (I(idx,cursor)!=0) cursor+=36;
            if(I(idx,cursor+4)==0) throw new InvalidDataException("找不到地图目录。");
            byte[] dir=Read(BitConverter.ToInt64(idx,cursor+8),BitConverter.ToInt64(idx,cursor+16));
            int start=cursor+48, p=4;
            for (int j=I(dir,0); j>0; --j) {
                string folder=Str(dir,ref p); int count=I(dir,p); p+=4;
                for (int i=0;i<count;i++) {
                    string name=Str(dir,ref p); int index=I(dir,p); p+=4;
                    if (index<0 || !folder.StartsWith("QueensDomain/Content/",StringComparison.Ordinal)) continue;
                    int e=start+index;
                    if(e<start || e>idx.Length-12)throw new InvalidDataException("地图目录项越界。");
                    if (I(idx,e)==unchecked((int)0xe0000000))
                        entries[folder+name]=(I(idx,e+4),I(idx,e+8));
                }
            }
        } catch { file.Dispose(); throw; }
    }
    public int Length(string key)=>entries.TryGetValue(key,out var entry)?entry.length:0;
    public byte[] Get(string key,int offset=0,int limit=int.MaxValue) {
        if(!entries.TryGetValue(key,out var entry)) throw new InvalidDataException("缺少可读地图数据 "+Path.GetFileName(key));
        if(offset<0 || offset>entry.length)throw new InvalidDataException("地图数据偏移无效。");
        return Read((long)entry.offset+53+offset,Math.Min(limit,entry.length-offset));
    }
}

sealed partial class World {
    public readonly List<Face> Ground = new List<Face>();
    public readonly List<Landmark> Marks = new List<Landmark>();
    public readonly Dictionary<(int,int),List<int>> Blocks = new Dictionary<(int,int),List<int>>();
    public readonly Dictionary<string,Landmark> Locations = new Dictionary<string,Landmark>();
    readonly Dictionary<(int,int),List<(V point,string area)>> areaSamples=new Dictionary<(int,int),List<(V,string)>>();
    static int AreaCell(float coordinate)=>(int)Math.Floor(coordinate/25);
    const string Content="QueensDomain/Content/", Maps=Content+"RuinsLevel/Maps/";
    static int I(byte[] a,int p)=>GamePak.I(a,p);
    static float F(byte[] a,int p)=>GamePak.F(a,p);
    public static V Project(float x,float y,float z) => new V(y*.01f,-x*.01f,z*.01f);
    public static bool Valid(V v) => Math.Abs(v.X)<2000 && Math.Abs(v.Y)<2000 && Math.Abs(v.Z)<1000 && v.LengthSquared()>.01f;

    public World(string file) {
        using(var pak=new GamePak(file)) {
            Mesh(pak.Get(Maps+"Ruins_Level_00.uexp"));
            ReadSurfaces(pak);
            TerrainInk.BlendCorners(Ground);
            var names=Translations(pak.Get(Content+"Localization/Game/zh-Hans/Game.locres"));
            var items=pak.Paths.Where(k=>k.StartsWith(Content+"Items/") && k.EndsWith(".uasset"))
                .ToLookup(k=>Path.GetFileNameWithoutExtension(k)+"_C",StringComparer.OrdinalIgnoreCase);
            var pickups=new Dictionary<string,(string title,ItemGroup group)>();
            (string title,ItemGroup group) Pickup(string type) {
                if(pickups.TryGetValue(type,out var known))return known;
                string path=items[type].FirstOrDefault();
                if(path==null)return pickups[type]=default;
                var titles=new List<string>();
                var group=ItemGroup.None;
                foreach(string value in new Level(pak,path).Grants(type)) {
                    if(!value.StartsWith("/Game/Items/") || value=="/Game/Items/Treasure/Coins/Coin.Coin")continue;
                    string info=Content+value.Substring(6).Split('.')[0]+".uasset";
                    if(!pak.Has(info))continue;
                    var item=new Level(pak,info);
                    var category=item.Category();
                    string title=item.Text("Name",names);
                    if(category==ItemGroup.None || string.IsNullOrWhiteSpace(title))continue;
                    titles.Add(title);group|=category;
                }
                return pickups[type]=(titles.Count==0?null:string.Join("、",titles),group);
            }
            var areas=pak.Paths.Where(k=>k.StartsWith(Content+"Blueprints/Areas/") && k.EndsWith(".uasset"))
                .ToLookup(k=>Path.GetFileNameWithoutExtension(k));
            foreach(string path in pak.Paths.Where(k=>k.StartsWith(Maps) &&
                     Regex.IsMatch(k,@"/[1-9]\d\d_.*\.umap$") && !k.Contains("Cutscene"))) {
                var zone=new Level(pak,path);
                string id=Path.GetFileNameWithoutExtension(path);
                string areaKey=id.Substring(0,3) switch {
                    "140"=>"shop","510"=>"au_droptunnel","740"=>"prison","760" when id.Contains("AUT")=>"ros",
                    "770"=>"swamp","775"=>"pt","780"=>"frs","790"=>"sg",
                    _=>id[0] switch {'1'=>"gr",'2'=>"aqr",'3'=>"lib",'4'=>"maus",'5'=>"au",'6'=>"cs",'7'=>"sz",_=>null}
                };
                if(areaKey!=null && names.TryGetValue(areaKey+"_areaname",out string zoneName)) {
                    if(areaKey=="au_droptunnel")zoneName=names["au_droptunnel_save"];
                    foreach(var p in zone.Anchors()) {
                        var cell=(AreaCell(p.X),AreaCell(p.Y));
                        if(!areaSamples.TryGetValue(cell,out var bucket))areaSamples[cell]=bucket=new List<(V,string)>();
                        bucket.Add((p,zoneName));
                    }
                }
                foreach(var point in zone.Points(Pickup,names)) {
                    if(point.Kind==Kind.Gate || point.Kind==Kind.Crystal) {
                        Locations[point.Id]=point;
                        var pathName=areas[point.Id].FirstOrDefault();
                        if (pathName!=null) {
                            var info=new Level(pak,pathName);
                            point.Area=info.Text("Name",names);
                            if(point.Kind==Kind.Crystal) point.Name=info.Text("AreaName",names)??point.Name;
                        }
                    }
                    Marks.Add(point);
                }
            }
        }
        if(Ground.Count==0 || Locations.Count==0) throw new InvalidDataException("没有找到可用的地形或地标。");
        Marks=Marks.OrderBy(m=>m.Kind).ToList();
    }
    public string AreaAt(V p) {
        string area=null; float best=float.MaxValue;
        foreach(var m in Locations.Values) {
            if(string.IsNullOrEmpty(m.Area) || m.Area.Contains("？"))continue;
            float d=V.DistanceSquared(p,m.Point);
            if(d<best){best=d;area=m.Area;}
        }
        if(best<36)return area;
        // A streamed level can have an isolated helper at the world origin.
        var votes=new Dictionary<string,float>();
        int cx=AreaCell(p.X),cy=AreaCell(p.Y);
        for(int x=cx-1;x<=cx+1;x++)for(int y=cy-1;y<=cy+1;y++) {
            if(!areaSamples.TryGetValue((x,y),out var bucket))continue;
            foreach(var a in bucket) {
                V delta=a.point-p;
                float d=delta.LengthSquared()+2*delta.Z*delta.Z;
                if(d>Math.Min(625,best))continue;
                votes.TryGetValue(a.area,out float weight);
                votes[a.area]=weight+1f/(25+d);
            }
        }
        if(votes.Count>0)area=votes.OrderByDescending(v=>v.Value).First().Key;
        return area??"未知区域";
    }
    static Dictionary<string,string> Translations(byte[] b) {
        var result=new Dictionary<string,string>();
        int start=I(b,17), p=start+4;
        var words=new List<string>();
        for(int i=I(b,start);i>0;i--) { words.Add(GamePak.Str(b,ref p)); p+=4; }
        p=37; GamePak.Str(b,ref p); int count=I(b,p); p+=4;
        for(int i=0;i<count;i++) {
            p+=4;string key=GamePak.Str(b,ref p); int id=I(b,p+4);p+=8;
            if(id>=0 && id<words.Count) result[key]=words[id];
        }
        return result;
    }
    // Each map stores the actual landmark transform on the actor's root component.
    sealed partial class Level {
        readonly byte[] header,body;
        public readonly string[] names;
        readonly int imports,exports,count;
        readonly Dictionary<string,int> ids=new Dictionary<string,int>();
        public Level(GamePak pak,string path,bool headerOnly=false) {
            header=pak.Get(path); body=headerOnly?null:pak.Get(Path.ChangeExtension(path,"uexp"));
            if(header.Length<77)throw new InvalidDataException("关卡头部不完整。");
            int p=I(header,45),nameCount=I(header,41);
            if(p<0 || p>header.Length || nameCount<0 || nameCount>(header.Length-p)/8)
                throw new InvalidDataException("关卡名称表无效。");
            names=new string[nameCount];
            for(int i=0;i<names.Length;i++){ names[i]=GamePak.Str(header,ref p); ids[names[i]]=i;p+=4; }
            count=I(header,57);exports=I(header,61);imports=I(header,69);
            if(count<0 || exports<0 || imports<0 || exports+104L*count!=I(header,73) || exports+104L*count>header.Length)
                throw new InvalidDataException("关卡格式已变化。");
        }
        int Obj(int i) => exports+(i-1)*104;
        string Name(int i) => i==0 ? "" : names[I(header,i<0?imports+(-1-i)*28+20:Obj(i)+16)];
        int Field(int index,string key,string type) {
            if(index<=0 || index>count || !ids.TryGetValue(key,out int prop) || !ids.TryGetValue(type,out int kind)) return -1;
            int obj=Obj(index), from=I(header,obj+36)-header.Length, size=I(header,obj+28);
            if(from<0 || size<0 || from>body.Length-size)throw new InvalidDataException("关卡对象范围无效。");
            int stop=from+size;
            for(int p=from;p+25<=stop;p++)
                if(body[p]==(byte)prop && I(body,p)==prop && I(body,p+4)==0 && I(body,p+8)==kind && I(body,p+12)==0) return p;
            return -1;
        }
        int Ref(int i,string prop) {
            int p=Field(i,prop,"ObjectProperty"); return p<0?0:I(body,p+25);
        }
        public string Text(string key,Dictionary<string,string> table,int index=1) {
            int p=Field(index,key,"TextProperty");
            if(p<0 || body[p+29]!=11) return null;
            p+=38;
            return table.TryGetValue(GamePak.Str(body,ref p),out string value)?value:null;
        }
        public IEnumerable<V> Anchors() {
            if(!ids.ContainsKey("RelativeLocation"))yield break;
            var cells=new HashSet<(int,int,int)>();
            for(int i=1;i<=count;i++) {
                if(Name(I(header,Obj(i)+12))!="PersistentLevel")continue;
                int root=Ref(i,"RootComponent");
                int p=Field(root,"RelativeLocation","StructProperty");
                if(p<0 || I(body,p+16)!=12 || Ref(root,"AttachParent")!=0)continue;
                p+=49;
                V v=Project(F(body,p),F(body,p+4),F(body,p+8));
                if(Valid(v) && cells.Add(((int)(v.X/4),(int)(v.Y/4),(int)(v.Z/3))))yield return v;
            }
        }
        string GuidOf(int index) {
            int p=Field(index,"GUIDs","ArrayProperty");
            return p>=0 && I(body,p+16)>=69?BitConverter.ToString(body,p+86,16):null;
        }
        // UE4 stores the granted item paths on the blueprint default object.
        // Other references can be icons, display templates or a weaker potion.
        public IEnumerable<string> Grants(string type) {
            if(!ids.ContainsKey("ItemsToGrant"))yield break;
            string target="Default__"+type;
            for(int i=1;i<=count;i++) {
                if(!string.Equals(Name(i),target,StringComparison.OrdinalIgnoreCase))continue;
                int p=Field(i,"ItemsToGrant","MapProperty");
                if(p<0)yield break;
                int size=I(body,p+16);p+=41;
                if(size<8 || p+(long)size>body.Length)yield break;
                int end=p+size,removed=I(body,p);
                if(removed<0 || removed>(size-8)/12)yield break;
                p+=4+12*removed;
                int entries=I(body,p);p+=4;
                if(entries<1 || entries>(end-p)/16)yield break;
                for(int j=0;j<entries;j++,p+=16) {
                    int key=I(body,p);
                    if((uint)key<names.Length && I(body,p+8)==0)yield return names[key];
                }
                yield break;
            }
        }
        public ItemGroup Category() {
            int p=Field(1,"Category","ByteProperty");
            if(p<0 || I(body,p+16)!=8)return ItemGroup.None;
            return names[I(body,p+33)] switch {
                "ItemCategory::NewEnumerator0"=>ItemGroup.Consumable,
                "ItemCategory::NewEnumerator1"=>ItemGroup.Accessory,
                "ItemCategory::NewEnumerator2"=>ItemGroup.Weapon,
                "ItemCategory::NewEnumerator3"=>ItemGroup.Thrown,
                "ItemCategory::NewEnumerator5"=>ItemGroup.Key,
                "ItemCategory::NewEnumerator7"=>ItemGroup.Treasure,
                _=>ItemGroup.None
            };
        }
        public IEnumerable<Landmark> Points(Func<string,(string title,ItemGroup group)> pickup,Dictionary<string,string> translations) {
            var loose=new Dictionary<int,Landmark>();
            var inside=new HashSet<int>();
            for(int i=1;i<=count;i++) {
                string type=Name(I(header,Obj(i)));
                var point=new Landmark();
                if(type=="Checkpoint_C") {point.Kind=Kind.Crystal;point.Name="晶石碑";}
                else if(type=="Teleporter_C") {point.Kind=Kind.Gate;point.Name="飞翼祭坛";}
                else if(type.EndsWith("_C") && type.Contains("Chest")) {point.Kind=Kind.Chest;point.Name="宝箱";}
                else if(type.EndsWith("SecretWall_C")) {point.Kind=Kind.Secret;point.Name="暗墙";}
                else if(type.EndsWith("_C") && (type.Contains("Lift") || type.Contains("Elevator")) &&
                    !type.Contains("Lever") && !type.Contains("Switch") && !type.Contains("Broken")) {point.Kind=Kind.Lift;point.Name="升降机";}
                else if(type.EndsWith("_C") && Name(I(header,Obj(i)+12))=="PersistentLevel") {
                    if(Ref(i,"LookAtPlayerArea")>0 && Ref(i,"InteractBox")>0) {
                        point.Kind=Kind.Npc;
                        point.Name=Text("name",translations,i)??Text("Name",translations,i);
                    } else {
                        point.Kind=Kind.Item;(point.Name,point.Group)=pickup(type);
                    }
                    if(point.Name==null)continue;
                } else continue;
                int root=Ref(i,"RootComponent");
                int p=Field(root,"RelativeLocation","StructProperty");
                if(p<0 || I(body,p+16)!=12)continue;
                p+=49;
                point.Point=Project(F(body,p),F(body,p+4),F(body,p+8));
                int parent=Ref(root,"AttachParent");
                if(parent!=0) {
                    // NPC groups in these maps use a single translated scene root.
                    if(point.Kind!=Kind.Npc || Ref(parent,"AttachParent")!=0 ||
                       Field(parent,"RelativeRotation","StructProperty")>=0 || Field(parent,"RelativeScale3D","StructProperty")>=0)continue;
                    int offset=Field(parent,"RelativeLocation","StructProperty");
                    if(offset<0 || I(body,offset+16)!=12)continue;
                    offset+=49;
                    point.Point+=Project(F(body,offset),F(body,offset+4),F(body,offset+8));
                }
                if(!Valid(point.Point)) continue;
                if(point.Kind==Kind.Npc){yield return point;continue;}
                if(point.Kind==Kind.Crystal || point.Kind==Kind.Gate) {
                    point.Id=Name(Ref(i,"LocationData")); if (point.Id=="") continue;
                } else {
                    point.Id=GuidOf(i);
                }
                if(point.Kind==Kind.Item){if(point.Id!=null)loose[i]=point;continue;}
                if(point.IsLoot) {
                    int q=Field(i,point.Kind==Kind.Chest?"ActorsToActivateOnOpen":"ActivatableTargets","ArrayProperty");
                    if(q>=0) {
                        int num=I(body,q+33);
                        if(num<0 || num>(I(body,q+16)-4)/4)throw new InvalidDataException("暗格记录不完整。");
                        for(int k=0;k<num;k++) {
                            int linked=I(body,q+37+4*k);
                            if(linked<=0 || linked>count)continue;
                            var (title,group)=pickup(Name(I(header,Obj(linked))));
                            string id=GuidOf(linked);
                            if(title==null || id==null)continue;
                            if(point.Contents==null)point.Contents=new List<Landmark>();
                            point.Contents.Add(new Landmark{Kind=Kind.Item,Name=title,Group=group,Id=id});
                            inside.Add(linked);
                        }
                    }
                }
                yield return point;
            }
            foreach(var entry in loose)if(!inside.Contains(entry.Key))yield return entry.Value;
        }
    }

    void Connect(int i,int j,V mid) {
        Ground[i].Next.Add((j,mid)); Ground[j].Next.Add((i,mid));
    }
    struct Seam { public int Index,Side; public V A,B; }
    static float Axis(V v,int side) => (side&3)==0 ? v.X : v.Y;
    static V At(Seam s,float u) => V.Lerp(s.A,s.B,(u-Axis(s.A,s.Side))/(Axis(s.B,s.Side)-Axis(s.A,s.Side)));
    void Mesh(byte[] b) {
        var seams=new Dictionary<(int,int,int),List<Seam>>();
        for(int t=0;t+116<b.Length;t++) {
            if(b[t]!='V' || I(b,t)!=0x444e4156 || I(b,t+4)!=7 || F(b,t+64)!=36) continue;
            int polygons=I(b,t+24),vertices=I(b,t+28), count=I(b,t+56);
            if(vertices<3 || vertices>65535 || polygons<count || count<1 || polygons>65535) throw new InvalidDataException("寻路网格数据异常。");
            int p=t+116,start=Ground.Count;
            if(p+12L*vertices+32L*polygons>b.Length)throw new InvalidDataException("寻路网格数据不完整。");
            V Vertex(int k) {
                if(k>=vertices)throw new InvalidDataException("寻路网格顶点索引越界。");
                int v=p+12*k;
                return Project(-F(b,v),-F(b,v+8),F(b,v+4));
            }
            var cell=(I(b,t+12),I(b,t+8));
            // Recast tile Y increases opposite to screen X.
            var block=(-cell.Item1-1,cell.Item2);
            if(!Blocks.TryGetValue(block,out var list)) Blocks[block]=list=new List<int>();
            for(int i=0;i<count;i++) {
                int q=p+12*vertices+32*i, n=b[q+30];
                if(n<3 || n>6) throw new InvalidDataException("未知的寻路面格式。");
                var f=new Face {Corners=new V[n]};
                list.Add(Ground.Count);Ground.Add(f);
                for(int a=0;a<n;a++) {
                    V pt=Vertex(BitConverter.ToUInt16(b,q+4+a*2));
                    f.Corners[a]=pt;f.Center+=pt;
                }
                f.Center/=n;
                for(int a=0;a<n;a++){
                    int next=BitConverter.ToUInt16(b,q+16+a*2);
                    V u=f.Corners[a],v=f.Corners[(a+1)%n];
                    if(next==0){f.Border|=1<<a; continue;}
                    if(next<32768){
                        if(next-1<i) Connect(start+i,start+next-1,(u+v)/2);
                        continue;
                    }
                    int side=next&7;
                    if(Axis(u,side)>Axis(v,side)) (u,v)=(v,u);
                    var key=(side&3,(int)Math.Round(Axis(u,side^2)),(int)Math.Floor((Axis(u,side)+Axis(v,side))/20));
                    if(!seams.TryGetValue(key,out var s)) seams[key]=s=new List<Seam>();
                    s.Add(new Seam {Index=start+i,Side=side,A=u,B=v});
                }
            }
            t=p+12*vertices+32*polygons-1;
        }
        // Only join overlapping doorways at matching heights. Jump links are deliberately excluded.
        foreach(var bucket in seams.Values) foreach(var a in bucket) {
            if(a.Side>=4) continue;
            foreach(var b2 in bucket) {
                if(b2.Side!=a.Side+4) continue;
                float l=Math.Max(Axis(a.A,a.Side),Axis(b2.A,a.Side)), r=Math.Min(Axis(a.B,a.Side),Axis(b2.B,a.Side));
                if(r-l<.01 || Math.Abs(At(a,l).Z-At(b2,l).Z)>.60 || Math.Abs(At(a,r).Z-At(b2,r).Z)>.60) continue;
                Connect(a.Index,b2.Index,At(a,(l+r)/2));
            }
        }
    }

    public IEnumerable<Face> MetalTops=>Metal.Values.SelectMany(group=>group);
    public IEnumerable<Face> NearMetal(float x,float y,float halfWidth,float halfHeight) {
        if(halfWidth>380 && halfHeight>380)return MetalTops;
        return MetalCells(x,y,halfWidth,halfHeight);
    }
    IEnumerable<Face> MetalCells(float x,float y,float halfWidth,float halfHeight) {
        const int size=MetalCell;
        for(int i=(int)Math.Floor((x-halfWidth)/size)-1;i<=Math.Floor((x+halfWidth)/size)+1;i++)
        for(int j=(int)Math.Floor((y-halfHeight)/size)-1;j<=Math.Floor((y+halfHeight)/size)+1;j++)
            if(Metal.TryGetValue((i,j),out var list))foreach(var face in list)yield return face;
    }

    public IEnumerable<int> Near(float x,float y,float halfWidth,float halfHeight) {
        if(halfWidth>380 && halfHeight>380) {
            for(int i=0;i<Ground.Count;i++)yield return i;
            yield break;
        }
        for(int i=(int)Math.Floor((x-halfWidth)/10); i<=Math.Floor((x+halfWidth)/10);i++)
        for(int j=(int)Math.Floor((y-halfHeight)/10); j<=Math.Floor((y+halfHeight)/10);j++)
            if(Blocks.TryGetValue((i,j),out var list)) foreach(int k in list) yield return k;
    }
}
}
