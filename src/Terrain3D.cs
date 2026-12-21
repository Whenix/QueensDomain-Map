using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace QueensMap {
using V=Vector3;
using Geometry=CollisionIndex.Geometry;

sealed class Terrain3D:IDisposable {
    // The lower halls of the mausoleum are nearly 60 m below its upper paths.
    // This is the search depth. The section trims the actual geometry by room.
    public const int Below=64, Above=16;
    internal const int RoofReach=36;
    public int Radius {get;private set;}
    GpuTerrain gpu;
    public bool Hardware=>gpu!=null;
    public int MaxRadius=>Hardware?240:180;
    public int FaceLimit=>Hardware?360000:200000;
    public readonly DepthRange Range;
    public string GraphicsError {get;private set;}
    public Terrain3D(Route route,DepthRange range=null,bool showPassages=true) {
        Range=range??new DepthRange(route);
        ShowPassages=showPassages;
        try {gpu=GpuTerrain.Create();}
        catch(Exception e) when(GraphicsFailure(e)) {GraphicsError=e.Message;}
    }
    static bool GraphicsFailure(Exception e)=>e is ExternalException || e is TypeLoadException ||
        e is DllNotFoundException || e is EntryPointNotFoundException || e is BadImageFormatException ||
        e is NotSupportedException || e is InvalidOperationException || e is ArgumentException;
    public void Dispose(){reader.Cancelled=true;gpu?.Dispose();gpu=null;}
    readonly CollisionIndex.Reader reader=new CollisionIndex.Reader();
    readonly List<(Face face,Surface type)> lakes=new List<(Face,Surface)>();
    readonly List<(Face face,bool local,bool passage)> roads=new List<(Face,bool,bool)>();
    (World world,(int,int,int,int) cells,float z,float low,float high,FloorSection floor) roadRange;
    (WaterMap water,V center,int radius,float low,float high) waterRange;
    Geometry faces,spare;
    FloorSection section;
    sbyte[] coverageMask;
    Task<(Geometry faces,int radius)> pending;
    V origin,requested;
    int coverage,loadedRadius,requestedRadius;
    float loadedLow,loadedHigh,requestedLow,requestedHigh;
    bool loadedAuto,requestedAuto;
    Dekanima current,requestedEvent;
    public bool Ready=>pending!=null && pending.IsCompleted;
    public bool Loading=>pending!=null;
    public int Count=>faces?.Count??0;
    public bool HasTerrain {get;private set;}
    bool dirty=true;
    public bool ShowPassages {get;private set;}
    public void TogglePassages() {ShowPassages=!ShowPassages;dirty=true;}

    // Release a large buffer when folding back to the mini.
    static Geometry Reuse(Geometry mesh,int radius)=>
        radius<=Overlay.Radius && mesh?.Data.Length>65536?null:mesh;

    // One outstanding request, even on a long drag. Never display an event
    // from the previous save while its replacement is loading.
    int Prepare(Route route,V point,int radius,float low,float high) {
        if(pending!=null && (requestedEvent!=route.Terrain || requestedAuto!=Range.Automatic ||
            V.DistanceSquared(requested,point)>requestedRadius*requestedRadius ||
            (radius<=Overlay.Radius && requestedRadius>radius+24) ||
            high<requestedLow-CollisionIndex.Reader.Padding || low>requestedHigh+CollisionIndex.Reader.Padding))
            reader.Cancelled=true;
        if(Ready) {
            if(reader.Cancelled)spare=Reuse(pending.Result.faces,radius);
            else {
                spare=Reuse(faces,requestedRadius);
                (faces,coverage)=pending.Result;
                gpu?.InvalidateMesh();
                roadRange=default;
                coverageMask=null;
                roofAt=null;
                loadedLow=requestedLow;loadedHigh=requestedHigh;
                loadedAuto=requestedAuto;
                current=requestedEvent;origin=requested;loadedRadius=requestedRadius;dirty=true;
            }
            pending=null;
        }
        V delta=point-origin;
        float distance=Math.Max((float)Math.Sqrt(delta.X*delta.X+delta.Y*delta.Y),Math.Abs(delta.Z));
        if(faces!=null && (current!=route.Terrain || Math.Abs(delta.Z)>CollisionIndex.Reader.Padding ||
            distance>Math.Max(CollisionIndex.Reader.Padding,coverage*.5f))) {
            spare=faces;faces=null;
        }
        // Reuse the padded mesh through small zoom steps. Keep the current
        // mesh on screen while a single worker fills the next view.
        int visible=faces==null?radius:Math.Min(radius,coverage+CollisionIndex.Reader.Padding-(int)Math.Ceiling(distance));
        const int margin=CollisionIndex.Reader.Padding-3;
        if(pending!=null || (faces!=null && loadedAuto==Range.Automatic && distance+Math.Max(0,radius-loadedRadius)<margin &&
            Math.Abs(loadedLow-low)<margin && Math.Abs(high-loadedHigh)<margin && loadedRadius<=radius+24))return visible;
        var index=route.World.Collision;
        var active=route.Terrain;
        var buffer=Reuse(spare,radius);spare=null;
        reader.Cancelled=false;
        requested=point;requestedEvent=active;requestedRadius=radius;
        requestedLow=low;requestedHigh=high;
        int limit=FaceLimit;
        bool automatic=requestedAuto=Range.Automatic;
        pending=Task.Run(()=>{
            try {
                var mesh=reader.Read(index,point,radius,low,high,limit,active,buffer,automatic);
                reader.FindPassages(route.World,mesh.faces,point,mesh.radius);
                return mesh;
            }
            catch(Exception e) when(e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) {
                return (new Geometry(),radius);
            }
        });
        return visible;
    }

    float[] depth;
    int[] pixels;
    byte[] passages;
    int width,height;
    V center,focus,right,down,eye;
    V actor;
    float reveal;
    Size viewport;
    float zoom,scale,bottom,top,rise,bias;
    public float Scale=>zoom;
    public bool LocalRange {get;private set;}
    public bool RoofCut {get;private set;}
    V? roofAt;
    float roof;
    V roofCenter;
    readonly List<int> overhead=new List<int>();
    public float FocusHeight(float feet) {
        if(Range.Automatic || (feet>=Range.Low && feet<=Range.High))return feet;
        return (Range.Low+Range.High)*.5f;
    }
    // Only a roof directly over the player's head can engage the automatic cut.
    // Cache it across orbit/zoom frames. A wall near the cursor does not qualify.
    float Roof(V player) {
        if(faces==null)return float.PositiveInfinity;
        if(roofAt.HasValue && V.DistanceSquared(roofAt.Value,player)<.25f)return roof;
        const int margin=6;
        if(!roofAt.HasValue || Math.Abs(player.X-roofCenter.X)>margin || Math.Abs(player.Y-roofCenter.Y)>margin) {
            overhead.Clear();roofCenter=player;
            float left=player.X-margin,right=player.X+margin,top=player.Y-margin,bottom=player.Y+margin;
            for(int i=0;i<faces.Count;i++) {
                ref var f=ref faces.Data[i];
                if(Math.Abs(f.Normal.Z)<.2f ||
                   (f.A.X<left && f.B.X<left && f.C.X<left) || (f.A.X>right && f.B.X>right && f.C.X>right) ||
                   (f.A.Y<top && f.B.Y<top && f.C.Y<top) || (f.A.Y>bottom && f.B.Y>bottom && f.C.Y>bottom))continue;
                overhead.Add(i);
            }
        }
        roofAt=player;roof=float.PositiveInfinity;
        foreach(int i in overhead) {
            ref var t=ref faces.Data[i];
            float z=WaterMap.Height(player,t.A,t.B,t.C);
            if(z>player.Z+1.65f && z<=player.Z+RoofReach && z<roof)roof=z;
        }
        // In a room the near wall can hide the floor even after the ceiling is
        // removed. Keep the current storey open and leave taller galleries intact.
        if(roof<float.PositiveInfinity)
            roof=Math.Min(player.Z+(roof-player.Z<=7?Floors.SameFloor:7),roof-.6f);
        return roof;
    }
    static readonly V Light=V.Normalize(new V(-.55f,-.36f,1));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    V Project(V point) {
        float x=point.X-center.X,y=point.Y-center.Y,z=point.Z-center.Z;
        return new V(width*.5f+(x*right.X+y*right.Y)*scale,
            height*.5f+(x*down.X+y*down.Y+z*down.Z)*scale,z);
    }
    public PointF Screen(V point) {
        V p=point-focus;
        return new PointF(viewport.Width*.5f+V.Dot(p,right)*zoom,viewport.Height*.5f+V.Dot(p,down)*zoom);
    }
    public bool Visible(V point) {
        V p=point-focus;
        return p.X*p.X+p.Y*p.Y<=Radius*Radius && p.Z>=bottom && p.Z<=top;
    }
    // Called after Visible. The automatic cut can remove a whole storey even
    // when its height is inside the camera range. Use the same cut at every yaw.
    public bool OnVisibleFloor(V point) {
        if(section==null)return true;
        if(faces==null)return false;
        float dz=point.Z-center.Z;
        if(dz>Floors.Headroom)return false;
        if(point.Z+WaterMap.Shallow<waterRange.high &&
            point.Z<waterRange.water.ColumnAt(point,waterRange.low,waterRange.high).bottom)return false;
        if(dz>=-Floors.Headroom)return true;
        if(!LocalRange && Floors.IsUnderground(point.Z))return false;
        return section.At(point.X,point.Y)<=point.Z+Floors.Headroom;
    }
    // At a grazing angle a distant tunnel can project onto an unrelated building.
    // Keep the player's nearby approaches visible even through a higher storey.
    bool PassageInReach(float x,float y,float z,float gap) {
        const float reach=20;
        if(gap<=1.2f)return false;
        if(gap*-down.Z<=reach*rise)return true;
        float dx=(x-actor.X)/scale,dy=((y-actor.Y)/scale-down.Z*(z-actor.Z))/rise;
        return dx*dx+dy*dy<=reach*reach;
    }
    // Use the displayed depth to choose a storey, then intersect the click ray
    // with the walkable face. Its height can differ from the collision mesh.
    public V? Pick(Route route,Point pixel) {
        if(dirty || !HasTerrain || depth==null || reader.Cancelled || current!=route.Terrain || roadRange.world!=route.World ||
           (uint)pixel.X>=viewport.Width || (uint)pixel.Y>=viewport.Height || width>viewport.Width || rise<=0)return null;
        int x=(int)((pixel.X+.5)*width/viewport.Width),y=(int)((pixel.Y+.5)*height/viewport.Height);
        int i=y*width+x;
        bool solid=depth[i]>0;
        // On a vertical wall, moving one scanline changes only world height.
        // Metal grates may expose the side of a bar directly under a walkable top.
        bool wall=solid && y>0 && y<height-1 &&
            Math.Abs((depth[i+width]-depth[i])*scale*down.Z-1)<.05f &&
            Math.Abs((depth[i]-depth[i-width])*scale*down.Z-1)<.05f;
        int span=PassageSpan;
        if(x<span || width-x<=span || y<span || height-y<=span)span=1;
        bool passage=ShowPassages && passages[i]!=0 && x>0 && y>0 && x<width-1 && y<height-1 && PassageVisible(i,span);
        if(!solid && !passage)return null;
        float surface=depth[i]-bias;
        float u=(pixel.X-viewport.Width*.5f)/zoom,v=(pixel.Y-viewport.Height*.5f)/zoom;
        var cursor=new V(width*.5f+u*scale,height*.5f+v*scale,0);
        var forward=new V(-right.Y,right.X,0);
        V At(float z)=>center+right*u+forward*((v-down.Z*z)/rise)+V.UnitZ*z;
        V? visible=null,hidden=null;
        bool ambiguous=false;
        float best=float.MaxValue;
        void Test(Face face,bool covered=false,bool metal=false) {
            var corners=face.Corners;
            V a=Project(corners[0]),b=Project(corners[1]);
            for(int k=2;k<corners.Length;k++) {
                var c=Project(corners[k]);
                float z=WaterMap.Height(cursor,a,b,c);b=c;
                if(z<bottom || z>top)continue;
                float gap=Math.Abs(z-surface);
                bool front=solid && gap<best && gap<=WaterMap.PavingDepth && (!wall || face.Material==Surface.Metal);
                bool through=covered && passage && Math.Abs(z)<=Floors.Headroom && PassageInReach(cursor.X,cursor.Y,z,surface-z) &&
                    (Math.Abs(z)<=6?2:1)==passages[i];
                if(!front && !through)continue;
                var point=At(z);
                if(!Visible(point))continue;
                var water=route.World.Water.ColumnAt(point,waterRange.low,waterRange.high);
                if(point.Z<water.bottom)continue;
                if(through) {
                    if(hidden.HasValue && Math.Abs(hidden.Value.Z-point.Z)>.05f)ambiguous=true;
                    hidden=point;
                } else if(gap<.65f || Math.Abs(water.level-center.Z-surface)<.05f) {
                    if(metal && route.Nearest(point,1,.65f)<0)continue;
                    visible=point;best=gap;
                }
            }
        }
        foreach(var road in roads)Test(road.face,road.passage);
        if(current!=null && current.Intersects(center,Radius,Radius))foreach(var face in current.Tops)Test(face);
        if(!visible.HasValue && solid) {
            var p=At(surface);
            foreach(var face in route.World.NearMetal(p.X,p.Y,5,5))Test(face,metal:true);
        }
        return visible??(ambiguous?null:hidden);
    }
    // Clip each segment, including crossings with both ends outside this view.
    bool Clip(ref V a,ref V b) {
        V p=a-focus,d=b-a;
        float lo=0,hi=1;
        if(d.Z==0) {
            if(p.Z<bottom || p.Z>top)return false;
        } else {
            float t1=(bottom-p.Z)/d.Z,t2=(top-p.Z)/d.Z;
            lo=Math.Max(lo,Math.Min(t1,t2));hi=Math.Min(hi,Math.Max(t1,t2));
        }
        float len=d.X*d.X+d.Y*d.Y,c=p.X*p.X+p.Y*p.Y-Radius*Radius;
        if(len<1e-8f) {
            if(c>0)return false;
        } else {
            float dot=p.X*d.X+p.Y*d.Y,disc=dot*dot-len*c;
            if(disc<0)return false;
            float root=(float)Math.Sqrt(disc);
            lo=Math.Max(lo,(-dot-root)/len);hi=Math.Min(hi,(-dot+root)/len);
        }
        if(lo>=hi)return false;
        if(hi<1)b=a+hi*d;
        if(lo>0)a+=lo*d;
        return true;
    }
    bool Behind(V point) {
        if(faces==null)return false;
        V p=Project(point);
        int x=(int)p.X,y=(int)p.Y;
        return (uint)x<width && (uint)y<height && depth[y*width+x]>p.Z+bias+1.2f;
    }
    public void DrawRoute(Graphics g,Route route,V player,bool mini,float ui) {
        var path=route.Path;
        if(!route.Goal.HasValue)return;
        using(var edge=new Pen(MapArt.Ink,(mini?5:7)*ui){LineJoin=LineJoin.Round})
        using(var line=new Pen(Color.FromArgb(255,202,77),(mini?2.5f:3.5f)*ui){LineJoin=LineJoin.Round})
        using(var visible=new GraphicsPath())
        using(var hidden=new GraphicsPath()) {
            GraphicsPath last=null;
            for(int i=1;i<path.Count;i++) {
                V a=i==1 && !route.PartialStart.HasValue?player:path[i-1],b=path[i];
                V source=a;
                if(!Clip(ref a,ref b)){last=null;continue;}
                if(a!=source)last=null;
                int n=Math.Max(1,(int)Math.Ceiling(V.Distance(a,b)*zoom/5));
                V step=(b-a)/n;
                for(int j=0;j<n;j++) {
                    var segment=Behind(a+step*.5f)?hidden:visible;
                    if(segment!=last)segment.StartFigure();
                    segment.AddLine(Screen(a),Screen(a+step));
                    last=segment;a+=step;
                }
                if(b!=path[i])last=null;
            }
            if(hidden.PointCount>0) {
                g.DrawPath(edge,hidden);
                line.DashStyle=DashStyle.Dash;g.DrawPath(line,hidden);line.DashStyle=DashStyle.Solid;
            }
            if(visible.PointCount>0){g.DrawPath(edge,visible);g.DrawPath(line,visible);}
            V goal=route.Goal.Value;
            if(Visible(goal)) {
                var p=Screen(goal);float r=(mini?6:9)*ui;
                g.DrawEllipse(edge,p.X-r,p.Y-r,r*2,r*2);g.DrawEllipse(line,p.X-r,p.Y-r,r*2,r*2);
            }
        }
    }
    static int Tint(int rgb,int shade)=>unchecked((int)0xff000000) |
        (((rgb>>16&255)*shade>>8)<<16) | (((rgb>>8&255)*shade>>8)<<8) | ((rgb&255)*shade>>8);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float Edge(V a,V b,int y)=>a.X+(b.X-a.X)*((y-a.Y)/(b.Y-a.Y));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Ceiling(float value) {
        int pixel=(int)value;
        return value>pixel?pixel+1:pixel;
    }
    static int Mix(int a,int b)=>unchecked((int)0xff000000) | (((a&0xfefefe)+(b&0xfefefe))>>1);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool Inside(V v) {
        float x=v.X-center.X,y=v.Y-center.Y,z=v.Z-center.Z;
        return x*x+y*y<=Radius*Radius && z>=bottom && z<=top;
    }
    void DrawTriangle(V a,V b,V c,V normal,Surface material,float shallow=0,WaterMap ocean=null,bool uncut=true) {
        if(V.Dot(normal,eye)<=0)return;
        if((a.Z>center.Z+top && b.Z>center.Z+top && c.Z>center.Z+top) ||
           (a.Z<center.Z+bottom && b.Z<center.Z+bottom && c.Z<center.Z+bottom))return;
        bool solid=uncut && shallow==0 && Inside(a) && Inside(b) && Inside(c);
        Raster(Project(a),Project(b),Project(c),normal,material,solid,false,shallow,ocean);
    }
    void Raster(V a,V b,V c,V normal,Surface material,bool solid,bool walk,float shallow=0,WaterMap ocean=null,bool local=false,bool passage=false) {
        if((a.X<0 && b.X<0 && c.X<0) || (a.X>=width && b.X>=width && c.X>=width))return;
        if((a.Y<0 && b.Y<0 && c.Y<0) || (a.Y>=height && b.Y>=height && c.Y>=height))return;
        if(a.Y>b.Y)(a,b)=(b,a);
        if(b.Y>c.Y)(b,c)=(c,b);
        if(a.Y>b.Y)(a,b)=(b,a);
        int first=Math.Max(0,Ceiling(a.Y)),end=Math.Min(height,Ceiling(c.Y));
        if(first>=end)return;
        V u=b-a,v=c-a;
        float area=u.X*v.Y-u.Y*v.X;
        if(Math.Abs(area)<.001f)return;
        float zx=(u.Z*v.Y-v.Z*u.Y)/area,zy=(u.X*v.Z-v.X*u.Z)/area;
        float zmid=(a.Z+b.Z+c.Z)/3;
        int color,shoal=0;
        if(walk)color=Tint(0xfff4c4,(int)Math.Max(90,256-9*Math.Abs(zmid)));
        else {
            int band=TerrainInk.Depth(zmid,false);
            int light=(int)(126+50*Math.Max(0,normal.Z)+112*Math.Max(0,V.Dot(normal,Light)));
            color=Tint(TerrainInk.Fill(material,band).ToArgb(),light);
            if(normal.Z<.55f)color=Mix(color,Tint(0x47616e,light));
            if(shallow>0)shoal=TerrainInk.Fill(Surface.Water,band).ToArgb();
        }
        float unit=1/scale,dx=width*.5f,dy=height*.5f;
        for(int y=first;y<end;y++) {
            float l=Edge(a,c,y),r=y<b.Y?Edge(a,b,y):Edge(b,c,y);
            if(l>r)(l,r)=(r,l);
            int start=Math.Max(0,Ceiling(l)),stop=Math.Min(width,Ceiling(r));
            if(start>=stop)continue;
            float z=a.Z+(start-a.X)*zx+(y-a.Y)*zy;
            int row=y*width;
            // The cylinder is convex. Interior terrain needs just a depth
            // test, with no world-space reconstruction per pixel.
            if(solid) {
                for(int i=row+start;i<row+stop;i++,z+=zx) {
                    float h=z+bias;
                    if(h<depth[i])continue;
                    pixels[i]=color;depth[i]=h;
                }
                continue;
            }
            if(walk) {
                for(int x=start;x<stop;x++,z+=zx) {
                    if(z<bottom || z>top)continue;
                    int i=row+x;
                    float h=z+bias;
                    if(depth[i]>0 && Math.Abs(depth[i]-h)<.65f)pixels[i]=Mix(pixels[i],color);
                    else if((local && depth[i]<h-.65f) ||
                            (section!=null && depth[i]==0 && Math.Abs(z)<=Floors.Headroom)) {
                        // A separate landing may have no collision mesh at all.
                        // Only the connected floor can replace an existing surface.
                        float across=(x-dx)*unit,along=((y-dy)*unit-down.Z*z)/rise;
                        if(across*across+along*along>Radius*Radius ||
                           center.Z+z>section.At(center.X+right.X*across-right.Y*along,center.Y+right.Y*across+right.X*along))continue;
                        pixels[i]=Mix(color,0x526f80);depth[i]=h;
                        HasTerrain=true;
                        if(ShowPassages)passages[i]=0;
                    }
                    else if(passage && Math.Abs(z)<=Floors.Headroom && PassageInReach(x,y,z,depth[i]-h)) {
                        float across=(x-dx)*unit,along=((y-dy)*unit-down.Z*z)/rise;
                        if(across*across+along*along<=Radius*Radius)
                            passages[i]=Math.Abs(z)<=6?(byte)2:Math.Max(passages[i],(byte)1);
                    }
                    else if(reveal>0 && Math.Abs(z-actor.Z)<1.8f && depth[i]>h+1.2f &&
                        (x-actor.X)*(x-actor.X)+(y-actor.Y)*(y-actor.Y)<reveal)
                        pixels[i]=Mix(pixels[i],color);
                }
                continue;
            }
            float sy=(y-dy)*unit;
            if(zx==0 && shallow>0) {
                // A level water surface has one depth and one radial interval per scanline.
                if(z<bottom || z>top)continue;
                float h=z+bias,forward=(sy-down.Z*z)/rise,sq=forward*forward;
                int radius2=Radius*Radius;
                if(sq>radius2)continue;
                float edge=Math.Max(dx-start,stop-1-dx)*unit;
                bool entire=edge*edge+sq<=radius2;
                for(int x=start;x<stop;x++) {
                    int i=row+x;
                    float gap=h-depth[i];
                    if(gap<.001f)continue;
                    float sx=(x-dx)*unit;
                    if(!entire && sx*sx+sq>radius2)continue;
                    bool wade=depth[i]>0 && (gap<=shallow || (ocean!=null && gap<=WaterMap.PavingDepth &&
                        ocean.Paving(center.X+right.X*sx-right.Y*forward,center.Y+right.Y*sx+right.X*forward)));
                    pixels[i]=wade?shoal:color;
                    if(ShowPassages)passages[i]=0;
                    depth[i]=h;
                }
                continue;
            }
            for(int x=start;x<stop;x++,z+=zx) {
                int i=row+x;
                float h=z+bias;
                if(z<bottom || z>top || h<depth[i])continue;
                if(shallow>0 && h-depth[i]<.001f)continue;
                float sx=(x-dx)*unit,forward=(sy-down.Z*z)/rise;
                if(sx*sx+forward*forward>Radius*Radius)continue;
                if(section!=null && shallow==0 && center.Z+z>section.At(center.X+right.X*sx-right.Y*forward,
                    center.Y+right.Y*sx+right.X*forward))continue;
                float gap=h-depth[i];
                bool shallowWater=depth[i]>0 && shallow>0 && (gap<=shallow || (ocean!=null && gap<=WaterMap.PavingDepth &&
                    ocean.Paving(center.X+right.X*sx-right.Y*forward,center.Y+right.Y*sx+right.X*forward)));
                pixels[i]=shallowWater?shoal:color;
                if(ShowPassages)passages[i]=0;
                depth[i]=h;
            }
        }
    }
    void Highlight(Route route) {
        void Floor(Face f,bool local,bool passage=false) {
            var p=f.Corners;
            V a=Project(p[0]),b=Project(p[1]);
            for(int k=2;k<p.Length;k++) {
                var c=Project(p[k]);
                if(!(a.Z<bottom && b.Z<bottom && c.Z<bottom || a.Z>top && b.Z>top && c.Z>top))
                    Raster(a,b,c,V.UnitZ,f.Material,false,true,local:local,passage:passage);
                b=c;
            }
        }
        // Orbit and sub-cell moves reuse the same navigation faces, in draw order.
        var range=(route.World,World.Cells(center.X,center.Y,Radius,Radius),center.Z,bottom,top,section);
        if(roadRange!=range) {
            roads.Clear();
            foreach(int i in route.World.Near(center.X,center.Y,Radius,Radius)) {
                var f=route.World.Ground[i];
                bool below=true,above=true;
                foreach(var v in f.Corners) {
                    float z=v.Z-center.Z;
                    if(z>=bottom)below=false;
                    if(z<=top)above=false;
                    if(!below && !above){roads.Add((f,section!=null && section.Contains(f),faces.Passages.Contains(f)));break;}
                }
            }
            roadRange=range;
        }
        foreach(var road in roads)Floor(road.face,road.local,ShowPassages && road.passage);
        if(current!=null && current.Intersects(center,Radius,Radius))foreach(var f in current.Tops)Floor(f,false);
    }
    int PassageSpan=>Math.Max(1,(int)(scale*.45f));
    bool PassageVisible(int i,int span) {
        // A sliver at the edge of a post is too narrow to describe a passage.
        int rows=span*width;
        return (passages[i-span]!=0 || passages[i+span]!=0) && (passages[i-rows]!=0 || passages[i+rows]!=0);
    }
    bool PassagePixel(int i,int span) {
        if(!PassageVisible(i,span))return false;
        bool edge=passages[i-1]==0 || passages[i+1]==0 || passages[i-width]==0 || passages[i+width]==0;
        int tint=edge?unchecked((int)0xffa6dfff):Mix(pixels[i],0x467fa8);
        pixels[i]=passages[i]==2?tint:Mix(pixels[i],tint);
        return true;
    }
    void Outline() {
        // Highlight the near lip of a drop. Ignore the normal gradient of a slope.
        float step=Math.Max(.8f,1.4f/scale),margin=1.5f/scale;
        int span=PassageSpan;
        for(int y=1;y<height-1;y++) {
            int row=y*width,end=row+width-1;
            int sample=y<span || height-y<=span?1:span;
            int left=row+sample,rightEdge=end+1-sample;
            for(int i=row+1;i<end;i++) {
                // Trace the union of hidden navigation faces without cutting
                // the walls or changing the depth used by the gold route.
                if(ShowPassages && passages[i]!=0 && PassagePixel(i,i<left || i>=rightEdge?1:sample))continue;
                float z=depth[i];
                if(z==0)continue;
                float low=z-step;
                if(depth[i-1]>=low && depth[i+1]>=low && depth[i-width]>=low && depth[i+width]>=low)continue;
                // A cut through masonry isn't a ledge. Keep the strong outline
                // for actual drops, not the open ends of a sliced wall.
                if(section!=null) {
                    float h=z-bias;
                    if(h<=bottom+margin || h>=top-margin)continue;
                    float sx=(i-row-width*.5f)/scale,forward=((y-height*.5f)/scale-down.Z*h)/rise;
                    if(sx*sx+forward*forward>=Radius*Radius)continue;
                    if(center.Z+h+margin>=section.At(center.X+right.X*sx-right.Y*forward,
                        center.Y+right.Y*sx+right.X*forward))continue;
                }
                pixels[i]=Mix(pixels[i],0xbed0ca);
            }
        }
    }
    // Box-filter the 2x mini in place only when it changes. Depth stays at
    // full resolution so the live route can still test for occlusion.
    void ReduceMini() {
        int Average(int a,int b)=>(a&b)+(((a^b)>>1)&0x7f7f7f7f);
        int dst=0;
        for(int y=0;y<height;y+=2) {
            int end=(y+1)*width;
            for(int i=y*width;i<end;i+=2)
                pixels[dst++]=Average(Average(pixels[i],pixels[i+1]),Average(pixels[i+width],pixels[i+width+1]));
        }
    }
    public void Draw(Graphics g,Route route,Size size,V point,V horizontal,V vertical,float magnification,V player,int radius,bool mini=false,bool moving=false,bool only=false) {
        viewport=size;focus=point;zoom=magnification;
        bool auto=Range.Automatic || only;
        // The flat map shows the whole dungeon. Keep the 3D cut within both
        // its fixed boundaries and the vertical reach of the floor section.
        var region=Range.Automatic?Floors.UndergroundRange(player):null;
        LocalRange=region.HasValue && !only;
        float floor=auto?point.Z-Below:Range.Low;
        if(region.HasValue)floor=Math.Max(region.Value.low,(float)Math.Floor(player.Z-Below));
        float readLow=floor;
        if(!mini && !only) {
            // The far corners at water level can lie well outside the circle at
            // the player's feet. Include their horizontal displacement at this pitch.
            float baseZ=floor;
            if(!region.HasValue) {
                baseZ=route.WaterBelow(point);
                // Only the open sea is a reliable distant horizon.
                if(!route.World.Water.AboveOcean(point))baseZ=Math.Max(baseZ,point.Z-radius);
                baseZ=Math.Max(baseZ,Range.Min);
                if(auto)floor=Math.Min(floor,baseZ);
            }
            float drop=Math.Max(0,point.Z-Math.Max(floor,baseZ));
            float across=size.Width*.5f/zoom;
            float halfHeight=size.Height*.5f/zoom;
            float tilt=Math.Abs(vertical.Z),slope=V.Cross(horizontal,vertical).Z;
            float along=(halfHeight+drop*tilt)/slope;
            radius=Math.Min(MaxRadius,Math.Max(radius,(int)Math.Ceiling(Math.Sqrt(across*across+along*along))));
            // At the back of the cylinder even the deepest visible point must
            // project above the bottom edge. Skip lower, off-screen storeys.
            readLow=tilt>0?Math.Max(floor,point.Z-(halfHeight+radius*slope)/tilt):floor;
        }
        radius=Prepare(route,focus,radius,readLow,auto?point.Z+Above:Range.High);
        if(Range.Automatic) {
            float roof=region.HasValue?Math.Min(region.Value.high,player.Z+Floors.Headroom):Roof(player);
            RoofCut=!region.HasValue && roof<float.PositiveInfinity;
            Range.Follow3D(player,floor,roof);
        }
        float low=only?-Floors.SameFloor:floor-point.Z;
        float high=only?Floors.SameFloor:Range.High==Range.Max?float.PositiveInfinity:Range.High-point.Z;
        if(!Range.Automatic || only) {
            dirty|=section!=null;section=null;coverageMask=null;
        } else {
            if(section==null || !section.Fits(point,player,radius,point.Z+low,route.Terrain)) {
                section=new FloorSection(route,point,player,radius,point.Z+low,section);
                coverageMask=null;
                dirty=true;
            }
            // A low lintel above the player mustn't cut off a rising staircase.
            if(!LocalRange && Range.IncludeLanding(section.Peak))high=Range.High-point.Z;
        }
        // Keep text, icons and routes sharp during a drag or while zooming
        // into a new mesh. The next completed frame restores the full detail.
        double area=(double)size.Width*size.Height;
        int budget=moving || Loading?524288:3000000;
        float factor=mini?2:Math.Min(1,(float)Math.Sqrt(budget/area));
        int w=(int)Math.Ceiling(size.Width*factor),h=(int)Math.Ceiling(size.Height*factor);
        // Translate the north-up mini between terrain updates. Symbols and
        // routes always use the live position, even for subpixel movements.
        V d=focus-center;
        if(dirty || Radius!=radius || width!=w || height!=h || d.Z!=0 || d.LengthSquared()>(mini?4:0) || right!=horizontal ||
            (!mini && actor!=Project(player)) ||
            down!=vertical || scale!=zoom*factor || bottom!=low || top!=high) {
            center=focus;right=horizontal;down=vertical;scale=zoom*factor;bottom=low;top=high;Radius=radius;
            bias=1+Math.Max(Below,-low);
            width=w;height=h;HasTerrain=Count>0;
            if(faces==null)return;
            eye=V.Cross(right,down);rise=eye.Z;
            int length=width*height;
            if(pixels==null || pixels.Length<length || (mini && pixels.Length>4*length)) {
                pixels=new int[length];depth=new float[length];
            }
            if(ShowPassages) {
                if(passages==null || passages.Length!=pixels.Length)passages=new byte[pixels.Length];
                else Array.Clear(passages,0,length);
            } else passages=null;
            if(Hardware && faces.Count>0) {
                try {gpu.Draw(faces,width,height,center,right,down,scale,Radius,low,high,bias,pixels,depth,mini,section);}
                catch(Exception e) when(GraphicsFailure(e)) {GraphicsError=e.Message;gpu.Dispose();gpu=null;}
            }
            if(!Hardware || faces.Count==0) {
                Array.Clear(pixels,0,length);Array.Clear(depth,0,length);
                if(section!=null && coverageMask==null)coverageMask=section.Classify(faces);
                for(int i=0;i<faces.Count;i++) {
                    if(coverageMask!=null && coverageMask[i]<0)continue;
                    ref var f=ref faces.Data[i];
                    DrawTriangle(f.A,f.B,f.C,f.Normal,f.Material,uncut:coverageMask==null || coverageMask[i]>0);
                }
            }
            // Only reveal the underlying path when the player's actual ray
            // hits foreground geometry. Keep every wall pixel and its depth.
            actor=Project(player);
            reveal=Behind(player)?16*scale*scale:0;
            Highlight(route);
            var water=route.World.Water;
            var range=water.Range(center.Z+low,auto?Math.Min(center.Z+high,water.Ceiling(center.Z)):center.Z+high,center.Z,auto,center);
            var selection=(water,center,Radius,range.bottom,range.top);
            if(waterRange!=selection) {
                lakes.Clear();
                if(range.bottom<=range.top)water.Collect(lakes,center,Radius,Radius,range.bottom,range.top);
                waterRange=selection;
            }
            foreach(var patch in lakes) {
                var f=patch.face;var v=f.Corners;
                var sea=water.Ocean(f.Center.Z)?water:null;
                float shallow=WaterMap.Shallow;
                if(sea==null) {
                    var column=water.ColumnAt(f.Center,range.bottom,range.top);
                    shallow=Math.Max(shallow,column.level-column.bottom);
                }
                for(int i=2;i<v.Length;i++)DrawTriangle(v[0],v[i-1],v[i],V.UnitZ,Surface.DeepWater,shallow,sea);
            }
            Outline();
            if(mini)ReduceMini();
            dirty=false;
        }
        if(faces==null)return;
        var handle=GCHandle.Alloc(pixels,GCHandleType.Pinned);
        try {
            int wImage=mini?size.Width:width,hImage=mini?size.Height:height;
            using(var image=new Bitmap(wImage,hImage,wImage*4,PixelFormat.Format32bppPArgb,handle.AddrOfPinnedObject())) {
                if(mini || factor==1) {
                    V shift=center-focus;
                    g.DrawImageUnscaled(image,(int)Math.Round(V.Dot(shift,right)*zoom),(int)Math.Round(V.Dot(shift,down)*zoom));
                } else {
                    g.InterpolationMode=InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode=PixelOffsetMode.Half;
                    g.DrawImage(image,0,0,size.Width,size.Height);
                }
            }
        } finally {handle.Free();}
    }
}
}
