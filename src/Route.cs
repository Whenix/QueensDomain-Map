using System;
using System.Collections.Generic;
using System.Numerics;

namespace QueensMap {
using V=Vector3;
class Route {
    public readonly World World;
    public List<V> Path=new List<V>();
    public V? Goal;
    public string Status="";
    int previous=-1;
    public Route(World world){World=world;}
    static float Distance2(V p,V a,V b) {
        V v=b-a,d=p-a;
        float t=Math.Max(0,Math.Min(1,(v.X*d.X+v.Y*d.Y)/Math.Max(.0001f,v.X*v.X+v.Y*v.Y)));
        return (d-t*v).LengthSquared();
    }
    public int Nearest(V p,float xy=4,float z=3) {
        int nearest=-1;
        float best=float.MaxValue;
        foreach(int i in World.Near(p.X,p.Y,xy,xy)) {
            var f=World.Ground[i];float dz=Math.Abs(f.Center.Z-p.Z);
            if (dz>z+3)continue;
            bool left=false,right=false;
            float d=float.MaxValue;
            var a=f.Corners[f.Corners.Length-1];
            foreach(var b in f.Corners) {
                float cross=(p.X-a.X)*(b.Y-a.Y)-(p.Y-a.Y)*(b.X-a.X);
                if(cross>0)left=true;else if(cross<0)right=true;
                d=Math.Min(d,Distance2(p,a,b));a=b;
            }
            if(!(left && right)) d=Math.Min(d,dz*dz);
            if(d>xy*xy+z*z || dz>z+1)continue;
            d+=dz*dz*.15f;
            if(d<best) {best=d;nearest=i;}
        }
        return nearest;
    }
    public V Snap(V p,float band) {
        int closest=-1; float best=float.MaxValue;
        foreach(int i in World.Near(p.X,p.Y,4,4)) {
            var c=World.Ground[i].Center;
            float dz=Math.Abs(p.Z-c.Z);
            if(dz>band)continue;
            float score=(p.X-c.X)*(p.X-c.X)+(p.Y-c.Y)*(p.Y-c.Y)+dz*.25f;
            if(score<best) {best=score;closest=i;}
        }
        return closest>=0 && best<80?World.Ground[closest].Center:p;
    }
    public void Set(V? goal) {Goal=goal;Path.Clear();previous=-1;Status="";}
    public void Update(V from) {
        if(!Goal.HasValue)return;
        var to=Goal.Value;
        int start=Nearest(from),end=Nearest(to);
        if(start==previous && Path.Count>0){Path[0]=from;return;}
        if(start==previous && Status!="")return;
        previous=start;Path.Clear();
        Status="网格未连通，留意门、跳台或升降机";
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
                float length=0;for(int k=1;k<Path.Count;k++)length+=V.Distance(Path[k-1],Path[k]);
                Status=$"参考路线约 {length:F0} 米 · 门锁和机关以游戏为准";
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
