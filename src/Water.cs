using System;
using System.Collections.Generic;
using System.Numerics;

namespace QueensMap {
using V=Vector3;

// Water is an occluder, never a walkable face or a routing edge.
sealed class WaterMap {
    public const float Shallow=.65f;
    const int Cell=32;
    readonly Dictionary<(int,int),List<Face>> grid=new Dictionary<(int,int),List<Face>>();
    readonly List<Face> faces=new List<Face>();
    readonly List<(V min,V max)> basins=new List<(V,V)>();
    V basinMin=new V(float.MaxValue),basinMax=new V(float.MinValue);
    // A lake's cutouts are dry land. Use its extent for the slider, its triangles for the shoreline.
    public void EndMesh() {
        if(basinMin.Z<=basinMax.Z)basins.Add((basinMin,basinMax));
        basinMin=new V(float.MaxValue);basinMax=new V(float.MinValue);
    }
    public float Below(V p) {
        float z=At(p,float.MinValue,p.Z+Shallow);
        foreach(var (min,max) in basins) {
            if(p.X<min.X || p.X>max.X || p.Y<min.Y || p.Y>max.Y || min.Z>p.Z+Shallow)continue;
            z=Math.Max(z,min.Z);
        }
        return z==float.MinValue?z:(float)Math.Floor(z-Shallow);
    }
    public float Ceiling(float low,float high) {
        float z=float.MinValue;
        foreach(var (min,max) in basins)
            if(min.Z<=high && max.Z>=low)z=Math.Max(z,Math.Min(max.Z,high));
        return z;
    }
    static int Block(float x)=>(int)Math.Floor(x/Cell);
    public void Add(V a,V b,V c) {
        V min=V.Min(a,V.Min(b,c)),max=V.Max(a,V.Max(b,c));
        basinMin=V.Min(basinMin,min);basinMax=V.Max(basinMax,max);
        var f=new Face{Center=(a+b+c)/3,Corners=new[]{a,b,c},Material=Surface.DeepWater};
        faces.Add(f);
        // Ocean triangles can be much larger than a whole minimap.
        for(int i=Block(min.X);i<=Block(max.X);i++)for(int j=Block(min.Y);j<=Block(max.Y);j++) {
            if(!grid.TryGetValue((i,j),out var group))grid[(i,j)]=group=new List<Face>();
            group.Add(f);
        }
    }
    public float At(V p,float low,float high) {
        float best=float.MinValue;
        if(low>high || !grid.TryGetValue((Block(p.X),Block(p.Y)),out var group))return best;
        foreach(var f in group) {
            if(f.Center.Z<low || f.Center.Z>high)continue;
            var a=f.Corners[0];var u=f.Corners[1]-a;var v=f.Corners[2]-a;var q=p-a;
            float det=u.X*v.Y-u.Y*v.X,s=q.X*v.Y-q.Y*v.X,t=u.X*q.Y-u.Y*q.X;
            if(s<-.00001f || t<-.00001f || s+t>det+.00001f)continue;
            float z=a.Z+(s*u.Z+t*v.Z)/det;
            if(z>=low && z<=high && z>best)best=z;
        }
        return best;
    }
    public void Collect(List<(Face,Surface)> layer,V center,float w,float h,float low,float high) {
        foreach(var f in faces) {
            if(f.Center.Z<low || f.Center.Z>high)continue;
            var a=f.Corners[0];var b=f.Corners[1];var c=f.Corners[2];
            if(Math.Min(a.X,Math.Min(b.X,c.X))>center.X+w || Math.Max(a.X,Math.Max(b.X,c.X))<center.X-w ||
               Math.Min(a.Y,Math.Min(b.Y,c.Y))>center.Y+h || Math.Max(a.Y,Math.Max(b.Y,c.Y))<center.Y-h)continue;
            layer.Add((f,Surface.DeepWater));
        }
    }
}
}
