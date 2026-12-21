using System;
using System.Collections.Generic;
using System.Numerics;

namespace QueensMap {
using V=Vector3;

// A metre grid shared by the software rasterizer and the pixel shader. A column
// follows one floor, so stairs can rise while a neighbouring room stays open.
sealed class FloorSection {
    public readonly int Left,Top,Size;
    public readonly float[] Heights;
    readonly HashSet<Face> connected=new HashSet<Face>();
    readonly V anchor;
    readonly Dekanima terrain;
    readonly float bottom;
    public readonly float Peak;
    public bool Contains(Face face)=>connected.Contains(face);
    public bool Fits(V center,V player,int radius,float low,Dekanima active)=>
        terrain==active && Math.Abs(low-bottom)<.6f && Math.Abs(player.Z-anchor.Z)<.6f &&
        V.DistanceSquared(anchor,player)<16 && Size<=2*(radius+CollisionIndex.Reader.Padding+24)+1 &&
        center.X-radius>=Left+4 && center.Y-radius>=Top+4 &&
        center.X+radius<Left+Size-4 && center.Y+radius<Top+Size-4;

    public FloorSection(Route route,V center,V player,int radius,float low) {
        anchor=player;terrain=route.Terrain;bottom=low;
        int extent=radius+CollisionIndex.Reader.Padding;
        Left=(int)Math.Floor(center.X)-extent;Top=(int)Math.Floor(center.Y)-extent;
        Size=2*extent+1;
        Heights=new float[Size*Size];
        var ground=route.World.Ground;
        int start=route.Nearest(player);
        if(start>=0) {
            var queue=new Queue<Face>();
            connected.Add(ground[start]);queue.Enqueue(ground[start]);
            while(queue.Count>0)foreach(var edge in queue.Dequeue().Next) {
                var next=ground[edge.index];
                var p=next.Center;
                if(Math.Abs(p.Z-player.Z)>Floors.Headroom || Math.Abs(p.X-center.X)>extent ||
                   Math.Abs(p.Y-center.Y)>extent || !connected.Add(next))continue;
                queue.Enqueue(next);
            }
        }

        // The nearest connected storey wins at crossings. Other rooms keep
        // their own floor even if it is well below the player's feet.
        float blank=low-1,peak=player.Z+Floors.SameFloor;
        var background=new float[Heights.Length];
        for(int i=0;i<Heights.Length;i++)background[i]=Heights[i]=blank;
        void Sample(V p,bool local) {
            if(p.Z<low || p.Z>player.Z+Floors.Headroom)return;
            int x=(int)Math.Floor(p.X)-Left,y=(int)Math.Floor(p.Y)-Top;
            if((uint)x>=Size || (uint)y>=Size)return;
            int i=y*Size+x;
            var layer=local?Heights:background;
            if(layer[i]==blank || Math.Abs(p.Z-player.Z)<Math.Abs(layer[i]-player.Z))layer[i]=p.Z;
            if(local && V.DistanceSquared(p,player)<=24*24)peak=Math.Max(peak,p.Z+1.5f);
        }
        void Add(Face f,bool local) {
            if(f.Center.Z<low || f.Center.Z>player.Z+Floors.Headroom)return;
            Sample(f.Center,local);
            var p=f.Corners;
            for(int i=2;i<p.Length;i++) {
                V a=p[0],b=p[i-1],c=p[i];
                V lo=V.Min(a,V.Min(b,c)),hi=V.Max(a,V.Max(b,c));
                for(float x=(float)Math.Ceiling(lo.X-.5f)+.5f;x<=hi.X;x++)
                for(float y=(float)Math.Ceiling(lo.Y-.5f)+.5f;y<=hi.Y;y++) {
                    var q=new V(x,y,0);q.Z=WaterMap.Height(q,a,b,c);
                    if(q.Z!=float.MinValue)Sample(q,local);
                }
            }
        }
        foreach(int i in route.World.Near(center.X,center.Y,extent,extent))Add(ground[i],connected.Contains(ground[i]));
        // Moving lifts and jump platforms need not belong to the routing graph.
        foreach(var f in route.World.NearMetal(center.X,center.Y,extent,extent))
            if(Math.Abs(f.Center.Z-player.Z)<=Floors.SameFloor)Add(f,false);
        foreach(var lift in route.World.MarksByKind[Kind.Lift])
            if(Math.Abs(lift.Point.Z-player.Z)<=Floors.Headroom)Sample(lift.Point,false);
        if(terrain!=null && terrain.Intersects(center,extent,extent))foreach(var f in terrain.Tops)Add(f,false);
        Sample(player,true);

        // Recast stops short of walls. Allow two metres for door jambs and
        // masonry. Expand high ground first to keep the lips of drops intact.
        var row=new float[Heights.Length];
        void Extend(float[] layer) {
            float Max(float[] a,int i,int d)=>Math.Max(a[i],
                Math.Max(Math.Max(a[i-d],a[i+d]),Math.Max(a[i-2*d],a[i+2*d])));
            for(int y=0;y<Size;y++)
                for(int i=y*Size+2;i<(y+1)*Size-2;i++)row[i]=Max(layer,i,1);
            for(int y=2;y<Size-2;y++)
                for(int i=y*Size+2;i<(y+1)*Size-2;i++)layer[i]=Max(row,i,Size);
        }
        Extend(Heights);Extend(background);
        Peak=peak;
        for(int i=0;i<Heights.Length;i++) {
            if(Heights[i]>blank)Heights[i]+=1.5f;
            else if(background[i]>blank)Heights[i]=background[i]+3;
        }
    }
    public float At(float x,float y) {
        x-=Left+.5f;y-=Top+.5f;
        int u=(int)x,v=(int)y,i=v*Size+u;
        System.Diagnostics.Debug.Assert(u>=0 && v>=0 && u+1<Size && v+1<Size);
        float a=Heights[i]+(x-u)*(Heights[i+1]-Heights[i]);
        float b=Heights[i+Size]+(x-u)*(Heights[i+Size+1]-Heights[i+Size]);
        return a+(y-v)*(b-a);
    }

    // Bilinear interpolation never exceeds the extrema of the four samples.
    // On CPU, only triangles crossing a cut need a per-pixel height lookup.
    public sbyte[] Classify(CollisionIndex.Geometry mesh) {
        var result=new sbyte[mesh.Count];
        for(int i=0;i<mesh.Count;i++) {
            ref var f=ref mesh.Data[i];
            var lo=V.Min(f.A,V.Min(f.B,f.C));var hi=V.Max(f.A,V.Max(f.B,f.C));
            int x0=Math.Max(0,(int)(lo.X-Left-.5f)),x1=Math.Min(Size-1,(int)(hi.X-Left-.5f)+1);
            int y0=Math.Max(0,(int)(lo.Y-Top-.5f)),y1=Math.Min(Size-1,(int)(hi.Y-Top-.5f)+1);
            bool above=true,below=true;
            for(int y=y0;y<=y1 && (above || below);y++)
            for(int k=y*Size+x0;k<=y*Size+x1;k++) {
                float limit=Heights[k];
                if(lo.Z<=limit)above=false;
                if(hi.Z>limit)below=false;
            }
            if(above)result[i]=-1;
            else if(below)result[i]=1;
        }
        return result;
    }
}
}
