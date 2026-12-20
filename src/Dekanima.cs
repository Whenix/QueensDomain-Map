using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using V=System.Numerics.Vector3;

namespace QueensMap {

// 760_Dekanima is streamed after the egg event. Its collision isn't baked into Recast.
sealed class Dekanima {
    public sealed class Platform : Face {}
    public readonly List<Face> Tops=new List<Face>();
    public readonly IReadOnlyList<(V a,V b,V c)> Collision;
    public readonly Lazy<Task<Patch>> Navigation;
    readonly Dictionary<(int,int),List<Face>> tiles=new Dictionary<(int,int),List<Face>>();
    static int Tile(float v)=>(int)Math.Floor(v/10);
    public List<Face> At(V p)=>tiles.TryGetValue((Tile(p.X),Tile(p.Y)),out var faces)?faces:null;
    readonly V min,max;
    internal static bool FitsGrid(List<(V a,V b,V c)> triangles) {
        long samples=0;
        foreach(var (a,b,c) in triangles) {
            var size=V.Max(a,V.Max(b,c))-V.Min(a,V.Min(b,c));
            samples+=((long)(size.X/Patch.Cell)+4)*((long)(size.Y/Patch.Cell)+4);
            if(samples>2000000)return false;
        }
        return true;
    }
    public bool Intersects(V p,float w,float h)=>p.X+w>=min.X && p.X-w<=max.X && p.Y+h>=min.Y && p.Y-h<=max.Y;
    public Dekanima(IReadOnlyList<Face> ground,List<(V a,V b,V c)> collision) {
        Collision=collision;
        min=new V(float.MaxValue);max=new V(float.MinValue);
        foreach(var (a,b,c) in collision) {
            min=V.Min(min,V.Min(a,V.Min(b,c)));
            max=V.Max(max,V.Max(a,V.Max(b,c)));
            var normal=V.Cross(b-a,c-a);
            if(normal.Z<=0 || 2*normal.Z*normal.Z<normal.LengthSquared())continue;
            var face=new Platform{Center=(a+b+c)/3,Corners=new[]{a,b,c},Material=Surface.Stone};
            Tops.Add(face);
            var lo=V.Min(a,V.Min(b,c));var hi=V.Max(a,V.Max(b,c));
            for(int x=Tile(lo.X);x<=Tile(hi.X);x++)for(int y=Tile(lo.Y);y<=Tile(hi.Y);y++) {
                if(!tiles.TryGetValue((x,y),out var list))tiles[(x,y)]=list=new List<Face>();
                list.Add(face);
            }
        }
        Navigation=new Lazy<Task<Patch>>(()=>Task.Run(()=>new Patch(this,ground,collision)));
    }

    // Replace only polygons touched by the new geometry. Keep separate spans for stacked floors.
    internal sealed class Patch {
        // Recast's player agent has a 36 cm radius, 180 cm height and 45 cm step.
        public const float Cell=.5f;
        const float Radius=.36f, Height=1.8f, Step=.45f;
        public readonly List<Face> Faces;
        readonly Dictionary<(int,int),List<int>> nodes=new Dictionary<(int,int),List<int>>();
        readonly int[] component;
        public bool Separated(int a,int b)=>component[a]!=component[b];
        static int Grid(float v)=>(int)Math.Round(v/Cell);
        sealed class Column {
            public readonly List<(float low,float high)> Spans=new List<(float,float)>();
            public bool Blocked(float z) {
                foreach(var span in Spans)if(span.high>z+Step && span.low<z+Height)return true;
                return false;
            }
        }

        // Clip a triangle to the player's footprint. A vertical wall has no top-down area.
        static int Clip(V[] src,int count,V[] dst,V axis,float bound) {
            if(count==0)return 0;
            int n=0;
            var a=src[count-1];float da=V.Dot(a,axis)-bound;
            for(int i=0;i<count;i++) {
                var b=src[i];float db=V.Dot(b,axis)-bound;
                if(da*db<0)dst[n++]=V.Lerp(a,b,da/(da-db));
                if(db<=0)dst[n++]=b;
                a=b;da=db;
            }
            return n;
        }
        static void Samples(V a,V b,V c,Action<int,int,float> visit) {
            var lo=V.Min(a,V.Min(b,c));var hi=V.Max(a,V.Max(b,c));
            for(int x=Grid(lo.X);x<=Grid(hi.X);x++)for(int y=Grid(lo.Y);y<=Grid(hi.Y);y++) {
                float z=WaterMap.Height(new V(x*Cell,y*Cell,0),a,b,c);
                if(z!=float.MinValue)visit(x,y,z);
            }
        }
        static Dictionary<(int,int),Column> Obstacles(List<(V a,V b,V c)> collision) {
            var columns=new Dictionary<(int,int),Column>();
            var u=new V[8];var v=new V[8];
            foreach(var (a,b,c) in collision) {
                var lo=V.Min(a,V.Min(b,c));var hi=V.Max(a,V.Max(b,c));
                for(int x=Grid(lo.X-Radius);x<=Grid(hi.X+Radius);x++)
                for(int y=Grid(lo.Y-Radius);y<=Grid(hi.Y+Radius);y++) {
                    u[0]=a;u[1]=b;u[2]=c;
                    int n=Clip(u,3,v,V.UnitX,x*Cell+Radius);
                    n=Clip(v,n,u,-V.UnitX,Radius-x*Cell);
                    n=Clip(u,n,v,V.UnitY,y*Cell+Radius);
                    n=Clip(v,n,u,-V.UnitY,Radius-y*Cell);
                    if(n==0)continue;
                    float low=u[0].Z,high=low;
                    for(int k=1;k<n;k++){low=Math.Min(low,u[k].Z);high=Math.Max(high,u[k].Z);}
                    if(!columns.TryGetValue((x,y),out var col))columns[(x,y)]=col=new Column();
                    col.Spans.Add((low,high));
                }
            }
            return columns;
        }
        static bool Linked(Face face,int to) {
            foreach(var e in face.Next)if(e.index==to)return true;
            return false;
        }
        bool ClearCorner(int i,int j) {
            V a=Faces[i].Center,b=Faces[j].Center;
            bool x=false,y=false;
            foreach(var edge in Faces[i].Next) {
                var side=Faces[edge.index];
                var p=side.Center;
                if(p.X==a.X && p.Y==b.Y)x|=Linked(side,j);
                if(p.X==b.X && p.Y==a.Y)y|=Linked(side,j);
            }
            return x && y;
        }
        public Patch(Dekanima area,IReadOnlyList<Face> ground,List<(V a,V b,V c)> collision) {
            int original=ground.Count;Faces=new List<Face>(ground);
            var columns=Obstacles(collision);
            var sources=new List<int>();
            void Add(int x,int y,float z,int source) {
                if(columns.TryGetValue((x,y),out var col) && col.Blocked(z))return;
                if(!nodes.TryGetValue((x,y),out var list))nodes[(x,y)]=list=new List<int>();
                foreach(int i in list)if(Math.Abs(Faces[i].Center.Z-z)<=Step)return;
                list.Add(Faces.Count);sources.Add(source);
                Faces.Add(new Face{Center=new V(x*Cell,y*Cell,z),Next=new List<(int,V)>(4)});
            }
            void AddPlatform(int x,int y,float z)=>Add(x,y,z,-1);
            foreach(var top in area.Tops) {
                var p=top.Corners;
                Samples(p[0],p[1],p[2],AddPlatform);
            }
            var replaced=new List<int>();
            var points=new List<(int x,int y,float z)>();
            bool touched=false;
            void Probe(int x,int y,float z) {
                points.Add((x,y,z));
                if(touched || !columns.TryGetValue((x,y),out var col))return;
                foreach(var span in col.Spans)if(span.high>=z-Step && span.low<z+Height){touched=true;break;}
            }
            for(int i=0;i<original;i++) {
                var f=ground[i];
                // Old polygons fit inside a ten-metre navigation tile.
                if(!area.Intersects(f.Center,11,11) || f.Center.Z<area.min.Z-12 || f.Center.Z>area.max.Z+12)continue;
                points.Clear();touched=false;
                var p=f.Corners;
                for(int k=2;k<p.Length;k++)Samples(p[0],p[k-1],p[k],Probe);
                if(!touched)continue;
                replaced.Add(i);Faces[i]=null;
                foreach(var q in points)Add(q.x,q.y,q.z,i);
            }
            void Join(int i,int j,V through) {
                Faces[i].Next.Add((j,through));
                Faces[j].Next.Add((i,through));
            }
            // Adjacent samples on old floors must still share a Recast portal.
            void Link(int i,int x,int y,bool diagonal=false) {
                if(!nodes.TryGetValue((x,y),out var list))return;
                foreach(int j in list) {
                    V a=Faces[i].Center,b=Faces[j].Center;
                    if(Math.Abs(a.Z-b.Z)>Step)continue;
                    int from=sources[i-original],to=sources[j-original];
                    if(diagonal) {
                        // Both routes around the corner must be clear.
                        if(!ClearCorner(i,j))continue;
                    } else if(from>=0 && to>=0 && from!=to && !Linked(ground[from],to))continue;
                    Join(i,j,(a+b)*.5f);
                }
            }
            foreach(var pair in nodes)foreach(int i in pair.Value) {
                var (x,y)=pair.Key;
                Link(i,x+1,y);Link(i,x,y+1);
            }
            foreach(var pair in nodes)foreach(int i in pair.Value) {
                var (x,y)=pair.Key;
                Link(i,x+1,y+1,true);Link(i,x+1,y-1,true);
            }
            // Copy the boundary only. Loading an earlier save must restore the original graph intact.
            foreach(int i in replaced)foreach(var (j,mid) in ground[i].Next) {
                if(Faces[j]==null)continue;
                if(Faces[j]==ground[j])Faces[j]=new Face{Center=ground[j].Center,
                    Next=ground[j].Next.FindAll(e=>Faces[e.index]!=null)};
                if(columns.TryGetValue((Grid(mid.X),Grid(mid.Y)),out var col) && col.Blocked(mid.Z))continue;
                int k=Nearest(mid,-1,Step);
                if(k>=0)Join(j,k,mid);
            }
            // Reject disconnected goals without exhausting the grid on every half-metre step.
            component=new int[Faces.Count];
            var queue=new Queue<int>();
            for(int i=original;i<Faces.Count;i++) {
                if(component[i]!=0)continue;
                component[i]=i+1;queue.Enqueue(i);
                while(queue.Count!=0)foreach(var edge in Faces[queue.Dequeue()].Next) {
                    if(component[edge.index]!=0)continue;
                    component[edge.index]=i+1;queue.Enqueue(edge.index);
                }
            }
        }
        public int Nearest(V p,int fallback,float height=.85f) {
            int cx=Grid(p.X),cy=Grid(p.Y);
            int best=fallback>=0 && Faces[fallback]!=null?fallback:-1;
            float distance=float.MaxValue;
            for(int x=cx-1;x<=cx+1;x++)for(int y=cy-1;y<=cy+1;y++) {
                if(!nodes.TryGetValue((x,y),out var list))continue;
                foreach(int i in list) {
                    var d=Faces[i].Center-p;
                    if(Math.Abs(d.Z)>height || d.X*d.X+d.Y*d.Y>.6f*.6f)continue;
                    float score=d.LengthSquared();
                    if(score<distance){best=i;distance=score;}
                }
            }
            return best;
        }
    }
}
}
