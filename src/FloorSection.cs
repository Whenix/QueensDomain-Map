using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace QueensMap {
using V=Vector3;

// The floor grid is also used for navigation and landmark selection outdoors.
sealed class FloorSection : HeightGrid {
    readonly HashSet<Face> connected;
    readonly Queue<Face> queue;
    readonly float[] background,rows;
    public readonly List<(V point,float roof)> Interior;
    public readonly List<(V point,float roof)> Cover;
    readonly float[] ceilings;
    readonly V anchor;
    readonly Dekanima terrain;
    readonly float bottom;
    readonly CollisionIndex.Geometry shell;
    public readonly float Peak;
    public bool Contains(Face face)=>connected.Contains(face);
    public bool Fits(V center,V player,int radius,float low,Dekanima active,CollisionIndex.Geometry mesh)=>
        terrain==active && Math.Abs(low-bottom)<.6f && Math.Abs(player.Z-anchor.Z)<.6f &&
        mesh==shell && Floors.CavernView(anchor)==Floors.CavernView(player) &&
        V.DistanceSquared(anchor,player)<16 && Size<=2*(radius+CollisionIndex.Reader.Padding+24)+1 &&
        center.X-radius>=Left+4 && center.Y-radius>=Top+4 &&
        center.X+radius<Left+Size-4 && center.Y+radius<Top+Size-4;

    public FloorSection(Route route,V center,V player,int radius,float low,FloorSection previous=null,CollisionIndex.Geometry mesh=null)
        :base((int)Math.Floor(center.X)-radius-CollisionIndex.Reader.Padding,
              (int)Math.Floor(center.Y)-radius-CollisionIndex.Reader.Padding,
              2*(radius+CollisionIndex.Reader.Padding)+1,previous) {
        anchor=player;terrain=route.Terrain;bottom=low;
        shell=mesh;
        Interior=previous?.Interior??new List<(V,float)>();
        Interior.Clear();
        Cover=previous?.Cover??new List<(V,float)>();
        Cover.Clear();
        ceilings=previous?.ceilings;
        int extent=radius+CollisionIndex.Reader.Padding;
        if(previous?.Size!=Size)previous=null;
        background=previous?.background??new float[Heights.Length];
        rows=previous?.rows??new float[5*Size];
        connected=previous?.connected??new HashSet<Face>();
        connected.Clear();
        queue=previous?.queue??new Queue<Face>();
        var ground=route.World.Ground;
        int start=route.Nearest(player);
        if(start>=0) {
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
        void Add(Face f,bool navigation) {
            if(f.Center.Z<low || f.Center.Z>player.Z+Floors.Headroom)return;
            bool local=navigation && connected.Contains(f);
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
        foreach(int i in route.World.Near(center.X,center.Y,extent,extent))Add(ground[i],true);
        // Moving lifts and jump platforms need not belong to the routing graph.
        foreach(var f in route.World.NearMetal(center.X,center.Y,extent,extent))
            if(Math.Abs(f.Center.Z-player.Z)<=Floors.SameFloor)Add(f,false);
        foreach(var lift in route.World.MarksByKind[Kind.Lift])
            if(Math.Abs(lift.Point.Z-player.Z)<=Floors.Headroom)Sample(lift.Point,false);
        if(terrain!=null && terrain.Intersects(center,extent,extent))foreach(var f in terrain.Tops)Add(f,false);
        if(shell!=null) {
            ceilings??=new float[Math.Max(Span*Span,RoomSize*RoomSize)];
            FindCover(blank);
            FindInterior(blank);
        }
        // The marker can be above a post or between two stair treads. It is
        // useful to the floor grid but must not create a fictitious room.
        Sample(player,true);

        // Recast stops short of walls. Allow two metres for door jambs and
        // masonry. Expand high ground first to keep the lips of drops intact.
        Extend(Heights);Extend(background);
        Peak=peak;
        for(int i=0;i<Heights.Length;i++) {
            if(Heights[i]>blank)Heights[i]+=1.5f;
            else if(background[i]>blank)Heights[i]=background[i]+3;
        }
        // Keep the landmarks on the far side of the cavern in the same view.
        var (area,top)=Floors.CavernView(player);
        if(!area.IsEmpty) {
            var visible=Rectangle.Intersect(area,new Rectangle(Left,Top,Size,Size));
            for(int y=visible.Top;y<visible.Bottom;y++)
            for(int x=visible.Left;x<visible.Right;x++) {
                int i=(y-Top)*Size+x-Left;
                if(shell!=null) {
                    float dx=x+.5f-player.X,dy=y+.5f-player.Y;
                    if(dx*dx+dy*dy<=6*6)continue;
                }
                Heights[i]=Math.Max(Heights[i],top);
            }
        }
    }
    // Tall vaults have an underside. Single-sided bridges and rock shelves
    // sometimes supply only the top face, which is useful at short range.
    public const float ShelfReach=36;
    public static bool IsCeiling(float floor,float z,float normalZ)=>
        z>floor+1.65f && (normalZ<0 || z<=floor+ShelfReach);

    // Follow the ceiling from the player, including over places without a
    // navigation face. A gap in the roof separates neighbouring buildings.
    const int Step=2,Half=DepthRange.MaxRadius/Step+3,Span=2*Half+1;
    void FindCover(float blank) {
        float left=anchor.X-Half*Step,top=anchor.Y-Half*Step;
        float limit=Floors.UndergroundRange(anchor)?.high??float.MaxValue;
        // Reuse the same scratch grid for both searches. NaN means the cell
        // has not been sampled, infinity means it is closed or already used.
        for(int i=0;i<Span*Span;i++)ceilings[i]=float.NaN;
        void Visit(int x,int y,float from) {
            if((uint)x>=Span || (uint)y>=Span)return;
            int i=y*Span+x;
            float z=ceilings[i];
            if(float.IsNaN(z))z=ceilings[i]=shell.Ceiling(new V(left+x*Step,top+y*Step,anchor.Z),limit);
            if(float.IsInfinity(z) || (Cover.Count>0 && Math.Abs(z-from)>3))return;
            ceilings[i]=float.PositiveInfinity;
            Cover.Add((new V(left+x*Step,top+y*Step,0),z));
        }
        Visit(Half,Half,0);
        int count=0;
        for(int i=0;i<Cover.Count;i++) {
            var (p,roof)=Cover[i];
            int x=(int)Math.Round((p.X-left)/Step),y=(int)Math.Round((p.Y-top)/Step);
            Visit(x-1,y,roof);Visit(x+1,y,roof);Visit(x,y-1,roof);Visit(x,y+1,roof);
            // A bridge deck or a neighbouring tower can share this roof.
            // Follow the connected floor. High vaults also have isolated
            // landings well above the navigation mesh.
            int u=(int)Math.Floor(p.X)-Left,v=(int)Math.Floor(p.Y)-Top;
            if((uint)u>=Size || (uint)v>=Size)continue;
            int k=v*Size+u;
            p.Z=Heights[k];
            if(p.Z==blank && roof>anchor.Z+ShelfReach)p.Z=background[k];
            if(p.Z!=blank && p.Z+1.65f<roof && p.Z>=anchor.Z-ShelfReach)
                Cover[count++]=(p,roof);
        }
        Cover.RemoveRange(count,Cover.Count-count);
    }

    // Measure the air between the connected floor and the first surface
    // above it, before expanding the floor samples into masonry.
    const int RoomRadius=ViewCut.Reach+4,RoomSize=2*RoomRadius+1;
    void FindInterior(float blank) {
        int left=(int)Math.Floor(anchor.X)-RoomRadius,top=(int)Math.Floor(anchor.Y)-RoomRadius;
        int firstX=Math.Max(0,Left-left),lastX=Math.Min(RoomSize-1,Left+Size-1-left);
        int firstY=Math.Max(0,Top-top),lastY=Math.Min(RoomSize-1,Top+Size-1-top);
        // A step or jump can split one room into several navigation islands.
        // Let a matching floor join the volume without adding a route edge.
        float Floor(int x,int y) {
            int i=(top+y-Top)*Size+left+x-Left;
            return Heights[i]!=blank?Heights[i]:background[i];
        }
        for(int i=0;i<RoomSize*RoomSize;i++)ceilings[i]=float.NaN;
        float limit=Floors.UndergroundRange(anchor)?.high??float.MaxValue;
        // Stop at doorways into different vaults and before a detour can
        // bring the next gallery back in front of the occupied one.
        int steps=0;
        void Visit(int x,int y,float floor,float roof) {
            if(x<firstX || x>lastX || y<firstY || y>lastY)return;
            int i=y*RoomSize+x;
            float z=ceilings[i];
            if(float.IsInfinity(z) || steps>Math.Max(Math.Abs(x-RoomRadius),Math.Abs(y-RoomRadius))+3)return;
            float ground=Floor(x,y);
            if(ground==blank || Math.Abs(ground-floor)>Floors.SameFloor)return;
            if(float.IsNaN(z))z=ceilings[i]=shell.Ceiling(new V(left+x+.5f,top+y+.5f,ground),limit);
            if(float.IsInfinity(z) || (steps>0 && Math.Abs(roof-z)>8))return;
            Interior.Add((new V(left+x+.5f,top+y+.5f,ground),z));
            ceilings[i]=float.PositiveInfinity;
        }
        for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)Visit(RoomRadius+x,RoomRadius+y,anchor.Z,0);
        for(int i=0;i<Interior.Count;) {
            int end=Interior.Count;
            steps++;
            for(;i<end;i++) {
                var (p,roof)=Interior[i];
                int cx=(int)(p.X-left),cy=(int)(p.Y-top);
                for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)Visit(cx+x,cy+y,p.Z,roof);
            }
        }
    }
    // Only the last five horizontal maxima are needed. Their order in the ring
    // is irrelevant, and the middle input row is safe to overwrite.
    void Extend(float[] layer) {
        static float Max(float a,float b)=>a>b?a:b;
        static float Max5(float[] a,int i,int d)=>Max(a[i],
            Max(Max(a[i-d],a[i+d]),Max(a[i-2*d],a[i+2*d])));
        for(int y=0;y<Size;y++) {
            int row=y*Size,slot=y%5*Size;
            for(int x=2;x<Size-2;x++)rows[slot+x]=Max5(layer,row+x,1);
            if(y<4)continue;
            for(int x=2;x<Size-2;x++)layer[row-2*Size+x]=Max5(rows,2*Size+x,Size);
        }
    }
}

// Project each column of indoor air onto the camera. Keep the nearest
// point inside the room along each ray, so only its outer skin is hidden.
sealed class ViewCut : HeightGrid {
    public const int Reach=36;
    const int Rim=4,HalfSize=DepthRange.MaxRadius+Rim+2;
    readonly int playerRadius,fullRadius;
    readonly V right,down;
    readonly float[] outline;
    readonly float highest;
    public readonly V Player;
    readonly FloorSection floor;
    public bool Fits(FloorSection active,V player,V horizontal,V vertical,int radius)=>
        active==floor && (radius==playerRadius || radius>=fullRadius && playerRadius>=fullRadius) &&
        V.DistanceSquared(Player,player)<.25f && right==horizontal && down==vertical;
    public ViewCut(FloorSection active,V player,float roofAtPlayer,V horizontal,V vertical,int opening,ViewCut previous)
        :base(-HalfSize,-HalfSize,2*HalfSize,previous) {
        floor=active;Player=player;right=horizontal;down=vertical;playerRadius=opening;
        outline=previous?.outline??new float[Heights.Length];
        for(int i=0;i<Heights.Length;i++)outline[i]=Heights[i]=float.MinValue;
        void Open(V p,float roof,float[] target) {
            const float radius=2;
            var q=Project(p);
            float cx=q.X-Left-.5f,cy=q.Y-Top-.5f;
            float top=roof-.5f;
            // A single sample below a high vault must not project a long slit.
            float far=cy+Math.Max((top-p.Z)*down.Z,-16);
            for(int y=Math.Max(1,(int)Math.Ceiling(far-radius));y<=Math.Min(Size-2,cy+radius);y++) {
                float height=down.Z<-.001f?Math.Max(p.Z+.5f,Math.Min(top,p.Z+(y-cy)/down.Z)):top;
                float dy=y<far?far-y:Math.Max(y-cy,0);
                for(int x=Math.Max(1,(int)Math.Ceiling(cx-radius));x<=Math.Min(Size-2,cx+radius);x++) {
                    float d=(x-cx)*(x-cx)+dy*dy;
                    if(d>radius*radius)continue;
                    int i=y*Size+x;
                    target[i]=Math.Max(target[i],height);
                }
            }
        }
        float fallbackTop=Math.Min(roofAtPlayer-.5f,player.Z+Floors.Headroom);
        highest=fallbackTop;
        foreach(var (p,roof) in active.Interior)if(V.DistanceSquared(p,player)<=Reach*Reach) {
            Open(p,roof,Heights);
            highest=Math.Max(highest,roof);
        }
        foreach(var (p,roof) in active.Cover) {
            Open(p,roof,outline);
            highest=Math.Max(highest,roof);
        }
        const float center=HalfSize-.5f;
        float outside=player.Z+512;
        // Tall vaulted halls can put the player on a narrow support far
        // above the navigation mesh. Keep the compass clear in these halls.
        int core=roofAtPlayer>player.Z+FloorSection.ShelfReach?Overlay.Radius:13;
        float extent=core*core;
        // The circle bounds the opening. A wall outside the occupied space
        // is left intact even if it projects inside that circle.
        for(int y=0;y<Size;y++)for(int x=0;x<Size;x++) {
            int i=y*Size+x;
            float dx=x-center,dy=y-center,d2=dx*dx+dy*dy;
            if(outline[i]!=float.MinValue)extent=Math.Max(extent,d2);
            if(d2<(playerRadius+Rim)*(playerRadius+Rim) && Heights[i]==float.MinValue &&
               (outline[i]!=float.MinValue || d2<=core*core)) {
                // Only the vertical component of a screen offset represents
                // height. Looking straight down, all directions are equivalent.
                float inside=d2<=core*core?Math.Min(fallbackTop,player.Z+Math.Max(1.5f,dy*down.Z)):outline[i];
                float edge=d2<=playerRadius*playerRadius?0:((float)Math.Sqrt(d2)-playerRadius)/Rim;
                Heights[i]=inside+(outside-inside)*edge*edge;
            }
            if(Heights[i]==float.MinValue)Heights[i]=outside;
            else if(d2<3)
                Heights[i]=Math.Min(Heights[i],player.Z+.8f);
            outline[i]=Heights[i];
        }
        fullRadius=(int)Math.Ceiling(Math.Sqrt(extent));
        float Smooth(int i)=>(outline[i-1]+outline[i]*2+outline[i+1])*.25f;
        for(int i=Size+1;i<Heights.Length-Size-1;i++) {
            if(outline[i]==outside)continue;
            float blended=(Smooth(i-Size)+Smooth(i)*2+Smooth(i+Size))*.25f;
            if(blended>highest)Heights[i]=blended;
        }
    }
    protected override V Project(V point) {
        var d=point-Player;
        return new V(V.Dot(d,right),V.Dot(d,down),point.Z);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Limit(float x,float y)=>Math.Abs(x)>=HalfSize-1 || Math.Abs(y)>=HalfSize-1?float.PositiveInfinity:At(x,y);
    public bool Inside(float x,float y)=>Limit(x,y)<=highest+.5f;
}

abstract class HeightGrid {
    public readonly int Left,Top,Size;
    public readonly float[] Heights;
    sbyte[] mask;
    protected HeightGrid(int left,int top,int size,HeightGrid previous) {
        Left=left;Top=top;Size=size;
        Heights=previous?.Size==size?previous.Heights:new float[size*size];
        mask=previous?.mask;
    }
    protected virtual V Project(V p)=>p;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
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
        if(mask==null || mask.Length<mesh.Count)mask=new sbyte[mesh.Count];
        for(int i=0;i<mesh.Count;i++) {
            ref var f=ref mesh.Data[i];
            var a=Project(f.A);var b=Project(f.B);var c=Project(f.C);
            var lo=V.Min(a,V.Min(b,c));var hi=V.Max(a,V.Max(b,c));
            if(hi.X<Left || hi.Y<Top || lo.X>=Left+Size || lo.Y>=Top+Size) {mask[i]=1;continue;}
            int x0=Math.Max(0,(int)(lo.X-Left-.5f)),x1=Math.Min(Size-1,(int)(hi.X-Left-.5f)+1);
            int y0=Math.Max(0,(int)(lo.Y-Top-.5f)),y1=Math.Min(Size-1,(int)(hi.Y-Top-.5f)+1);
            bool above=true,below=true;
            for(int y=y0;y<=y1 && (above || below);y++)
            for(int k=y*Size+x0;k<=y*Size+x1;k++) {
                float limit=Heights[k];
                if(lo.Z<=limit)above=false;
                if(hi.Z>limit)below=false;
                if(!above && !below)break;
            }
            mask[i]=(sbyte)(above?-1:below?1:0);
        }
        return mask;
    }
}
}
