using System;
using System.Collections.Generic;
using System.Numerics;

namespace QueensMap {
using V=Vector3;

// Water is an occluder, never a walkable face or a routing edge.
sealed class WaterMap {
    public const float Shallow=.65f;
    // The lake bed slopes from 0.795 m to 1.095 m below the flat surface at the outlet.
    const float LakeDepth=1.1f;
    float forestLake=float.MinValue,forestTop=float.MinValue;
    // The paved causeway by Agami's camp sits 0.78 m below the ocean.
    // Its sloping navigation tiles reach 1.05 m. Sand still ends at 0.65 m.
    public const float PavingDepth=1.1f;
    V pavingMin=new V(float.MaxValue),pavingMax=new V(float.MinValue);
    public bool Paving(float x,float y)=>x>=pavingMin.X && x<=pavingMax.X && y>=pavingMin.Y && y<=pavingMax.Y;
    public bool Ocean(float z)=>Math.Abs(z-seaMax.Z)<.01f;
    float ShallowBottom(Patch f,float z,V p)=>f.forest?forestLake-LakeDepth:
        z-(Ocean(z) && Paving(p.X,p.Y)?PavingDepth:Shallow);
    float AutoTop(float floor,V p) {
        float top=floor>=forestLake-LakeDepth?Math.Max(floor+Shallow,forestTop):floor+Shallow;
        return floor>=seaMax.Z-PavingDepth && Paving(p.X,p.Y)?Math.Max(top,seaMax.Z):top;
    }
    const int Cell=32;
    sealed class Patch {
        public V min,max;
        public bool forest;
        public Face face;
    }
    readonly Dictionary<(int,int),List<Patch>> grid=new Dictionary<(int,int),List<Patch>>();
    readonly List<Patch> faces=new List<Patch>();
    V seaMin=new V(float.MaxValue),seaMax=new V(float.MinValue);
    readonly List<(float low,float high,int start,int end)> bands=new List<(float,float,int,int)>();
    public void Finish(List<Face> ground=null) {
        if(ground!=null)foreach(var f in ground) {
            if(f.Material!=Surface.Tile || f.Center.Z>seaMax.Z-Shallow || f.Center.Z<seaMax.Z-PavingDepth ||
               !Ocean(At(f.Center,seaMax.Z-.01f,seaMax.Z+.01f)))continue;
            // Include seams with no material assigned between the paving
            // pieces. The water test still requires an actual floor below it.
            foreach(var v in f.Corners) {
                pavingMin=V.Min(pavingMin,v);
                pavingMax=V.Max(pavingMax,v);
            }
        }
        faces.Sort((a,b)=>a.min.Z.CompareTo(b.min.Z));
        for(int index=0;index<faces.Count;index++) {
            var f=faces[index];
            // The outlet current sits about 11 cm above the lake. Both meshes also contain lower pools.
            if(f.forest) {
                f.forest=f.min.Z>=forestLake && f.max.Z<=forestLake+.15f;
                if(f.forest)forestTop=Math.Max(forestTop,f.max.Z);
            }
            int i=bands.Count-1;
            if(i<0 || f.min.Z>bands[i].high)bands.Add((f.min.Z,f.max.Z,index,index+1));
            else bands[i]=(bands[i].low,Math.Max(bands[i].high,f.max.Z),bands[i].start,index+1);
        }
    }
    // Keep the island out of deep underground views without clipping neighbouring galleries.
    public float Ceiling(float z)=>z+Floors.Headroom<seaMax.Z?(float)Math.Floor(seaMax.Z):float.MaxValue;
    public bool AboveOcean(V p)=>p.X>=seaMin.X && p.X<=seaMax.X && p.Y>=seaMin.Y && p.Y<=seaMax.Y &&
        AutoTop(p.Z,p)>=seaMax.Z;
    public float Below(V p,Route route) {
        if(AboveOcean(p))
            return (float)Math.Floor(seaMax.Z-(Paving(p.X,p.Y)?PavingDepth:Shallow));
        float top=AutoTop(p.Z,p);
        var here=ColumnAt(p,float.MinValue,top);
        if(here.level==float.MinValue)return here.level;
        float bottom=(float)Math.Floor(here.bottom);
        // Lower both maps' range for an exposed pool beside a higher water surface.
        const int r=Overlay.Radius;
        for(int i=Block(p.X-r);i<=Block(p.X+r);i++)for(int j=Block(p.Y-r);j<=Block(p.Y+r);j++) {
            if(!grid.TryGetValue((i,j),out var group))continue;
            foreach(var f in group) {
                var q=f.face.Center;
                if(ShallowBottom(f,q.Z,q)>=bottom || (q.X-p.X)*(q.X-p.X)+(q.Y-p.Y)*(q.Y-p.Y)>r*r)continue;
                var water=ColumnAt(q,float.MinValue,top);
                if(water.level==float.MinValue || water.bottom>=bottom)continue;
                if(route.SurfaceAt(q,false,water.level+Shallow,p.Z+Floors.Headroom)==null)
                    bottom=(float)Math.Floor(water.bottom);
            }
        }
        return bottom;
    }
    public (float bottom,float top) Range(float low,float high,float floor,bool auto,V center=default) {
        if(auto)high=Math.Min(high,AutoTop(floor,center));
        float bottom=float.MaxValue,top=float.MinValue;
        if(low>high)return (bottom,top);
        foreach(var b in bands) {
            if(b.low>high)break;
            if(b.high<low)continue;
            bottom=Math.Min(bottom,Math.Max(low,b.low));top=Math.Max(top,Math.Min(high,b.high));
        }
        return (bottom,top);
    }
    static int Block(float x)=>(int)Math.Floor(x/Cell);
    public void Add(V a,V b,V c,bool ocean=false,bool forest=false) {
        V min=V.Min(a,V.Min(b,c)),max=V.Max(a,V.Max(b,c));
        if(ocean){seaMin=V.Min(seaMin,min);seaMax=V.Max(seaMax,max);}
        if(forest && min.Z==max.Z)forestLake=Math.Max(forestLake,max.Z);
        var f=new Patch{min=min,max=max,forest=forest,face=new Face{Center=(a+b+c)/3,Corners=new[]{a,b,c},Material=Surface.DeepWater}};
        faces.Add(f);
        // Ocean triangles can be much larger than a whole minimap.
        for(int i=Block(min.X);i<=Block(max.X);i++)for(int j=Block(min.Y);j<=Block(max.Y);j++) {
            if(!grid.TryGetValue((i,j),out var group))grid[(i,j)]=group=new List<Patch>();
            group.Add(f);
        }
    }
    public float At(V p,float low,float high)=>ColumnAt(p,low,high).level;
    public (float level,float bottom) ColumnAt(V p,float low,float high) {
        float best=float.MinValue,bottom=float.MinValue;
        if(low>high || !grid.TryGetValue((Block(p.X),Block(p.Y)),out var group))return (best,bottom);
        foreach(var f in group) {
            if(f.max.Z<low || f.min.Z>high || f.max.Z<=best || p.X<f.min.X || p.X>f.max.X || p.Y<f.min.Y || p.Y>f.max.Y)continue;
            var tri=f.face.Corners;
            float z=Height(p,tri[0],tri[1],tri[2]);
            if(z>=low && z<=high && z>best){best=z;bottom=ShallowBottom(f,z,p);}
        }
        return (best,bottom);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static float Height(V p,V a,V b,V c) {
        var u=b-a;var v=c-a;var q=p-a;
        float det=u.X*v.Y-u.Y*v.X;
        if(Math.Abs(det)<.000001f)return float.MinValue;
        float s=(q.X*v.Y-q.Y*v.X)/det,t=(u.X*q.Y-u.Y*q.X)/det;
        return s<-.00001f || t<-.00001f || s+t>1.00001f?float.MinValue:a.Z+s*u.Z+t*v.Z;
    }
    public static float HeightAt(Face ground,V p) {
        var a=ground.Corners[ground.Corners.Length-1];
        foreach(var b in ground.Corners) {
            float z=Height(p,a,b,ground.Center);
            if(z!=float.MinValue)return z;
            a=b;
        }
        return ground.Center.Z;
    }
    public void Collect(List<(Face,Surface)> layer,V center,float w,float h,float low,float high) {
        if(low>high)return;
        float left=center.X-w,right=center.X+w,top=center.Y-h,bottom=center.Y+h;
        foreach(var band in bands) {
            if(band.low>high)break;
            if(band.high<low)continue;
            for(int i=band.start;i<band.end;i++) {
                var f=faces[i];
                if(f.min.Z>high)break;
                if(f.max.Z<low || f.min.X>right || f.max.X<left || f.min.Y>bottom || f.max.Y<top)continue;
                if(f.min.Z>=low && f.max.Z<=high)layer.Add((f.face,Surface.DeepWater));
                else {
                    var v=f.face.Corners;
                    Slice(layer,v[0],v[1],v[2],low,high,Surface.DeepWater);
                }
            }
        }
    }
    // Split the same triangles used for drawing at the two actual heights, even on a slope.
    static V[] Clip(V[] input,float z,bool above) {
        var output=new List<V>(input.Length+1);
        V a=input[input.Length-1];
        foreach(V b in input) {
            if((a.Z<z && b.Z>z) || (a.Z>z && b.Z<z)) {
                var crossing=V.Lerp(a,b,(z-a.Z)/(b.Z-a.Z));
                crossing.Z=z;
                output.Add(crossing);
            }
            if(above?b.Z>=z:b.Z<=z)output.Add(b);
            a=b;
        }
        return output.ToArray();
    }
    static void Slice(List<(Face,Surface)> layer,V a,V b,V c,float low,float high,Surface type) {
        float min=Math.Min(a.Z,Math.Min(b.Z,c.Z)),max=Math.Max(a.Z,Math.Max(b.Z,c.Z));
        if(max<low || min>high || low>high)return;
        var points=new[]{a,b,c};
        if(min<low)points=Clip(points,low,true);
        if(points.Length<3)return;
        if(max>high)points=Clip(points,high,false);
        if(points.Length<3)return;
        var center=V.Zero;
        foreach(var p in points)center+=p;
        layer.Add((new Face{Center=center/points.Length,Corners=points,Material=type},type));
    }
    public static void Shore(List<(Face,Surface)> layer,Face ground,(float level,float bottom) water,float low,float high) {
        float min=ground.Center.Z,max=min;
        foreach(var v in ground.Corners){min=Math.Min(min,v.Z);max=Math.Max(max,v.Z);}
        float level=water.level,bottom=Math.Max(low,water.bottom);
        if(max<bottom)return;
        if(min>=level){layer.Add((ground,ground.Material));return;}
        if(min>=bottom && max<=level){layer.Add((ground,Surface.Water));return;}
        var a=ground.Corners[ground.Corners.Length-1];
        foreach(var b in ground.Corners) {
            Slice(layer,a,b,ground.Center,bottom,level,Surface.Water);
            Slice(layer,a,b,ground.Center,level,high,ground.Material);
            a=b;
        }
    }
}
}
