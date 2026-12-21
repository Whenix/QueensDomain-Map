using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;

namespace QueensMap {
using V=Vector3;
using Candidate=(float priority,int node,float cost);
using Visit=(float cost,int parent,Vector3 mid,bool seen);
using FaceBounds=(int index,Vector3 low,Vector3 high);
class Route {
    public readonly World World;
    public List<V> Path=new List<V>();
    readonly List<int> pathFaces=new List<int>();
    public V? Goal {get;private set;}
    public V? PartialStart {get;private set;}
    public string Status="";
    int end;
    Visit[] visits=Array.Empty<Visit>();
    readonly List<int> reached=new List<int>();
    Candidate[] frontier=new Candidate[64];
    bool exhausted;
    readonly List<FaceBounds> bounds=new List<FaceBounds>(),nearby=new List<FaceBounds>();
    V anchor;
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
        Goal=goal;Path.Clear();pathFaces.Clear();lastFrom=null;Status="";
        PartialStart=null;exhausted=false;bounds.Clear();nearby.Clear();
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
            if(!exhausted)Search(graph,start,from);
            if(start<0 || !visits[start].seen) {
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
    void Search(IReadOnlyList<Face> graph,int start,V from) {
        // Keep the min-heap between clicks. .NET Framework has no PriorityQueue.
        int count=0;
        static bool Before(Candidate a,Candidate b)=>a.priority!=b.priority?a.priority<b.priority:
            a.node!=b.node?a.node<b.node:a.cost<b.cost;
        void Push(Candidate item) {
            if(count==frontier.Length)Array.Resize(ref frontier,2*count);
            int i=count++;
            while(i>0) {
                int parent=(i-1)/2;
                if(!Before(item,frontier[parent]))break;
                frontier[i]=frontier[parent];i=parent;
            }
            frontier[i]=item;
        }
        Candidate Pop() {
            var first=frontier[0];
            var last=frontier[--count];
            int i=0;
            while(2*i+1<count) {
                int child=2*i+1;
                if(child+1<count && Before(frontier[child+1],frontier[child]))child++;
                if(!Before(frontier[child],last))break;
                frontier[i]=frontier[child];i=child;
            }
            frontier[i]=last;
            return first;
        }
        // Navigation portals are bidirectional. Search from the goal so a gap keeps the useful side.
        var target=start>=0?graph[start].Center:from;
        if(visits.Length<graph.Count)visits=new Visit[graph.Count];
        else foreach(int i in reached)visits[i].seen=false;
        reached.Clear();
        reached.Add(end);visits[end]=(0,-1,V.Zero,true);
        Push((0,end,0));
        while(count>0) {
            var entry=Pop();int i=entry.node;
            if(entry.cost>visits[i].cost)continue;
            if(i==start)return;
            var f=graph[i];
            foreach(var edge in f.Next) {
                V next=graph[edge.index].Center;
                float price=entry.cost+V.Distance(f.Center,edge.through)+V.Distance(edge.through,next);
                ref var known=ref visits[edge.index];
                if(known.seen && known.cost<=price)continue;
                if(!known.seen)reached.Add(edge.index);
                known=(price,i,edge.through,true);
                Push((price+V.Distance(next,target),edge.index,price));
            }
        }
        // Only an exhausted search has a complete shortest-path tree for this goal.
        exhausted=true;
    }
    (int index,V point) ClosestStart(IReadOnlyList<Face> graph,V from) {
        const float radius=4;
        // Cache bounds once per goal. Only project onto faces that can improve the current best.
        if(bounds.Count==0)foreach(int i in reached) {
            var face=graph[i];
            V low=face.Center,high=low;
            if(face.Corners!=null)foreach(var p in face.Corners){low=V.Min(low,p);high=V.Max(high,p);}
            bounds.Add((i,low,high));
        }
        int best=pathFaces.Count>0?pathFaces[0]:end;
        V point=graph[best].Center;
        float distance=V.DistanceSquared(point,from);
        // The previous start face gives an upper bound. Over r metres the winner and
        // a competitor can each change distance by at most r. Skip this on first click.
        if(pathFaces.Count>0 && (nearby.Count==0 || V.DistanceSquared(anchor,from)>radius*radius)) {
            float limit=(float)Math.Sqrt(distance)+2*radius;
            nearby.Clear();anchor=from;
            foreach(var box in bounds)
                if(V.DistanceSquared(from,V.Max(box.low,V.Min(box.high,from)))<=limit*limit)nearby.Add(box);
        }
        foreach(var (i,low,high) in nearby.Count==0?bounds:nearby) {
            if(V.DistanceSquared(from,V.Max(low,V.Min(high,from)))>distance)continue;
            var face=graph[i];
            var p=face.Corners==null?face.Center:ClosestPoint(face,from);
            float d=V.DistanceSquared(p,from);
            if(d<distance || (d==distance && i!=best && Length(i,p)<Length(best,point))) {
                best=i;point=p;distance=d;
            }
        }
        return (best,point);
    }
    // Adjacent faces can share the closest corner but offer different routes to the goal.
    float Length(int i,V p) {
        float length=0;
        while(i!=end) {
            var step=visits[i];
            length+=V.Distance(p,step.mid);
            p=step.mid;i=step.parent;
        }
        return length+V.Distance(p,Goal.Value);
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
