using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Drawing;
using System.Numerics;
using System.Collections.Generic;

namespace QueensMap {
using V = Vector3;

enum Kind { Crystal, Gate, Passage, Lift, Npc, Chest, Secret, Pin, Item }
[Flags]
enum ItemGroup {
    None=0, Consumable=1, Weapon=2, Thrown=4, Accessory=8, Key=16, Treasure=32, Npc=64, Chest=128, Secret=256,
    Loose=Consumable|Weapon|Thrown|Accessory|Key|Treasure, Containers=Chest|Secret, All=Loose|Npc|Containers
}
class Landmark {
    public V Point;
    public Kind Kind;
    public ItemGroup Group;
    public bool RequiresDekanima;
    public string Id, Area, Name, Requires, Alternative, Ends;
    public string QuestId,Quest;
    public bool AfterQuest;
    public List<Landmark> Contents;
    public List<string> Activators;
    public bool IsLoot=>Kind==Kind.Chest || Kind==Kind.Secret || Kind==Kind.Item;
    public string Title=>string.IsNullOrEmpty(Area)?Name:Area+" · "+Name;
}
sealed class Npc : Landmark {
    // The dragon's only reward is MementoMirror. The game increments this on pickup.
    public const string MirrorReward="+ROSDragonRewardCount";
    public string Journal;
    public bool IsSpirit;
}
// The two doors share a crossing, but lead to different buildings.
sealed class Passage : Landmark {
    public Landmark From,To;
}
class Face {
    public V[] Corners;
    public V Center;
    public Surface Material;
    public Color[] CornerColors;
    public int Border;
    public bool PassageCandidate;
    // Only navigation faces have neighbours.
    public List<(int index,V through)> Next;
}

[Flags]
enum MapLimit { None=0, Materials=1, Translation=2, Items=4, Areas=8, Landmarks=16 }

sealed class World {
    public readonly IReadOnlyList<Face> Ground;
    public readonly IReadOnlyList<Landmark> Marks;
    public readonly ILookup<Kind,Landmark> MarksByKind;
    public readonly IReadOnlyList<Landmark> Crossings;
    public readonly IReadOnlyDictionary<string,Landmark> Locations;
    readonly Dictionary<(int,int),List<int>> blocks;
    readonly Dictionary<(int,int),List<Face>> metal;
    readonly Dictionary<(int,int),List<(V point,string area)>> areaSamples;
    public readonly MapLimit Limits;
    public readonly WaterMap Water;
    public readonly Dekanima Dekanima;
    public readonly CollisionIndex Collision;
    public readonly (V low,V high) Bounds;
    public float MaxFaceSpanY {get;private set;}
    // Consecutive faces only. Regrouping by spatial cell changes which equal-depth face wins.
    internal readonly List<(V min,V max,IReadOnlyList<Face> faces,int start,int end)> Batches=
        new List<(V,V,IReadOnlyList<Face>,int,int)>();
    public World(string path):this(WorldLoader.Open(path)) {}
    public World(WorldLoader data) {
        Ground=data.Ground.AsReadOnly();Marks=data.Marks.AsReadOnly();
        MarksByKind=Marks.ToLookup(m=>m.Kind);
        Crossings=MarksByKind[Kind.Passage].OfType<Passage>().Select(p=>p.From).Distinct().ToArray();
        Locations=new ReadOnlyDictionary<string,Landmark>(data.Locations);
        Water=data.Water;Collision=data.Collision;
        blocks=data.Blocks;metal=data.Metal;areaSamples=data.Areas;Limits=data.Limits;
        Bounds=Measure();
        if(data.DekanimaCollision.Count!=0)Dekanima=new Dekanima(Ground,data.DekanimaCollision);
    }
    // XY frames terrain and travel points. Depth includes sea level, platform centres and all marks.
    (V low,V high) Measure() {
        var low=new V(float.MaxValue,float.MaxValue,0);
        var high=new V(float.MinValue,float.MinValue,0);
        void Include(V p){low=V.Min(low,p);high=V.Max(high,p);}
        void Index(IReadOnlyList<Face> faces,bool platform) {
            for(int i=0;i<faces.Count;) {
                int start=i;
                var origin=faces[i].Center;
                var min=origin;var max=origin;
                do {
                    var face=faces[i++];
                    float top=face.Center.Y,bottom=top;
                    foreach(var p in face.Corners) {
                        // Visibility uses the XY footprint and the centre height of each face.
                        var projected=new V(p.X,p.Y,face.Center.Z);
                        Include(platform?projected:p);
                        min=V.Min(min,projected);max=V.Max(max,projected);
                        top=Math.Min(top,p.Y);bottom=Math.Max(bottom,p.Y);
                    }
                    MaxFaceSpanY=Math.Max(MaxFaceSpanY,bottom-top);
                } while(i<faces.Count && Math.Abs(faces[i].Center.Y-origin.Y)<10 && Math.Abs(faces[i].Center.X-origin.X)<10);
                Batches.Add((min,max,faces,start,i));
            }
        }
        foreach(var cell in metal.Values)Index(cell,true);
        Index(Ground,false);
        foreach(var spot in Locations.Values)Include(spot.Point);
        foreach(var mark in Marks) {
            low.Z=Math.Min(low.Z,mark.Point.Z);
            high.Z=Math.Max(high.Z,mark.Point.Z);
        }
        return (low,high);
    }
    internal static int AreaCell(float coordinate)=>(int)Math.Floor(coordinate/25);
    public static V Project(float x,float y,float z) => new V(y*.01f,-x*.01f,z*.01f);
    public static bool Valid(V v) => Math.Abs(v.X)<2000 && Math.Abs(v.Y)<2000 && Math.Abs(v.Z)<1000 && v.LengthSquared()>.01f;

    public string AreaAt(V p)=>AreaAt(p,out _);
    public string AreaAt(V p,out Landmark nearest) {
        nearest=null;
        string area=null;float best=float.MaxValue,closest=float.MaxValue;
        foreach(var m in Locations.Values) {
            float d=V.DistanceSquared(p,m.Point);
            if(d<closest){closest=d;nearest=m;}
            if(d<best && !string.IsNullOrEmpty(m.Area) && !m.Area.Contains("？")){best=d;area=m.Area;}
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
        float most=0;
        foreach(var vote in votes)
            if(vote.Value>most){area=vote.Key;most=vote.Value;}
        return area??"未知区域";
    }

    public IEnumerable<Face> MetalTops=>metal.Values.SelectMany(group=>group);
    public static bool FullScan(float halfWidth,float halfHeight)=>halfWidth>380 && halfHeight>380;
    public IEnumerable<Face> NearMetal(float x,float y,float halfWidth,float halfHeight) {
        if(FullScan(halfWidth,halfHeight))return MetalTops;
        return MetalCells(x,y,halfWidth,halfHeight);
    }
    IEnumerable<Face> MetalCells(float x,float y,float halfWidth,float halfHeight) {
        const int size=WorldLoader.MetalCell;
        for(int i=(int)Math.Floor((x-halfWidth)/size)-1;i<=Math.Floor((x+halfWidth)/size)+1;i++)
        for(int j=(int)Math.Floor((y-halfHeight)/size)-1;j<=Math.Floor((y+halfHeight)/size)+1;j++)
            if(metal.TryGetValue((i,j),out var list))foreach(var face in list)yield return face;
    }

    internal static (int left,int right,int top,int bottom) Cells(float x,float y,float halfWidth,float halfHeight)=>
        ((int)Math.Floor((x-halfWidth)/10),(int)Math.Floor((x+halfWidth)/10),
         (int)Math.Floor((y-halfHeight)/10),(int)Math.Floor((y+halfHeight)/10));
    public IEnumerable<int> Near(float x,float y,float halfWidth,float halfHeight) {
        if(FullScan(halfWidth,halfHeight)) {
            for(int i=0;i<Ground.Count;i++)yield return i;
            yield break;
        }
        var cells=Cells(x,y,halfWidth,halfHeight);
        for(int i=cells.left;i<=cells.right;i++)
        for(int j=cells.top;j<=cells.bottom;j++)
            if(blocks.TryGetValue((i,j),out var list)) foreach(int k in list) yield return k;
    }
}
}
