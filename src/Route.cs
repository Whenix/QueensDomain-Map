using System;
using System.Collections.Generic;
using System.Numerics;

namespace QueensMap {
using V=Vector3;
class Route {
    public readonly World World;
    public List<V> Path=new List<V>();
    public V? Goal {get;private set;}
    public string Status="";
    int previous=-1,end;
    V? lastFrom;
    float remaining;
    public Route(World world){World=world;}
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
            if(dz>z+1)continue;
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
            d+=dz*dz*.15f;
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
        return selected;
    }
    public V Snap(V p,bool only,float low=float.MinValue,float high=float.MaxValue) {
        var visible=SurfaceAt(p,only,low,high);
        if(visible!=null)return new V(p.X,p.Y,visible.Center.Z);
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
        Goal=goal;Path.Clear();previous=-1;lastFrom=null;Status="";
        end=goal.HasValue?Nearest(goal.Value):-1;
    }
    void MoveStart(V from) {
        Path[0]=from;
        Status=$"路线约 {V.Distance(from,Path[1])+remaining:F0} 米";
    }
    public void Update(V from) {
        if(!Goal.HasValue || lastFrom==from)return;
        lastFrom=from;
        var to=Goal.Value;
        int start=Nearest(from);
        if(start==previous && Path.Count>0){MoveStart(from);return;}
        if(start==previous && Status!="")return;
        previous=start;Path.Clear();
        Status="未找到连通路线";
        if(start<0 || end<0)return;
        var frontier=new SortedSet<(float cost,int node)>();
        var costs=new Dictionary<int,float>{{start,0}};
        var prev=new Dictionary<int,(int node,V mid)>();
        frontier.Add((0,start));
        while(frontier.Count>0) {
            var entry=frontier.Min;frontier.Remove(entry);int i=entry.node;
            if(i==end) {
                Path.Add(to);
                while(i!=start) { var edge=prev[i];Path.Add(edge.mid);i=edge.node; }
                Path.Add(from);Path.Reverse();
                remaining=0;for(int k=2;k<Path.Count;k++)remaining+=V.Distance(Path[k-1],Path[k]);
                MoveStart(from);
                return;
            }
            var f=World.Ground[i];
            foreach(var edge in f.Next) {
                V next=World.Ground[edge.index].Center;
                float price=costs[i]+V.Distance(f.Center,edge.through)+V.Distance(edge.through,next);
                if(costs.TryGetValue(edge.index,out float known) && known<=price)continue;
                costs[edge.index]=price;prev[edge.index]=(i,edge.through);
                frontier.Add((price+V.Distance(next,World.Ground[end].Center),edge.index));
            }
        }
    }
}
}
