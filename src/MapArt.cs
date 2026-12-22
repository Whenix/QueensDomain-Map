using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
namespace QueensMap {
using V=Vector3;
// Both maps share these values. Center, zoom, height and bitmap caches belong to each camera.
sealed class MapViewState {
    public readonly PlayerProgress Progress;
    public readonly Floors Stack=new Floors();
    public Pose Player;
    public bool Live,ThisFloorOnly,MiniNoSpoilers;
    public ItemGroup Items;
    public MapViewState(PlayerProgress progress){Progress=progress;}
}

sealed class MapArt : IDisposable {
    public static readonly Color CrystalBlue=Color.FromArgb(187,230,244), Purple=Color.FromArgb(206,177,242),
        Gold=Color.FromArgb(239,199,126), White=Color.FromArgb(240,235,215),
        Coral=Color.FromArgb(255,144,113), Sea=Color.FromArgb(18,28,29),
        Green=Color.FromArgb(110,226,187), Jade=Color.FromArgb(93,222,170),
        Muted=Color.FromArgb(168,183,171), Ink=Color.FromArgb(10,17,18);
    static readonly Font Caption=new Font("Microsoft YaHei UI",13,FontStyle.Regular,GraphicsUnit.Pixel);
    static readonly Font Bold=new Font("Microsoft YaHei UI",14,FontStyle.Bold,GraphicsUnit.Pixel);
    public static readonly Font Tiny=new Font("Microsoft YaHei UI",11,FontStyle.Bold,GraphicsUnit.Pixel);
    public readonly World World;
    public readonly Trail Trail;
    public readonly Route Route;
    public readonly MapViewState View;
    public PlayerProgress Progress=>View.Progress;
    public Floors Stack=>View.Stack;
    public Pose Player {get=>View.Player;set=>View.Player=value;}
    public bool Live {get=>View.Live;set=>View.Live=value;}
    public bool ThisFloorOnly {get=>View.ThisFloorOnly;set=>View.ThisFloorOnly=value;}
    public ItemGroup Items {get=>View.Items;set=>View.Items=value;}
    public float FloorZ;
    public DepthRange Depth;
    public Passage PassagePreview;
    public bool WorldView;
    public bool LimitToFloor=>ThisFloorOnly && !WorldView;
    (float low,float high) miniRange=(float.MinValue,float.MaxValue);
    (float bottom,float top) waterRange,lastWater;
    public float Lower=>Mini?miniRange.low:Depth==null || Depth.Low==Depth.Min?float.MinValue:Depth.Low;
    public float Upper=>Mini?miniRange.high:Depth==null?World.Water.Ceiling(FloorZ):Depth.High==Depth.Max?float.MaxValue:Depth.High;
    public float FocusZ=>Math.Max(Lower,Math.Min(Upper,FloorZ));
    bool VisibleAt(V p)=>p.Z>=Lower && p.Z<=Upper && Floors.Visible(p.Z-FocusZ,LimitToFloor) &&
        (p.Z+WaterMap.Shallow>=waterRange.top || p.Z>=WaterAt(p).bottom);
    // On the north platform a route can start below the displayed walkways.
    bool RouteVisible(V p)=>VisibleAt(p) || ((Mini || Depth?.Automatic==true) &&
        FloorZ<Lower && Math.Abs(p.Z-FloorZ)<=Floors.SameFloor);
    (float level,float bottom) WaterAt(V p)=>World.Water.ColumnAt(p,waterRange.bottom,waterRange.top);
    public V? Target(Point pixel) {
        var mark=Hit(pixel);
        if(mark!=null)return mark.Point;
        var p=Position(pixel);
        var water=WaterAt(p);
        if(water.level!=float.MinValue) {
            var face=Route.SurfaceAt(p,LimitToFloor,Lower,Upper);
            if(face==null)return null;
            float floor=WaterMap.HeightAt(face,p);
            if(floor<water.bottom || !Floors.Visible(floor-FocusZ,LimitToFloor))return null;
            return new V(p.X,p.Y,floor);
        }
        // When looking over the water, a blank part of the player's own
        // platform must not snap to a path on the cliff above it.
        if((Mini || Depth?.Automatic==true) && FloorZ<Lower && !LimitToFloor) {
            var feet=new V(p.X,p.Y,FloorZ);
            if(Floors.NorthPlatform(feet) && Route.SurfaceAt(p,false,Lower,Upper)==null) {
                float low=FloorZ-Floors.SameFloor;
                var platform=Route.SurfaceAt(feet,true,low,Lower);
                if(platform!=null && platform.Center.Z>=World.Water.ColumnAt(feet,low,Lower).bottom)
                    return new V(p.X,p.Y,platform.Center.Z);
            }
        }
        var target=Route.Snap(p,LimitToFloor,Lower,Upper);
        return VisibleAt(target)?target:(V?)null;
    }
    public V Center;
    public UiScale Ui;
    Size UiSize=>Ui.Units(Size);
    // Scale is native pixels per metre. Zoom is independent of the game resolution.
    public float Scale;
    public float Zoom {get=>Scale/Ui.Factor;set=>Scale=value*Ui.Factor;}
    public Size Size;
    public bool Mini;
    public List<(PointF pixel,Landmark mark)> Hits=new List<(PointF,Landmark)>();
    readonly List<RectangleF> labels=new List<RectangleF>();
    static readonly int[] LabelOffsets={-25,25,-49,49};
    readonly HashSet<string> areas=new HashSet<string>();
    readonly HashSet<(V point,string activator)> walls=new HashSet<(V,string)>();
    readonly PointF[] stroke=new PointF[256];
    readonly List<PointF> simplified=new List<PointF>(256);
    sealed class Band {
        public readonly TerrainInk Ink=new TerrainInk();
        public readonly List<(Face face,Surface paint)>[] Layers=Enumerable.Range(0,TerrainInk.Steps+1).Select(i=>new List<(Face,Surface)>()).ToArray();
        public readonly PointF[][] Shapes=Enumerable.Range(0,7).Select(n=>new PointF[n]).ToArray();
        public Bitmap Image;
    }
    readonly Band[] bands;
    readonly int[] cuts;
    int[] rows;
    Bitmap backdrop,trailLayer;
    TrailTiles miniTrail;
    public int TilesPainted {get;private set;}
    const int ParallelTrailPoints=8192;
    int cachedCount,cachedRevision,panMargin;
    float checkedFloor,safeDelta;
    V anchor,trailAnchor;
    float lastFloor,lastScale,lastUi,lastLower,lastUpper;
    bool lastMode,lastWorld,wholeTrail;
    Dekanima lastTerrain;
    public void DiscardFrame() {
        Hits.Clear();
        backdrop?.Dispose();trailLayer?.Dispose();backdrop=trailLayer=null;cachedCount=0;
        wholeTrail=false;
        foreach(var band in bands){band.Image?.Dispose();band.Image=null;}
    }
    public void Dispose(){
        DiscardFrame();
        miniTrail?.Dispose();miniTrail=null;
        foreach(var band in bands)band.Ink.Dispose();
    }
    public MapArt(World w,Trail trail,Route route,bool mini,MapViewState view=null) {
        World=w;Trail=trail;Route=route;Mini=mini;
        View=view??new MapViewState(new PlayerProgress());
        int count=mini?1:Math.Min(4,Math.Max(1,Environment.ProcessorCount/2));
        bands=Enumerable.Range(0,count).Select(i=>new Band()).ToArray();
        cuts=new int[count+1];
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public PointF Screen(V p)=>new PointF(Size.Width*.5f+(p.X-Center.X)*Scale, Size.Height*.5f+(p.Y-Center.Y)*Scale);
    public V Position(Point p)=>new V((p.X-Size.Width*.5f)/Scale+Center.X,(p.Y-Size.Height*.5f)/Scale+Center.Y,FocusZ);
    bool Inside(PointF p,int margin=0)=>p.X>=-margin && p.Y>=-margin && p.X<=Size.Width+margin && p.Y<=Size.Height+margin;
    public Landmark Hit(Point p,bool spatial=false) {
        var mouse=Ui.Units((PointF)p);
        Landmark selected=null;
        double best=double.MaxValue;
        foreach(var (pixel,mark) in Hits) {
            double dx=pixel.X-mouse.X,dy=pixel.Y-mouse.Y;
            if(Math.Abs(dx)>=13 || Math.Abs(dy)>=13)continue;
            double distance=dx*dx+dy*dy;
            // 3D hits already belong to the visible frame and have their own depth range.
            if(distance>=best || (!spatial && !VisibleAt(mark.Point) && !LiftHint(mark,FloorZ,null)))continue;
            selected=mark;best=distance;
            if(best==0)break;
        }
        return selected;
    }
    public string Describe(Landmark mark) {
        string state=mark.Kind==Kind.Crystal || mark.Kind==Kind.Gate ? Progress.Seen(mark)?"  ·  已到访":"  ·  未到访":"";
        float dz=mark.Point.Z-Stack.Height;
        string level=Math.Abs(dz)>Floors.SameFloor?$"  {(dz>0?"↑":"↓")}{Math.Abs(dz):F0} m":"";
        return $"{Progress.Title(mark)}{state}{level}     高度 {mark.Point.Z:F0} m     直线距离 {V.Distance(Player.Point,mark.Point):F0} m";
    }
    public static void Text(Graphics g,string label,float x,float y,Color c,Font font=null,bool box=false,SizeF? measured=null) {
        if(font==null)font=Caption;
        var sz=measured??g.MeasureString(label,font);
        float a=(float)Math.Round(x-sz.Width*.5f),b=(float)Math.Round(y-sz.Height*.5f);
        if(box){using(var bg=new SolidBrush(Color.FromArgb(230,Ink)))g.FillRectangle(bg,a-4,b-2,sz.Width+8,sz.Height+4);}
        using(var pen=new SolidBrush(c))g.DrawString(label,font,pen,a,b);
    }
    bool TrailMatches(bool floorChanged) {
        int added=Trail.Samples.Count-cachedCount;
        if(cachedCount==0 || cachedRevision!=Trail.Revision || added<0 || added>=256)return false;
        if(!floorChanged)return true;
        if(!Mini)return false;
        if(lastMode==ThisFloorOnly && Math.Abs(FloorZ-checkedFloor)<safeDelta)return true;
        // Until the nearest height threshold is crossed, every cached segment keeps its style.
        float margin=float.MaxValue;
        for(int i=0;i<cachedCount;i++) {
            var p=Trail.Samples[i];
            if(p==V.Zero)continue;
            float dz=p.Z-FloorZ;
            if(Floors.Layer(p.Z-lastFloor,lastMode)!=Floors.Layer(dz,ThisFloorOnly))return false;
            margin=Math.Min(margin,Math.Abs(Math.Abs(dz)-Floors.SameFloor));
        }
        checkedFloor=FloorZ;safeDelta=margin;
        return true;
    }
    int CachedGround(Graphics g,bool cacheTrail) {
        bool rangeChanged=lastUi!=Ui.Factor || lastLower!=Lower || lastUpper!=Upper || lastWater!=waterRange || lastTerrain!=Route.Terrain;
        bool floorChanged=rangeChanged || lastFloor!=FloorZ || lastMode!=LimitToFloor || lastWorld!=WorldView;
        var state=g.Save();
        try {
            // Only the oversampled minimap needs its scale removed. Keep the HUD sidebar offset.
            if(Mini)g.ResetTransform();
            bool redrawTrail=cacheTrail?rangeChanged || !TrailMatches(floorChanged):cachedCount!=0;
            g.CompositingMode=CompositingMode.SourceCopy;
            var offset=Mini && cacheTrail?PrepareMini(floorChanged,redrawTrail):
                PrepareBackdrop(floorChanged || (!Mini && redrawTrail),!Mini && cacheTrail);
            g.DrawImageUnscaled(backdrop,offset);
            if(Mini && cacheTrail) {
                g.CompositingMode=CompositingMode.SourceOver;
                miniTrail.Draw(g);
            } else if(trailLayer!=null && (!cacheTrail || Trail.Samples.Count<ParallelTrailPoints)) {
                trailLayer.Dispose();trailLayer=null;
            }
            if(!cacheTrail) {
                cachedCount=0;
                miniTrail?.Dispose();miniTrail=null;
            }
        } finally {g.Restore(state);}
        lastUi=Ui.Factor;lastScale=Scale;lastFloor=FloorZ;lastMode=LimitToFloor;lastWorld=WorldView;
        lastLower=Lower;lastUpper=Upper;lastWater=waterRange;lastTerrain=Route.Terrain;
        return cacheTrail?cachedCount-1:0;
    }
    Point PrepareMini(bool floorChanged,bool redraw) {
        if(miniTrail==null || miniTrail.Size!=Size || miniTrail.Weight!=Ui.Factor) {
            miniTrail?.Dispose();
            miniTrail=new TrailTiles(Size,Ui.Factor);
            redraw=true;
        }
        if(redraw || lastScale!=Scale) {
            miniTrail.Reset();
            trailAnchor=Center;
            ProjectLines(Trail.Samples,false,0,0,clip:false,emit:miniTrail.Add);
            RememberTrail();
        }
        int dx=(int)Math.Round((trailAnchor.X-Center.X)*Scale*2);
        int dy=(int)Math.Round((trailAnchor.Y-Center.Y)*Scale*2);
        int count=miniTrail.Plan(dx,dy);
        TilesPainted=count;
        if(count==0)return PrepareBackdrop(floorChanged,false);
        // Each worker writes a separate bitmap. Only the caller composites the finished layers.
        Point offset=default;
        Parallel.For(0,count+1,i=>{
            if(i==0)offset=PrepareBackdrop(floorChanged,false);
            else miniTrail.Paint(i-1);
        });
        return offset;
    }
    Point PrepareBackdrop(bool redraw,bool trail) {
        int factor=Mini?2:1,margin=Mini?32:96;
        var padded=new Size(Size.Width+2*margin,Size.Height+2*margin);
        int width=padded.Width*factor,height=padded.Height*factor;
        if(backdrop==null || backdrop.Width!=width || backdrop.Height!=height) {
            backdrop?.Dispose();
            backdrop=new Bitmap(width,height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            redraw=true;
        }
        int dx=(int)Math.Round((anchor.X-Center.X)*Scale*factor);
        int dy=(int)Math.Round((anchor.Y-Center.Y)*Scale*factor);
        redraw|=lastScale!=Scale;
        int limit=Mini?margin*factor:panMargin;
        if(redraw || Math.Abs(dx)>limit || Math.Abs(dy)>limit) {
            // Reuse the bitmap across zooms. Fill its full border only once the user pans.
            if(!Mini)panMargin=redraw?(Scale<2?24:48):margin;
            var size=Size;
            Size=padded;
            try {
                using(var ink=Graphics.FromImage(backdrop)) {
                    ink.ScaleTransform(factor,factor);
                    int inset=Mini?0:margin-panMargin;
                    if(trail && Trail.Samples.Count>=ParallelTrailPoints) {
                        DrawWithLongTrail(ink,inset,redraw);
                    } else {
                        DrawGround(ink,inset);
                        if(trail)PaintTrail(ink,false,inset);
                    }
                }
            } finally {Size=size;}
            anchor=Center;dx=dy=0;
        }
        return new Point(dx-factor*margin,dy-factor*margin);
    }
    void PaintTrail(Graphics ink,bool transparent,int inset) {
        ink.SmoothingMode=SmoothingMode.AntiAlias;
        if(transparent)ink.Clear(Color.Transparent);
        // A complete prefix can scroll past the bitmap margin. New points are drawn separately.
        bool complete=Lines(ink,Trail.Samples,false,inset:inset);
        wholeTrail=transparent && complete;
        RememberTrail();
    }
    void RememberTrail() {
        cachedCount=Trail.Samples.Count;cachedRevision=Trail.Revision;safeDelta=0;
    }
    void DrawWithLongTrail(Graphics ink,int inset,bool redraw) {
        if(!redraw && wholeTrail)DrawGround(ink,inset);
        else Parallel.Invoke(()=>DrawGround(ink,inset),()=>{
            if(trailLayer==null || trailLayer.Size!=Size) {
                trailLayer?.Dispose();
                trailLayer=new Bitmap(Size.Width,Size.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            }
            using(var path=Graphics.FromImage(trailLayer))PaintTrail(path,true,inset);
            trailAnchor=Center;
        });
        // Composite once per ground update.
        int dx=(int)Math.Round((trailAnchor.X-Center.X)*Scale);
        int dy=(int)Math.Round((trailAnchor.Y-Center.Y)*Scale);
        ink.DrawImageUnscaled(trailLayer,dx,dy);
    }
    // Split wide views by face count. Equal heights can leave most workers drawing empty sea.
    void SplitBands(int inset) {
        for(int i=0;i<=bands.Length;i++)cuts[i]=Size.Height*i/bands.Length;
        float half=(Size.Width*.5f-inset)/Scale;
        if(!World.FullScan(half,(Size.Height*.5f-inset)/Scale))return;
        if(rows==null || rows.Length!=Size.Height)rows=new int[Size.Height];
        else Array.Clear(rows,0,rows.Length);
        float left=Center.X-half,right=Center.X+half,low=Lower,high=Upper;
        int total=0;
        foreach(var b in World.Batches) {
            if(b.max.X<left || b.min.X>right || b.max.Z<low || b.min.Z>high)continue;
            int y=(int)(Size.Height*.5f+((b.min.Y+b.max.Y)*.5f-Center.Y)*Scale);
            if(y<inset || y>=Size.Height-inset)continue;
            rows[y]+=b.end-b.start;total+=b.end-b.start;
        }
        if(total==0)return;
        int sum=0,row=0;
        for(int i=1;i<bands.Length;i++) {
            while(row<rows.Length && sum<total*i/bands.Length)sum+=rows[row++];
            cuts[i]=Math.Min(Size.Height-bands.Length+i,Math.Max(cuts[i-1]+1,row));
        }
    }
    void DrawGround(Graphics g,int inset) {
        // When the strips overlap most of their neighbours a single pass is cheaper.
        if(Mini || bands.Length==1 || Size.Height-2*inset<bands.Length*Math.Max(1,2*World.MaxFaceSpanY*Scale)) {
            Ground(g,bands[0],inset,0,Size.Height);
            return;
        }
        SplitBands(inset);
        // Each strip has its own GDI objects. Keep the same projection and paint order across seams.
        Parallel.For(0,bands.Length,i=>{
            var band=bands[i];
            int height=cuts[i+1]-cuts[i];
            // Reuse nearby sizes while dragging, but release oversized strips after a large shift.
            int capacity=(height+31)/32*32;
            if(band.Image==null || band.Image.Width!=Size.Width || band.Image.Height<height || band.Image.Height>2*capacity) {
                band.Image?.Dispose();
                band.Image=new Bitmap(Size.Width,capacity,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            }
            using(var part=Graphics.FromImage(band.Image))Ground(part,band,inset,cuts[i],cuts[i+1]);
        });
        g.CompositingMode=CompositingMode.SourceCopy;
        for(int i=0;i<bands.Length;i++)
            g.DrawImageUnscaledAndClipped(bands[i].Image,new Rectangle(0,cuts[i],Size.Width,cuts[i+1]-cuts[i]));
        g.CompositingMode=CompositingMode.SourceOver;
    }
    void Ground(Graphics g,Band band,int inset,int top,int bottom) {
        var layers=band.Layers;var terrain=band.Ink;
        g.Clear(Sea);
        g.SmoothingMode=SmoothingMode.None;
        foreach(var layer in layers)layer.Clear();
        float w=(Size.Width*.5f-inset)/Scale,h=(Size.Height*.5f-inset)/Scale;
        bool detail=Zoom>TerrainInk.DetailZoom;
        float low=Lower,high=Upper,focus=FocusZ;
        float pad=2/Scale,xLimit=w+pad;
        float first=Center.Y+(Math.Max(inset,top)-Size.Height*.5f)/Scale-pad;
        float last=Center.Y+(Math.Min(Size.Height-inset,bottom)-Size.Height*.5f)/Scale+pad;
        if(first>=last)return;
        var middle=new V(Center.X,(first+last)*.5f,Center.Z);
        if(waterRange.top!=float.MinValue)
            World.Water.Collect(layers[TerrainInk.Steps],middle,w,(last-first)*.5f,waterRange.bottom,waterRange.top);
        float from=first-World.MaxFaceSpanY,to=last+World.MaxFaceSpanY;
        void Add(Face f,bool walkable) {
            if(f.Center.Y<from || f.Center.Y>to)return;
            if(f.Center.Z<low || f.Center.Z>high)return;
            if(Math.Abs(f.Center.X-Center.X)>xLimit || f.Center.Y<first || f.Center.Y>last) {
                var min=f.Center;var max=f.Center;
                foreach(var v in f.Corners){min=V.Min(min,v);max=V.Max(max,v);}
                if(max.X<Center.X-xLimit || min.X>Center.X+xLimit || max.Y<first || min.Y>last)return;
            }
            var layer=layers[TerrainInk.Depth(f.Center.Z-focus,LimitToFloor)];
            if(f.Center.Z<=waterRange.top || (walkable && Crosses(f,waterRange.top))) {
                var water=WaterAt(f.Center);
                if(water.level!=float.MinValue) {
                    if(walkable){WaterMap.Shore(layer,f,water,low,high);return;}
                    if(f.Center.Z<water.bottom)return;
                }
            }
            layer.Add((f,f.Material));
        }
        bool Crosses(Face f,float z) {
            if(z==float.MinValue)return false;
            foreach(var v in f.Corners)if(v.Z<z)return true;
            return false;
        }
        // Full scans and spatial queries have different tie orders. Decide for the whole frame.
        if(World.FullScan(w,h)) {
            foreach(var b in World.Batches) {
                if(b.max.Y<first || b.min.Y>last || b.max.Z<low || b.min.Z>high ||
                   b.max.X<Center.X-xLimit || b.min.X>Center.X+xLimit)continue;
                bool walkable=b.faces==World.Ground;
                for(int i=b.start;i<b.end;i++)Add(b.faces[i],walkable);
            }
        } else {
            float half=Math.Min(h,(to-from)*.5f);
            float y=half<h?middle.Y:Center.Y;
            foreach(var f in World.NearMetal(Center.X,y,w,half))Add(f,false);
            foreach(int i in World.Near(Center.X,y,w,half))Add(World.Ground[i],true);
        }
        if(Route.Terrain!=null && Route.Terrain.Intersects(Center,w,h))
            foreach(var f in Route.Terrain.Tops)Add(f,false);
        int Shade(Face f,int k)=>f.Material==Surface.DeepWater?TerrainInk.Depth(f.Center.Z-focus,LimitToFloor):k;
        // Keep distant regions legible in the world view without changing which floor is on top.
        int shadeLimit=FloorZ<low || FloorZ>high?32:
            WorldView?(int)Math.Min(TerrainInk.Steps,32*Math.Max(1,Math.Pow(Zoom,4))):TerrainInk.Steps;
        using(var transform=g.Transform) {
            terrain.Begin(this,transform.Elements[0],top,shadeLimit);
            if(!Mini) {
                int count=0;
                foreach(var layer in layers)count+=layer.Count;
                terrain.Reserve(count,transform.IsIdentity?Size.Width:0,bottom-top);
            }
        }
        for(int k=layers.Length-1;k>=0;k--)
            foreach(var (f,paint) in layers[k])terrain.Add(f,paint,Shade(f,k));
        bool filled=terrain.Paint(g);
        if(!detail && filled)return;
        if(top!=0)g.TranslateTransform(0,-top);
        g.SmoothingMode=Mini?SmoothingMode.None:SmoothingMode.AntiAlias;
        for(int k=filled?TerrainInk.EdgeCount-1:layers.Length-1;k>=0;k--) {
            foreach(var (f,paint) in layers[k]) {
                if(!filled) {
                    var pts=band.Shapes[f.Corners.Length];
                    for(int p=0;p<pts.Length;p++)pts[p]=Screen(f.Corners[p]);
                    using(var brush=new SolidBrush(TerrainInk.Fill(paint,Math.Min(Shade(f,k),shadeLimit))))g.FillPolygon(brush,pts);
                }
                if(!detail || f.Border==0 || k>=TerrainInk.EdgeCount)continue;
                for(int p=0;p<f.Corners.Length;p++)
                    if((f.Border&(1<<p))!=0)g.DrawLine(terrain.Edge(k),Screen(f.Corners[p]),Screen(f.Corners[(p+1)%f.Corners.Length]));
            }
        }
    }
    // Douglas-Peucker on a single visible run, with at most 256 points and subpixel error.
    void Simplify(int first,int last) {
        PointF a=stroke[first],b=stroke[last];
        float x=b.X-a.X,y=b.Y-a.Y,length=x*x+y*y,limit=.65f*.65f;
        int split=-1;
        for(int i=first+1;i<last;i++) {
            float dx=stroke[i].X-a.X,dy=stroke[i].Y-a.Y;
            float t=length==0?0:Math.Max(0,Math.Min(1,(dx*x+dy*y)/length));
            dx-=t*x;dy-=t*y;
            float d=dx*dx+dy*dy;
            if(d>limit){split=i;limit=d;}
        }
        if(split<0)simplified.Add(b);
        else {Simplify(first,split);Simplify(split,last);}
    }
    bool Lines(Graphics g,IReadOnlyList<V> points,bool route,int start=0,int inset=0,Terrain3D scene=null) {
        if(points.Count-start<2)return false;
        using var pens=new LinePens(route,Ui.Factor);
        return ProjectLines(points,route,start,inset,true,(path,faded)=>pens.Draw(g,path,faded),scene);
    }
    // Tile boundaries must not split the runs used for simplification or restart dotted lines.
    bool ProjectLines(IReadOnlyList<V> points,bool route,int start,int inset,bool clip,Action<PointF[],bool> emit,Terrain3D scene=null) {
        PointF Project(V p)=>scene==null?Screen(p):scene.Screen(p);
        bool Visible(V p)=>scene==null?(route?RouteVisible(p):VisibleAt(p)):scene.Visible(p);
        float floor=scene==null?FloorZ:Stack.Height;
        bool faded=false;
        int count=0;
        void Flush() {
            if(count<2)return;
            PointF[] path;
            if(!route && count>8) {
                simplified.Clear();simplified.Add(stroke[0]);
                Simplify(0,count-1);path=simplified.ToArray();
            } else if(route && count==stroke.Length)path=stroke;
            else {path=new PointF[count];Array.Copy(stroke,path,count);}
            emit(path,faded);
            count=0;
        }
        const int padding=16;
        int min=inset-padding,right=Size.Width-min,bottom=Size.Height-min;
        V last=points[start];var prev=Project(last);
        bool complete=scene==null && clip && !route && start==0 && (last==V.Zero || Inside(prev,-inset-padding));
        int end=points.Count;
        for(int i=start+1;i<end;i++) {
            V p=points[i];var at=Project(p);
            if(complete && p!=V.Zero && !Inside(at,-inset-padding))complete=false;
            // Two off-screen endpoints can still span the entire viewport.
            bool outside=clip && ((at.X<min && prev.X<min) || (at.X>right && prev.X>right) ||
                                  (at.Y<min && prev.Y<min) || (at.Y>bottom && prev.Y>bottom));
            if(p==V.Zero || last==V.Zero || outside || !Visible(p) || (count==0 && !Visible(last)))Flush();
            else {
                bool dim=Math.Abs(p.Z-floor)>Floors.SameFloor || Math.Abs(last.Z-floor)>Floors.SameFloor;
                if(faded!=dim || count==stroke.Length)Flush();
                faded=dim;
                if(count==0)stroke[count++]=prev;
                stroke[count++]=at;
            }
            prev=at;last=p;
        }
        Flush();
        return complete;
    }
    void RecentTrail(Graphics g,int now,Terrain3D scene=null) {
        if(Trail.Recent.Count<2)return;
        float floor=scene==null?FloorZ:Stack.Height;
        using(var outline=new Pen(Ink,4*Ui.Factor))
        using(var line=new Pen(Green,2.1f*Ui.Factor))
        using(var ghost=new Pen(Green,1.5f*Ui.Factor){DashStyle=DashStyle.Dot}) {
            line.StartCap=line.EndCap=LineCap.Round;
            for(int i=1;i<Trail.Recent.Count;i++) {
                var (a,tick)=Trail.Recent[i-1];
                var b=Trail.Recent[i].point;
                if(a==V.Zero || b==V.Zero)continue;
                int alpha=Trail.Alpha(now,tick);
                float dz=Math.Max(Math.Abs(a.Z-floor),Math.Abs(b.Z-floor));
                if(alpha==0 || (scene==null?!VisibleAt(a) || !VisibleAt(b):!scene.Visible(a) || !scene.Visible(b)))continue;
                var p=scene==null?Screen(a):scene.Screen(a);
                var q=scene==null?Screen(b):scene.Screen(b);
                if(dz>2.5f) {
                    ghost.Color=Color.FromArgb(alpha*140/255,Green);
                    g.DrawLine(ghost,p,q);
                } else {
                    outline.Color=Color.FromArgb(alpha*179/255,Ink);
                    line.Color=Color.FromArgb(alpha,Green);
                    g.DrawLine(outline,p,q);g.DrawLine(line,p,q);
                }
            }
        }
    }
    public static Color Hue(Kind k)=>k switch {
        Kind.Npc=>ItemIcons.ColorOf(ItemGroup.Npc),Kind.Gate=>Jade,Kind.Crystal=>CrystalBlue,
        Kind.Passage=>Purple,Kind.Lift=>White,Kind.Pin=>Coral,_=>Gold
    };
    public static void Symbol(Graphics g,Kind kind,bool seen,float x,float y,float r){
        var c=Hue(kind);
        using(var back=new SolidBrush(Ink))
        using(var fill=new SolidBrush(c))
        using(var pen=new Pen(c,1.7f)) {
            g.FillEllipse(back,x-r-2,y-r-2,2*r+4,2*r+4);
            switch(kind) {
                case Kind.Npc:ItemIcons.Draw(g,ItemGroup.Npc,x,y,r*2.15f,c);break;
                case Kind.Crystal:
                    var gem=new[]{new PointF(x,y-r*1.1f),new PointF(x+r*.58f,y-r*.54f),new PointF(x+r*.58f,y+r*.28f),
                        new PointF(x,y+r*1.16f),new PointF(x-r*.58f,y+r*.28f),new PointF(x-r*.58f,y-r*.54f)};
                    if(seen) {
                        g.FillPolygon(fill,gem);
                        using(var shadow=new SolidBrush(Color.FromArgb(111,184,218)))
                            g.FillPolygon(shadow,new[]{gem[0],gem[1],gem[2],gem[3],new PointF(x,y+r*.15f)});
                        g.DrawLine(Pens.White,gem[0],new PointF(x,y+r*.15f));
                    }
                    pen.Width=1.4f;g.DrawPolygon(pen,gem);break;
                case Kind.Gate:
                    using(var rim=new Pen(Color.FromArgb(218,176,111),1.5f))
                    using(var disk=new SolidBrush(Color.FromArgb(22,120,92))) {
                        if(seen)g.FillEllipse(disk,x-r,y-r,2*r,2*r);
                        g.DrawEllipse(rim,x-r,y-r,2*r,2*r);
                        pen.Width=1.25f;
                        for(int i=0;i<8;i++) {
                            double a=i*Math.PI/4;
                            float dx=r*(float)Math.Cos(a),dy=r*(float)Math.Sin(a);
                            g.DrawLine(pen,x+dx*.46f,y+dy*.46f,x+dx*.8f,y+dy*.8f);
                        }
                        if(seen) {
                            fill.Color=Gold;
                            g.FillEllipse(fill,x-r*.31f,y-r*.31f,r*.62f,r*.62f);
                        }
                    }
                    break;
                case Kind.Passage:
                    pen.LineJoin=LineJoin.Round;
                    foreach(int d in new[]{1,-1}) {
                        float dx=d*r*.85f,dy=d*r*.35f;
                        g.DrawLines(pen,new[]{new PointF(x-dx,y-dy),new PointF(x+dx,y-dy),new PointF(x+dx*.4f,y-dy*2.4f)});
                    }
                    break;
                case Kind.Lift:
                    foreach(int d in new[]{1,-1})g.DrawLines(pen,new[]{new PointF(x-r*.66f,y+d*r*.25f),new PointF(x,y+d*r*.88f),new PointF(x+r*.66f,y+d*r*.25f)});
                    break;
                case Kind.Pin:g.FillPolygon(fill,new[]{new PointF(x,y-r),new PointF(x+r,y+r*.75f),new PointF(x-r,y+r*.75f)});break;
                case Kind.Chest:
                    g.DrawRectangle(pen,x-r*.8f,y-r*.55f,1.6f*r,1.1f*r);
                    g.DrawLine(pen,x-r*.8f,y,x+r*.8f,y);break;
                case Kind.Secret:
                    g.DrawRectangle(pen,x-r*.67f,y-r*.8f,1.34f*r,1.6f*r);
                    g.DrawLine(pen,x-r*.22f,y,x+r*.38f,y);break;
            }
        }
    }
    bool OverlapsLabel(RectangleF rect,int first=0) {
        for(int i=first;i<labels.Count;i++)if(rect.IntersectsWith(labels[i]))return true;
        return false;
    }
    // Search the nearest free slot first. Cap leader lines at 80 UI pixels.
    static readonly Point[] SymbolOffsets=(
        from x in Enumerable.Range(-16,33)
        from y in Enumerable.Range(-16,33)
        let distance=x*x+y*y
        where distance>0 && distance<=256
        orderby distance
        select new Point(5*x,5*y)).ToArray();
    // Separate overlapping symbols in screen space. The landmark itself stays
    // at the original world position for distance, height and routing.
    PointF PlaceSymbol(Graphics g,PointF anchor,int radius,bool avoidPlayer) {
        var size=UiSize;
        RectangleF Box(PointF p)=>new RectangleF(p.X-radius,p.Y-radius,radius*2,radius*2);
        bool Free(PointF p,int first=0)=>p.X>=radius && p.Y>=radius && p.X<=size.Width-radius && p.Y<=size.Height-radius &&
            !OverlapsLabel(Box(p),first);
        PointF Connect(PointF point) {
            using(var edge=new Pen(Color.FromArgb(170,Ink),3))
            using(var line=new Pen(Color.FromArgb(210,White))) {
                g.DrawLine(edge,anchor,point);
                g.DrawLine(line,anchor,point);
                g.DrawEllipse(line,anchor.X-1,anchor.Y-1,2,2);
            }
            return point;
        }
        if(!InsideUi(anchor) || Free(anchor,avoidPlayer?0:1))return anchor;
        // The first reserved rectangle is the player arrow. Keep the bearing
        // to a nearby landmark even when the arrow completely covers it.
        var arrow=labels[0];
        if(avoidPlayer && arrow.IntersectsWith(Box(anchor))) {
            float x=arrow.X+arrow.Width/2,y=arrow.Y+arrow.Height/2,dx=anchor.X-x,dy=anchor.Y-y;
            float length=Math.Max(Math.Abs(dx),Math.Abs(dy));
            float offset=arrow.Width/2+radius+1;
            var p=length<1?new PointF(x,y-offset):new PointF(x+dx*offset/length,y+dy*offset/length);
            if(Free(p))return Connect(p);
        }
        foreach(var d in SymbolOffsets) {
            var point=new PointF(anchor.X+d.X,anchor.Y+d.Y);
            if(Free(point))return Connect(point);
        }
        return anchor;
    }
    bool PlaceLabel(Graphics g,PointF p,string title,Color color,int gap=0) {
        var size=g.MeasureString(title,Bold);
        var viewport=UiSize;
        float half=size.Width*.5f+6;
        float x=Math.Max(half,Math.Min(p.X,viewport.Width-half));
        foreach(int offset in LabelOffsets) {
            float y=p.Y+offset+Math.Sign(offset)*gap;
            var rect=new RectangleF(x-half,y-size.Height*.5f-3,size.Width+12,size.Height+6);
            if(rect.Left<0 || rect.Right>viewport.Width || rect.Top<0 || rect.Bottom>viewport.Height || OverlapsLabel(rect))continue;
            Text(g,title,x,y,color,Bold,true,size);labels.Add(rect);
            return true;
        }
        return false;
    }
    void DrawPassage(Graphics g,Passage door) {
        var a=Ui.Units(Screen(door.From.Point));
        var b=Ui.Units(Screen(door.To.Point));
        if(!InsideUi(b) || !VisibleAt(door.To.Point))return;
        bool both=InsideUi(a) && VisibleAt(door.From.Point);
        using(var outline=new Pen(Ink,5))
        using(var ring=new Pen(Purple,2.5f)) {
            void Mark(PointF p,string title) {
                g.DrawEllipse(outline,p.X-12,p.Y-12,24,24);
                g.DrawEllipse(ring,p.X-12,p.Y-12,24,24);
                labels.Add(new RectangleF(p.X-14,p.Y-14,28,28));
                PlaceLabel(g,p,title,Purple,4);
            }
            if(both) {
                using(var link=new Pen(Purple,2){DashStyle=DashStyle.Dash})g.DrawLine(link,a,b);
                Mark(a,"传送起点");
            }
            Mark(b,"传送落点");
        }
    }
    public void Draw3DOverlays(Graphics g,Terrain3D scene,Size size,V player) {
        var flatSize=Size;
        Size=size;
        try {
            if(Trail.Available && Trail.Keep)Lines(g,Trail.Samples,false,scene:scene);
            else RecentTrail(g,Environment.TickCount,scene);
            scene.DrawRoute(g,Route,player,Mini,Ui.Factor);
            var state=g.Save();
            Ui.Apply(g);Marks(g,scene,player);
            if(Route.PartialStart is V start)DrawPartialStart(g,start,scene);
            g.Restore(state);
        } finally {if(!Mini)Size=flatSize;}
    }
    // Terrain and paths use native pixels. Project labels and hit targets into the
    // same logical coordinates as the depth panel before checking for overlaps.
    bool InsideUi(PointF p,int margin=0)=>p.X>=-margin && p.Y>=-margin &&
        p.X<=Size.Width/Ui.Factor+margin && p.Y<=Size.Height/Ui.Factor+margin;
    bool LiftHint(Landmark m,float floor,Terrain3D scene) {
        const int radius=12,maxDrop=45;
        if(m.Kind!=Kind.Lift)return false;
        float drop=Math.Abs(m.Point.Z-floor);
        if(drop<=Floors.SameFloor || drop>maxDrop)return false;
        if(scene!=null) {
            if(!scene.LocalRange)return false;
        } else if(WorldView || LimitToFloor || Depth?.Automatic==false || !Floors.IsUnderground(floor))return false;
        var delta=m.Point-Player.Point;
        return delta.X*delta.X+delta.Y*delta.Y<=radius*radius;
    }
    void DrawPartialStart(Graphics g,V start,Terrain3D scene=null) {
        if(scene==null?!RouteVisible(start):!scene.Visible(start))return;
        var p=Ui.Units(scene==null?Screen(start):scene.Screen(start));
        if(!InsideUi(p,6))return;
        float r=Mini?4:6;
        using(var fill=new SolidBrush(Ink))
        using(var pen=new Pen(Gold,2)) {
            g.FillRectangle(fill,p.X-r-2,p.Y-r-2,2*r+4,2*r+4);
            g.DrawRectangle(pen,p.X-r,p.Y-r,2*r,2*r);
        }
        if(!Mini) {
            float dz=start.Z-Stack.Height;
            var height=Math.Abs(dz)>Floors.SameFloor?$" {(dz>0?"↑":"↓")}{Math.Abs(dz):F0}m":"";
            PlaceLabel(g,p,"路线起点"+height,Gold);
        }
    }
    void Marks(Graphics g,Terrain3D scene=null,V feet=default) {
        const float MiniLootHeightLimit=100;
        Hits.Clear();labels.Clear();areas.Clear();walls.Clear();
        var player=Ui.Units(scene==null?Screen(Player.Point):scene.Screen(feet));
        float scale=(scene?.Scale??Scale)/Ui.Factor,floor=scene==null?FloorZ:feet.Z;
        labels.Add(new RectangleF(player.X-17,player.Y-17,34,34));
        var panel=Mini?Rectangle.Empty:(scene?.Range??Depth)?.Bounds??Rectangle.Empty;
        if(!panel.IsEmpty)labels.Add(panel);
        Landmark nearby=null;
        float nearest=12*12;
        bool detail=scale>TerrainInk.DetailZoom;
        bool itemDetails=!Mini && scale>=6;
        float focus=scene==null?FocusZ:floor;
        var selected=Mini && View.MiniNoSpoilers?ItemGroup.None:Items;
        foreach(var group in World.MarksByKind) {
            // The doors are nine metres apart. Use their common crossing when the icons would overlap.
            if(group.Key==Kind.Passage && scale<2.25f) {
                foreach(var hall in World.Crossings)Add(hall);
                continue;
            }
            if(group.Key==Kind.Npc && (selected&ItemGroup.Npc)==0)continue;
            if(group.Key==Kind.Item && (scale<1.6f || (selected&ItemGroup.Loose)==0))continue;
            if(group.Key==Kind.Chest && (scale<1.6f || (selected&ItemGroup.Chest)==0))continue;
            if(group.Key==Kind.Secret && (scale<1.6f || (selected&ItemGroup.Secret)==0))continue;
            foreach(var m in group)if(m.Kind!=Kind.Item || (m.Group&selected)!=0)Add(m);
        }
        if(Trail.Available)foreach(var pin in Trail.Pins)Add(pin);
        if(!Mini) {
            var size=UiSize;
            // Reserve the ruler and, in 3D, the compass and bottom controls.
            if(scene!=null)labels.Add(new RectangleF(15,15,64,64));
            labels.Add(new RectangleF(0,size.Height-54,scene==null?160:size.Width,54));
        }
        if(scene==null && PassagePreview!=null)DrawPassage(g,PassagePreview);
        void Add(Landmark m) {
            if(m.RequiresDekanima && !Player.Dekanima)return;
            var at=m.Point;
            bool lift=LiftHint(m,floor,scene);
            // Draw the lift at the current landing, keeping its actual height for the label.
            if(lift)at.Z=floor;
            if(scene!=null && !scene.Visible(at))return;
            var p=Ui.Units(scene==null?Screen(at):scene.Screen(at));
            if(!InsideUi(p,Mini?5:0) || panel.Contains(Point.Round(p)) || (scene==null && !VisibleAt(at)))return;
            if(scene!=null && !lift && m.Kind!=Kind.Pin && !scene.OnVisibleFloor(at))return;
            float distance=Math.Abs(m.Point.Z-focus);
            if(Mini && distance>MiniLootHeightLimit && m.IsLoot)return;
            if(scene==null && !WorldView && !lift && distance>Floors.Headroom && m.Kind!=Kind.Pin) {
                var surface=Route.SurfaceAt(new V(m.Point.X,m.Point.Y,focus),LimitToFloor,Lower,Upper);
                if(surface!=null && Math.Abs(surface.Center.Z-focus)+4<distance)return;
            }
            if((m.IsLoot || m.Kind==Kind.Npc) && !Progress.Remaining(m))return;
            // Paired wall actors at the temple share one switch and one map position.
            if(m.Kind==Kind.Secret && m.Contents==null && m.Activators?.Count==1 &&
                !walls.Add((m.Point,m.Activators[0])))return;
            if(Mini && m.IsLoot && m.Kind!=Kind.Item && Math.Abs(m.Point.Z-floor)<3.5f) {
                float dist=V.DistanceSquared(m.Point,Player.Point);
                if(dist<nearest){nearest=dist;nearby=m;}
            }
            bool navigation=m.Kind==Kind.Crystal || m.Kind==Kind.Gate || m.Kind==Kind.Passage || m.Kind==Kind.Lift;
            if(!Mini || navigation) {
                int radius=Mini?9:m.Kind==Kind.Item && !itemDetails?5:10;
                if(Mini || (scene!=null || !WorldView) && scale>=3)
                    p=PlaceSymbol(g,p,radius,navigation || scale>=4);
                labels.Add(new RectangleF(p.X-radius,p.Y-radius,radius*2,radius*2));
            }
            Hits.Add((p,m));
        }
        ItemGroup VisibleGroup(Landmark mark) {
            var group=mark.Group&selected;
            return (group&ItemGroup.Key)!=0?ItemGroup.Key:group;
        }
        foreach(var (p,m) in Hits) {
            float dz=m.Point.Z-floor;
            bool landmark=m.Kind==Kind.Crystal || m.Kind==Kind.Gate || m.Kind==Kind.Pin || m is Passage;
            bool container=m.Kind==Kind.Chest || m.Kind==Kind.Secret;
            bool showName=m.Kind==Kind.Npc?scale>=3 && dz>=-45:m.Kind==Kind.Item && itemDetails;
            var arrow=dz>2.5f?"↑":dz< -2.5f?"↓":"";
            if(arrow!="" && LiftHint(m,floor,scene)) {
                PlaceLabel(g,p,(Mini?"":"升降机 ")+arrow+Math.Abs(dz).ToString("F0")+" m",White);
                continue;
            }
            if(!Mini && (landmark || container || showName)) {
                string t=m.Kind==Kind.Secret && m.Contents!=null?"暗格":(detail ? m.Name : m.Area)??m.Name;
                bool areaLabel=!detail && !string.IsNullOrEmpty(m.Area);
                if(areaLabel && areas.Contains(t))continue;
                if(detail && arrow!="" && !(m is Passage))t+=" "+arrow+Math.Abs(dz).ToString("F0")+"m";
                var color=m.Kind==Kind.Item?ItemIcons.ColorOf(VisibleGroup(m)):Hue(m.Kind);
                bool placed=PlaceLabel(g,p,t,color);
                if(placed && areaLabel)areas.Add(t);
                if(placed || !container)continue;
            }
            if(detail && arrow!="" && m.Kind!=Kind.Item && m.Kind!=Kind.Npc) {
                var hint=new RectangleF(p.X-10,p.Y-31,20,21);
                if(hint.Top>=0 && !OverlapsLabel(hint)) {
                    Text(g,arrow,p.X,p.Y-20,White,Tiny,true);
                    labels.Add(hint);
                }
            }
        }
        for(int i=Hits.Count-1;i>=0;i--) {
            var h=Hits[i];
            if(h.mark.Kind==Kind.Item) {
                var group=VisibleGroup(h.mark);
                var color=ItemIcons.ColorOf(group);
                float x=h.pixel.X,y=h.pixel.Y;
                if(itemDetails) {
                    using(var bg=new SolidBrush(Ink))g.FillEllipse(bg,x-10,y-10,20,20);
                    ItemIcons.Draw(g,group,x,y,17,color);
                } else {
                    using(var bg=new SolidBrush(Ink))g.FillEllipse(bg,x-4,y-4,8,8);
                    using(var dot=new SolidBrush(color))g.FillEllipse(dot,x-2.7f,y-2.7f,5.4f,5.4f);
                }
                continue;
            }
            float radius=h.mark.Kind==Kind.Npc?(Mini?5:scale<12?6:8):h.mark.Kind==Kind.Lift && scale<1.5f?5:Mini?7:8;
            if(!Mini && scale<1.1f)radius-=1;
            Symbol(g,h.mark.Kind,Progress.Seen(h.mark),h.pixel.X,h.pixel.Y,radius);
        }
        if(Mini && nearby!=null) {
            string title=Progress.Title(nearby);
            if(title.Length>13) title=title.Substring(0,12)+"…";
            Text(g,title,player.X,player.Y+(nearby.Point.Y>=Player.Point.Y?-55:55),Gold,Caption,true);
        }
    }
    void Arrow(Graphics g) {
        var pos=Ui.Units(Screen(Player.Point));if(!InsideUi(pos,25))return;
        var state=g.Save();
        g.TranslateTransform(pos.X,pos.Y);g.RotateTransform(Player.Yaw);
        var arrow=new[]{new PointF(0,-15),new PointF(10,11),new PointF(0,6),new PointF(-10,11)};
        using(var pen=new Pen(Ink,4){LineJoin=LineJoin.Round})
        using(var light=new SolidBrush(Live?Color.FromArgb(255,224,146):White))
        using(var shade=new SolidBrush(Live?Color.FromArgb(223,150,58):Muted)) {
            g.DrawPolygon(pen,arrow);g.FillPolygon(light,arrow);
            g.FillPolygon(shade,new[]{arrow[0],arrow[1],arrow[2]});
        }
        g.Restore(state);
    }
    static readonly Font North=new Font("Georgia",14,FontStyle.Bold,GraphicsUnit.Pixel);
    internal void Dial(Graphics g) {
        float c=Size.Width*.5f/Ui.Factor;
        var bronze=Color.FromArgb(159,128,78);
        using(var dark=new Pen(Ink,7))
        using(var rim=new Pen(bronze,1.6f))
        using(var trim=new Pen(Color.FromArgb(192,Gold),1))
        using(var brass=new SolidBrush(Gold))
        using(var black=new SolidBrush(Color.FromArgb(239,Ink))) {
            void Ring(Pen pen,float inset)=>g.DrawEllipse(pen,inset,inset,2*(c-inset),2*(c-inset));
            Ring(dark,4);Ring(rim,2.5f);Ring(trim,6);
            var state=g.Save();
            g.TranslateTransform(c,c);
            for(int i=0;i<32;i++) {
                if(i%8==0) {
                    var facet=new[]{new PointF(0,3-c),new PointF(4,8-c),new PointF(0,15-c),new PointF(-4,8-c)};
                    using(var outline=new Pen(Ink,3))g.DrawPolygon(outline,facet);
                    g.FillPolygon(brass,facet);
                } else {
                    float end=(i%4==0?13:i%2==0?10:8)-c;
                    g.DrawLine(rim,0,6-c,0,end);
                }
                g.RotateTransform(360f/32);
            }
            g.Restore(state);
            if(Route.Goal.HasValue)Text(g,$"目标 {V.Distance(Route.Goal.Value,Player.Point):F0} m",c,29,White,Bold,true);
            else {
                g.FillEllipse(black,c-11,12,22,22);
                Text(g,"N",c,23,Gold,North);
            }

            string area=World.AreaAt(Player.Point);
            var size=g.MeasureString(area,Bold);
            float y=Size.Height/Ui.Factor-32, w=size.Width*.5f+6;
            var plate=new[]{new PointF(c-w-9,y),new PointF(c-w,y-12),new PointF(c+w,y-12),
                new PointF(c+w+9,y),new PointF(c+w,y+12),new PointF(c-w,y+12)};
            g.FillPolygon(black,plate);
            for(int i=0;i<6;i+=3)g.DrawLines(trim,new[]{plate[(i+5)%6],plate[i],plate[i+1]});
            Text(g,area,c,y,White,Bold,measured:size);
        }
    }
    public void Draw(Graphics g,Size size,bool cache=true) {
        TilesPainted=0;
        Size=size;int start=0;
        if(Mini)miniRange=Route.AutoRange(new V(Player.Point.X,Player.Point.Y,FloorZ),LimitToFloor);
        // Changing either world-view handle must not put the ocean over the underground map.
        waterRange=WorldView?(float.MaxValue,float.MinValue):
            World.Water.Range(Lower,Upper,FloorZ,Mini || Depth==null || Depth.Automatic,Center);
        bool persistent=Trail.Available && Trail.Keep;
        bool dense=persistent && Trail.Samples.Count>2048;
        using(var transform=g.Transform) {
            // WinForms double buffering can report IsIdentity=false for an identity matrix.
            var m=transform.Elements;
            float factor=Mini?2:1;
            bool positioned=!Mini || (m[4]==0 && m[5]==0);
            if(cache && positioned && m[0]==factor && m[3]==factor && m[1]==0 && m[2]==0)start=CachedGround(g,dense);
            else Ground(g,bands[0],0,0,Size.Height);
        }
        g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        if(persistent) {
            if(Mini && dense)g.SmoothingMode=SmoothingMode.None;
            Lines(g,Trail.Samples,false,start);
            g.SmoothingMode=SmoothingMode.AntiAlias;
        }else RecentTrail(g,Environment.TickCount);
        Lines(g,Route.Path,true);
        var state=g.Save();
        Ui.Apply(g);
        Marks(g);
        if(Route.PartialStart is V partial)DrawPartialStart(g,partial);
        var viewport=UiSize;
        if(Route.Goal.HasValue && RouteVisible(Route.Goal.Value)) {
            var target=Ui.Units(Screen(Route.Goal.Value));
            float cx=viewport.Width*.5f,cy=viewport.Height*.5f,dx=target.X-cx,dy=target.Y-cy;
            double len=Math.Sqrt(dx*dx+dy*dy);
            if(Mini && len>cx-24)target=new PointF((float)(cx+dx*(cx-24)/len),(float)(cy+dy*(cx-24)/len));
            using(var pen=new Pen(Gold,2)) {
                g.DrawEllipse(pen,target.X-11,target.Y-11,22,22);
                g.FillEllipse(Brushes.White,target.X-3,target.Y-3,6,6);
            }
        }
        Arrow(g);
        if(Mini)Dial(g);
        else {
            float zoom=Zoom;
            float span=zoom>9?10:zoom>4?20:zoom>1.8?50:zoom>.7f?100:200;
            float x=28,y=viewport.Height-23;
            using(var pen=new Pen(White,2)) {
                g.DrawLines(pen,new[]{new PointF(x,y-6),new PointF(x,y),new PointF(x+span*zoom,y),new PointF(x+span*zoom,y-6)});
            }
            Text(g,span+" m",x+span*zoom*.5f,y-18,White,Caption,true);
            if(Depth!=null)Depth.Draw(g,Stack.Height,WorldView);
        }
        g.Restore(state);
    }
}
}
