using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;

namespace QueensMap {
using V=Vector3;
class Route {
    public readonly World World;
    public List<V> Path=new List<V>();
    readonly List<int> pathFaces=new List<int>();
    public V? Goal {get;private set;}
    public string Status="";
    int previous=-1,end;
    V? lastFrom;
    V? lastWaterPoint;
    float lastWaterLevel;
    V? floorAnchor;
    (int low,int high) floorRange;
    float remaining;
    public Dekanima Terrain {get;private set;}
    Dekanima.Patch patch;
    Task<Dekanima.Patch> pending;
    public bool TerrainReady=>pending!=null && pending.IsCompleted;
    public Route(World world){World=world;}
    public bool SetTerrain(bool active) {
        var terrain=active?World.Dekanima:null;
        if(Terrain==terrain)return false;
        Terrain=terrain;lastWaterPoint=floorAnchor=null;
        Set(Goal);
        return true;
    }
    // Both cameras query the same terrain at the player's feet.
    public float WaterBelow(V point) {
        if(lastWaterPoint==point)return lastWaterLevel;
        lastWaterLevel=World.Water.Below(point,this);
        lastWaterPoint=point;
        return lastWaterLevel;
    }
    // Share one neighbourhood search across the map and mini. Keep the open
    // coast's horizon instead of imposing a local cut on high viewpoints.
    public (int low,int high)? UndergroundRange(V feet) {
        if(World.Water.Ceiling(feet.Z)==float.MaxValue)return null;
        if(!floorAnchor.HasValue || V.DistanceSquared(floorAnchor.Value,feet)>=1 ||
           Math.Abs(feet.Z-floorAnchor.Value.Z)>.5f) {
            floorRange=Floors.LocalRange(this,feet);
            floorAnchor=feet;
        }
        return floorRange;
    }
    public (float low,float high) AutoRange(V feet) {
        var local=UndergroundRange(feet);
        float low=WaterBelow(feet),high=World.Water.Ceiling(feet.Z);
        return local.HasValue?(Math.Max(low,local.Value.low),Math.Min(high,local.Value.high)):(low,high);
    }
    static float Distance2(V p,V a,V b) {
        V v=b-a,d=p-a;
        float t=Math.Max(0,Math.Min(1,(v.X*d.X+v.Y*d.Y)/Math.Max(.0001f,v.X*v.X+v.Y*v.Y)));
        return (d-t*v).LengthSquared();
    }
    public int Nearest(V p,float xy=4,float z=3) {
        int nearest=-1;
        float best=float.MaxValue,limit=xy*xy+z*z,range=(float)Math.Sqrt(limit);
        foreach(int i in World.Near(p.X,p.Y,range,range)) {
            var f=World.Ground[i];float dz=Math.Abs(f.Center.Z-p.Z);
            float penalty=dz*dz*.15f;
            if(dz>z+1 || penalty>=best)continue;
            bool left=false,right=false;
            float d=float.MaxValue;
            var a=f.Corners[f.Corners.Length-1];
            foreach(var b in f.Corners) {
                float cross=(p.X-a.X)*(b.Y-a.Y)-(p.Y-a.Y)*(b.X-a.X);
                if(cross>0)left=true;else if(cross<0)right=true;
                d=Math.Min(d,Distance2(p,a,b));a=b;
            }
            if(!(left && right)) d=Math.Min(d,dz*dz);
            if(d>limit)continue;
            d+=penalty;
            if(d<best) {best=d;nearest=i;}
        }
        return nearest;
    }
    // Pick the surface painted on top at this XY, even at the bottom of a deep shaft.
    public Face SurfaceAt(V p,bool only,float low=float.MinValue,float high=float.MaxValue) {
        Face selected=null;
        int best=int.MaxValue;
        void Consider(Face face) {
            if(face.Center.Z<low || face.Center.Z>high)return;
            int depth=TerrainInk.Depth(face.Center.Z-p.Z,only);
            if(depth>best)return;
            bool left=false,right=false;
            var a=face.Corners[face.Corners.Length-1];
            foreach(var b in face.Corners) {
                float cross=(p.X-a.X)*(b.Y-a.Y)-(p.Y-a.Y)*(b.X-a.X);
                if(cross>0)left=true;else if(cross<0)right=true;
                if(left && right)break;
                a=b;
            }
            if(left && right)return;
            selected=face;best=depth;
        }
        foreach(var face in World.NearMetal(p.X,p.Y,0,0))Consider(face);
        foreach(int i in World.Near(p.X,p.Y,0,0))Consider(World.Ground[i]);
        var platforms=Terrain?.At(p);
        if(platforms!=null)foreach(var face in platforms)Consider(face);
        return selected;
    }
    public V Snap(V p,bool only,float low=float.MinValue,float high=float.MaxValue) {
        var visible=SurfaceAt(p,only,low,high);
        if(visible!=null)return new V(p.X,p.Y,visible is Dekanima.Platform?WaterMap.HeightAt(visible,p):visible.Center.Z);
        float best=80,range=(float)Math.Sqrt(best);
        V closest=p;
        foreach(int i in World.Near(p.X,p.Y,range,range)) {
            var c=World.Ground[i].Center;
            if(c.Z<low || c.Z>high)continue;
            float score=(p.X-c.X)*(p.X-c.X)+(p.Y-c.Y)*(p.Y-c.Y)+Math.Min(4,Math.Abs(p.Z-c.Z)*.25f);
            if(score<best) {best=score;closest=c;}
        }
        var top=SurfaceAt(new V(closest.X,closest.Y,p.Z),only,low,high);
        return top==null?closest:new V(closest.X,closest.Y,top.Center.Z);
    }
    public void Set(V? goal) {
        Goal=goal;Path.Clear();pathFaces.Clear();previous=-1;lastFrom=null;Status="";
        patch=null;
        pending=goal.HasValue?Terrain?.Navigation.Value:null;
        end=goal.HasValue?Nearest(goal.Value):-1;
    }
    void MoveStart(V from,bool changed=false) {
        if(changed) {
            remaining=0;
            for(int k=2;k<Path.Count;k++)remaining+=V.Distance(Path[k-1],Path[k]);
        }
        Path[0]=from;
        Status=$"路线约 {V.Distance(from,Path[1])+remaining:F0} 米";
    }
    public void Update(V from) {
        if(!Goal.HasValue || lastFrom==from)return;
        var to=Goal.Value;
        if(pending!=null) {
            if(!pending.IsCompleted){Status="正在计算新地形的通路";return;}
            if(pending.Status!=TaskStatus.RanToCompletion){Status="新地形无法读取";pending=null;end=-1;return;}
            patch=pending.Result;pending=null;
            end=patch.Nearest(to,end);
        }
        lastFrom=from;
        int start=Nearest(from);
        if(patch!=null)start=patch.Nearest(from-.9f*V.UnitZ,start);
        if(start==previous && Path.Count>0){MoveStart(from);return;}
        if(start==previous && Status!="")return;
        previous=start;
        // The suffix of a shortest path is still shortest on the same terrain.
        int advance=pathFaces.IndexOf(start);
        if(advance>0) {
            pathFaces.RemoveRange(0,advance);
            Path.RemoveRange(0,advance);
            MoveStart(from,true);return;
        }
        Path.Clear();pathFaces.Clear();
        Status="未找到连通路线";
        if(start<0 || end<0 || (patch!=null && patch.Separated(start,end)))return;
        var graph=patch?.Faces??World.Ground;
        var target=graph[end].Center;
        var frontier=new SortedSet<(float priority,int node,float cost)>();
        var visits=new Dictionary<int,(float cost,int parent,V mid)>{{start,(0,-1,V.Zero)}};
        frontier.Add((0,start,0));
        while(frontier.Count>0) {
            var entry=frontier.Min;frontier.Remove(entry);int i=entry.node;
            if(entry.cost>visits[i].cost)continue;
            if(i==end) {
                Path.Add(to);pathFaces.Add(i);
                while(i!=start) {var edge=visits[i];Path.Add(edge.mid);i=edge.parent;pathFaces.Add(i);}
                pathFaces.Reverse();
                Path.Add(from);Path.Reverse();
                MoveStart(from,true);
                return;
            }
            var f=graph[i];
            foreach(var edge in f.Next) {
                V next=graph[edge.index].Center;
                float price=entry.cost+V.Distance(f.Center,edge.through)+V.Distance(edge.through,next);
                if(visits.TryGetValue(edge.index,out var known) && known.cost<=price)continue;
                visits[edge.index]=(price,i,edge.through);
                frontier.Add((price+V.Distance(next,target),edge.index,price));
            }
        }
    }
}
}
