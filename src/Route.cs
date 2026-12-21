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
    public V? PartialStart {get;private set;}
    public string Status="";
    int end;
    Dictionary<int,(float cost,int parent,V mid)> reachable;
    readonly List<(int index,V low,V high)> bounds=new List<(int,V,V)>();
    V? lastFrom;
    V? lastWaterPoint;
    float lastWaterLevel;
    float remaining;
    public Dekanima Terrain {get;private set;}
    Dekanima.Patch patch;
    Task<Dekanima.Patch> pending;
    public bool TerrainReady=>pending!=null && pending.IsCompleted;
    public Route(World world){World=world;}
    public bool SetTerrain(bool active) {
        var terrain=active?World.Dekanima:null;
        if(Terrain==terrain)return false;
        Terrain=terrain;lastWaterPoint=null;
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
        Goal=goal;Path.Clear();pathFaces.Clear();lastFrom=null;Status="";
        PartialStart=null;reachable=null;bounds.Clear();
        patch=null;
        pending=goal.HasValue?Terrain?.Navigation.Value:null;
        end=goal.HasValue?Nearest(goal.Value):-1;
    }
    public void Update(V from) {
        if(!Goal.HasValue || lastFrom==from)return;
        var to=Goal.Value;
        if(pending!=null) {
            if(!pending.IsCompleted){Status="正在计算新地形的通路";return;}
            if(pending.Status==TaskStatus.RanToCompletion)patch=pending.Result;
            pending=null;
            end=patch?.Nearest(to,end)??-1;
        }
        lastFrom=from;
        if(end<0) {
            Status=Terrain!=null && patch==null?"新地形无法读取":"目标附近没有可用路面";
            return;
        }
        int start=Nearest(from);
        if(patch!=null)start=patch.Nearest(from-.9f*V.UnitZ,start);
        PartialStart=null;
        int advance=pathFaces.IndexOf(start);
        if(advance<0) {
            var graph=patch?.Faces??World.Ground;
            var visits=reachable??Search(graph,start,from);
            if(!visits.ContainsKey(start)) {
                // An exhausted reverse search gives the entire goal-side shortest-path tree.
                reachable=visits;
                (start,var point)=ClosestStart(graph,from);
                PartialStart=point;
                advance=pathFaces.IndexOf(start);
            }
            if(advance<0) {
                Path.Clear();pathFaces.Clear();
                Path.Add(PartialStart??from);pathFaces.Add(start);
                while(start!=end) {
                    var edge=visits[start];
                    Path.Add(edge.mid);start=edge.parent;pathFaces.Add(start);
                }
                Path.Add(to);
            }
        }
        // The suffix of a shortest path is still shortest on the same terrain.
        if(advance>0) {
            pathFaces.RemoveRange(0,advance);
            Path.RemoveRange(0,advance);
        }
        if(advance!=0) {
            remaining=0;
            for(int k=2;k<Path.Count;k++)remaining+=V.Distance(Path[k-1],Path[k]);
        }
        Path[0]=PartialStart??from;
        float length=V.Distance(Path[0],Path[1])+remaining;
        Status=PartialStart.HasValue
            ?$"未连通 · 到起点的直线距离 {V.Distance(from,Path[0]):F0} 米 · 沿金线约 {length:F0} 米"
            :$"路线约 {length:F0} 米";
    }
    Dictionary<int,(float cost,int parent,V mid)> Search(IReadOnlyList<Face> graph,int start,V from) {
        // Navigation portals are bidirectional. Search from the goal so a gap keeps the useful side.
        var target=start>=0?graph[start].Center:from;
        var frontier=new SortedSet<(float priority,int node,float cost)>();
        var visits=new Dictionary<int,(float cost,int parent,V mid)>{{end,(0,-1,V.Zero)}};
        frontier.Add((0,end,0));
        while(frontier.Count>0) {
            var entry=frontier.Min;frontier.Remove(entry);int i=entry.node;
            if(entry.cost>visits[i].cost)continue;
            if(i==start)break;
            var f=graph[i];
            foreach(var edge in f.Next) {
                V next=graph[edge.index].Center;
                float price=entry.cost+V.Distance(f.Center,edge.through)+V.Distance(edge.through,next);
                if(visits.TryGetValue(edge.index,out var known) && known.cost<=price)continue;
                visits[edge.index]=(price,i,edge.through);
                frontier.Add((price+V.Distance(next,target),edge.index,price));
            }
        }
        return visits;
    }
    (int index,V point) ClosestStart(IReadOnlyList<Face> graph,V from) {
        // Cache bounds once per goal. Only project onto faces that can improve the current best.
        if(bounds.Count==0)foreach(int i in reachable.Keys) {
            var face=graph[i];
            V low=face.Center,high=low;
            if(face.Corners!=null)foreach(var p in face.Corners){low=V.Min(low,p);high=V.Max(high,p);}
            bounds.Add((i,low,high));
        }
        int best=end;
        V point=graph[end].Center;
        float distance=V.DistanceSquared(point,from);
        foreach(var (i,low,high) in bounds) {
            var nearest=V.Max(low,V.Min(high,from));
            if(V.DistanceSquared(nearest,from)>=distance)continue;
            var face=graph[i];
            var p=face.Corners==null?face.Center:ClosestPoint(face,from);
            float d=V.DistanceSquared(p,from);
            if(d<distance){best=i;point=p;distance=d;}
        }
        return (best,point);
    }
    static V ClosestPoint(Face face,V p) {
        V c=face.Center,closest=c;
        float best=V.DistanceSquared(p,c);
        void Check(V q) {
            float d=V.DistanceSquared(p,q);
            if(d<best){best=d;closest=q;}
        }
        void Edge(V a,V b) {
            V v=b-a;
            float t=V.Dot(p-a,v)/Math.Max(.000001f,v.LengthSquared());
            Check(a+Math.Max(0,Math.Min(1,t))*v);
        }
        // Use the same triangle fan as WaterMap.HeightAt, including sloped floors.
        V a=face.Corners[face.Corners.Length-1];
        foreach(var b in face.Corners) {
            Edge(a,b);Edge(a,c);
            V normal=V.Cross(b-a,c-a);
            float n=normal.LengthSquared();
            if(n>0) {
                V q=p-normal*(V.Dot(p-a,normal)/n);
                if(WaterMap.Height(q,a,b,c)!=float.MinValue)Check(q);
            }
            a=b;
        }
        return closest;
    }
}
}
