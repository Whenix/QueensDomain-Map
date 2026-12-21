using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using static QueensMap.World;

namespace QueensMap {
using V=Vector3;
sealed partial class WorldLoader {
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
                var point=Project(-F(b,v),-F(b,v+8),F(b,v+4));
                if(!(point.LengthSquared()<16000000))throw new InvalidDataException("寻路网格顶点坐标异常。");
                return point;
            }
            var cell=(I(b,t+12),I(b,t+8));
            // Recast tile Y increases opposite to screen X.
            var block=(-cell.Item1-1,cell.Item2);
            if(!Blocks.TryGetValue(block,out var list)) Blocks[block]=list=new List<int>();
            for(int i=0;i<count;i++) {
                int q=p+12*vertices+32*i, n=b[q+30];
                if(n<3 || n>6) throw new InvalidDataException("未知的寻路面格式。");
                var f=new Face {Corners=new V[n],Next=new List<(int,V)>(3)};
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
        MarkPassageCandidates();
    }

    // Classify whole connected floors so the edge of the loaded mesh can't become an entrance.
    void MarkPassageCandidates() {
        var seen=new bool[Ground.Count];
        var group=new List<int>();
        // Two sweeps estimate the horizontal span, including diagonally running corridors.
        Vector2 Farthest(Vector2 origin) {
            var far=origin;
            float best=0;
            foreach(int i in group)foreach(var v in Ground[i].Corners) {
                var p=new Vector2(v.X,v.Y);
                float d=Vector2.DistanceSquared(origin,p);
                if(d>best){best=d;far=p;}
            }
            return far;
        }
        for(int start=0;start<Ground.Count;start++) {
            if(seen[start] || Ground[start].Next.Count==0)continue;
            group.Clear();group.Add(start);seen[start]=true;
            var center=Ground[start].Center;
            float low=center.Z,high=low,area=0;
            for(int j=0;j<group.Count;j++) {
                var f=Ground[group[j]];
                foreach(var e in f.Next)if(!seen[e.index]){seen[e.index]=true;group.Add(e.index);}
                var v=f.Corners;
                foreach(var p in v){low=Math.Min(low,p.Z);high=Math.Max(high,p.Z);}
                for(int k=2;k<v.Length;k++)area+=Math.Abs(V.Cross(v[k-1]-v[0],v[k]-v[0]).Z)*.5f;
            }
            // Stairs and long routes can be roofed end to end. On shorter level floors,
            // distinguish narrow corridors from isolated halls and ring platforms by area.
            var end=Farthest(new Vector2(center.X,center.Y));
            float span2=Vector2.DistanceSquared(end,Farthest(end));
            if(high-low>Floors.SameFloor || span2>=72*72 || (span2>=12*12 && area*4<span2))
                foreach(int i in group)Ground[i].PassageCandidate=!Floors.TowerStorey(Ground[i].Center);
        }
    }
}
}
