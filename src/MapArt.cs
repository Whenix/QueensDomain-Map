using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Numerics;
namespace QueensMap {
using V=Vector3;
sealed class MapArt : IDisposable {
    public static readonly Color Sea=Color.FromArgb(18,28,29), Ink=Color.FromArgb(10,17,18),
        White=Color.FromArgb(240,235,215), Muted=Color.FromArgb(168,183,171),
        Gold=Color.FromArgb(239,199,126), Green=Color.FromArgb(110,226,187),
        Purple=Color.FromArgb(206,177,242), Coral=Color.FromArgb(255,144,113);
    static readonly Font Caption=new Font("Microsoft YaHei UI",13,FontStyle.Regular,GraphicsUnit.Pixel);
    static readonly Font Bold=new Font("Microsoft YaHei UI",14,FontStyle.Bold,GraphicsUnit.Pixel);
    public static readonly Font Tiny=new Font("Microsoft YaHei UI",11,FontStyle.Bold,GraphicsUnit.Pixel);
    public readonly World World;
    public readonly Trail Trail;
    public readonly Route Route;
    public Floors Stack=new Floors();
    public Pose Player;
    public bool Live, Loot, ThisFloorOnly;
    public ItemGroup Items;
    public float Band=>ThisFloorOnly?2.5f:12;
    public float FloorZ;
    public V Center;
    public float Scale;
    public Size Size;
    public bool Mini;
    public List<(PointF pixel,Landmark mark)> Hits=new List<(PointF,Landmark)>();
    readonly List<RectangleF> labels=new List<RectangleF>();
    readonly List<PointF> stroke=new List<PointF>(256);
    readonly List<PointF> simplified=new List<PointF>(256);
    readonly List<int>[] layers=Enumerable.Range(0,TerrainInk.Steps+1).Select(i=>new List<int>()).ToArray();
    readonly PointF[][] shapes=Enumerable.Range(0,7).Select(n=>new PointF[n]).ToArray();
    readonly TerrainInk terrain=new TerrainInk();
    Bitmap backdrop,trailLayer;
    readonly List<V> cachedTrail=new List<V>();
    V anchor;
    float lastFloor,lastScale;
    bool lastMode;
    public void Dispose(){backdrop?.Dispose();trailLayer?.Dispose();backdrop=trailLayer=null;cachedTrail.Clear();}
    public MapArt(World w,Trail trail,Route route,bool mini) {World=w;Trail=trail;Route=route;Mini=mini;}
    public PointF Screen(V p)=>new PointF(Size.Width*.5f+(p.X-Center.X)*Scale, Size.Height*.5f+(p.Y-Center.Y)*Scale);
    public V Position(Point p)=>new V((p.X-Size.Width*.5f)/Scale+Center.X,(p.Y-Size.Height*.5f)/Scale+Center.Y,FloorZ);
    bool Inside(PointF p,int margin=0)=>p.X>=-margin && p.Y>=-margin && p.X<=Size.Width+margin && p.Y<=Size.Height+margin;
    public Landmark Hit(Point p)=>Hits.Where(h=>Math.Abs(p.X-h.pixel.X)<13 && Math.Abs(p.Y-h.pixel.Y)<13)
        .OrderBy(h=>Math.Pow(h.pixel.X-p.X,2)+Math.Pow(h.pixel.Y-p.Y,2)).Select(h=>h.mark).FirstOrDefault();
    public static void Text(Graphics g,string label,float x,float y,Color c,Font font=null,bool box=false) {
        if(font==null)font=Caption;
        var sz=g.MeasureString(label,font);
        float a=(float)Math.Round(x-sz.Width*.5f),b=(float)Math.Round(y-sz.Height*.5f);
        if(box){using(var bg=new SolidBrush(Color.FromArgb(230,Ink)))g.FillRectangle(bg,a-4,b-2,sz.Width+8,sz.Height+4);}
        using(var pen=new SolidBrush(c))g.DrawString(label,font,pen,a,b);
    }
    bool TrailMatches(bool floorChanged) {
        int added=Trail.Samples.Count-cachedTrail.Count;
        if(cachedTrail.Count==0 || added<0 || added>=256)return false;
        int Layer(float dz,bool only)=>dz<=2.5f?0:!only && dz<=12?1:2;
        for(int i=0;i<cachedTrail.Count;i++) {
            var p=cachedTrail[i];
            if(p!=Trail.Samples[i])return false;
            if(floorChanged && Layer(Math.Abs(p.Z-lastFloor),lastMode)!=Layer(Math.Abs(p.Z-FloorZ),ThisFloorOnly))return false;
        }
        return true;
    }
    // Reuse long trails across small changes of grade until a segment changes visibility.
    int MiniGround(Graphics g,bool cacheTrail) {
        const int margin=32;
        var padded=new Size(Size.Width+2*margin,Size.Height+2*margin);
        var origin=Screen(anchor);
        int dx=(int)Math.Round(2*origin.X-Size.Width),dy=(int)Math.Round(2*origin.Y-Size.Height);
        Bitmap NewLayer()=>new Bitmap(padded.Width*2,padded.Height*2,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        bool resized=backdrop==null || backdrop.Width!=padded.Width*2 || backdrop.Height!=padded.Height*2;
        if(resized){backdrop?.Dispose();backdrop=NewLayer();}
        if(trailLayer!=null && (!cacheTrail || resized)) {
            trailLayer.Dispose();trailLayer=null;cachedTrail.Clear();
        }
        bool moved=resized || lastScale!=Scale || Math.Abs(dx)>margin*2 || Math.Abs(dy)>margin*2;
        bool floorChanged=lastFloor!=FloorZ || lastMode!=ThisFloorOnly;
        bool redrawTrail=cacheTrail && (moved || trailLayer==null || !TrailMatches(floorChanged));
        if(moved || floorChanged || redrawTrail) {
            if(moved){anchor=Center;dx=dy=0;}
            var size=Size;var center=Center;
            Size=padded;Center=anchor;
            try {
                if(moved || floorChanged)using(var bg=Graphics.FromImage(backdrop)) {
                    bg.ScaleTransform(2,2);Ground(bg);
                }
                if(redrawTrail) {
                    if(trailLayer==null)trailLayer=NewLayer();
                    cachedTrail.Clear();cachedTrail.AddRange(Trail.Samples);
                    using(var ink=Graphics.FromImage(trailLayer)) {
                        ink.Clear(Color.Transparent);ink.ScaleTransform(2,2);
                        Lines(ink,cachedTrail,false);
                    }
                }
            } finally {Size=size;Center=center;}
            lastScale=Scale;lastFloor=FloorZ;lastMode=ThisFloorOnly;
        }
        var state=g.Save();g.ResetTransform();
        g.DrawImageUnscaled(backdrop,dx-2*margin,dy-2*margin);
        if(cacheTrail)g.DrawImageUnscaled(trailLayer,dx-2*margin,dy-2*margin);
        g.Restore(state);
        return cacheTrail?cachedTrail.Count-1:0;
    }
    void Ground(Graphics g) {
        g.Clear(Sea);
        g.SmoothingMode=SmoothingMode.None;
        foreach(var layer in layers)layer.Clear();
        foreach(int i in World.Near(Center.X,Center.Y,Size.Width*.5f/Scale,Size.Height*.5f/Scale)) {
            float height=Math.Abs(World.Ground[i].Center.Z-FloorZ);
            if(height>Band)continue;
            layers[(int)(height*4+.5f)].Add(i);
        }
        using(var transform=g.Transform) {
            float scale=transform.Elements[0];
            for(int k=layers.Length-1;k>=0;k--)
                foreach(int i in layers[k])terrain.Add(this,World.Ground[i],k,scale);
        }
        bool filled=terrain.Paint(g);
        if(Scale<=1.4f && filled)return;
        g.SmoothingMode=Mini?SmoothingMode.None:SmoothingMode.AntiAlias;
        for(int k=layers.Length-1;k>=0;k--) {
            foreach(int i in layers[k]) {
                var f=World.Ground[i];
                if(!filled) {
                    var pts=shapes[f.Corners.Length];
                    for(int p=0;p<pts.Length;p++)pts[p]=Screen(f.Corners[p]);
                    using(var brush=new SolidBrush(TerrainInk.Fill(f.Material,k)))g.FillPolygon(brush,pts);
                }
                if(Scale<=1.4f || f.Border==0 || k>=24)continue;
                for(int p=0;p<f.Corners.Length;p++)
                    if((f.Border&(1<<p))!=0)g.DrawLine(TerrainInk.Edge(k),Screen(f.Corners[p]),Screen(f.Corners[(p+1)%f.Corners.Length]));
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
    void Lines(Graphics g,List<V> points,bool route,int start=0) {
        if(points.Count-start<2)return;
        using(var outline=new Pen(Color.FromArgb(179,Ink),route?5:4))
        using(var line=new Pen(route?Gold:Green,route?2.7f:2.1f))
        using(var ghost=new Pen(route?Gold:Color.FromArgb(140,Green),1.5f){DashStyle=DashStyle.Dot}) {
            line.StartCap=line.EndCap=LineCap.Round;
            outline.LineJoin=line.LineJoin=LineJoin.Round;
            bool faded=false;
            void Flush() {
                if(stroke.Count<2)return;
                var draw=stroke;
                if(!route && stroke.Count>8) {
                    simplified.Clear();simplified.Add(stroke[0]);
                    Simplify(0,stroke.Count-1);draw=simplified;
                }
                var path=draw.ToArray();
                if(faded)g.DrawLines(ghost,path);
                else {g.DrawLines(outline,path);g.DrawLines(line,path);}
                stroke.Clear();
            }
            stroke.Clear();
            V last=points[start];var prev=Screen(last);
            for(int i=start+1;i<points.Count;i++) {
                V p=points[i];var at=Screen(p);
                float dz=Math.Max(Math.Abs(p.Z-FloorZ),Math.Abs(last.Z-FloorZ));
                // Both endpoints can lie outside the viewport while the segment crosses it.
                if(p==V.Zero || last==V.Zero || dz>Band ||
                   (at.X< -16 && prev.X< -16) || (at.X>Size.Width+16 && prev.X>Size.Width+16) ||
                   (at.Y< -16 && prev.Y< -16) || (at.Y>Size.Height+16 && prev.Y>Size.Height+16))Flush();
                else {
                    if(faded!=(dz>2.5f) || stroke.Count>=256)Flush();
                    faded=dz>2.5f;
                    if(stroke.Count==0)stroke.Add(prev);
                    stroke.Add(at);
                }
                prev=at;last=p;
            }
            Flush();
        }
    }
    void RecentTrail(Graphics g,int now) {
        if(Trail.Recent.Count<2)return;
        using(var outline=new Pen(Ink,4))
        using(var line=new Pen(Green,2.1f))
        using(var ghost=new Pen(Green,1.5f){DashStyle=DashStyle.Dot}) {
            line.StartCap=line.EndCap=LineCap.Round;
            for(int i=1;i<Trail.Recent.Count;i++) {
                var (a,tick)=Trail.Recent[i-1];
                var b=Trail.Recent[i].point;
                if(a==V.Zero || b==V.Zero)continue;
                int alpha=Trail.Alpha(now,tick);
                float dz=Math.Max(Math.Abs(a.Z-FloorZ),Math.Abs(b.Z-FloorZ));
                if(alpha==0 || dz>Band)continue;
                if(dz>2.5f) {
                    ghost.Color=Color.FromArgb(alpha*140/255,Green);
                    g.DrawLine(ghost,Screen(a),Screen(b));
                } else {
                    outline.Color=Color.FromArgb(alpha*179/255,Ink);
                    line.Color=Color.FromArgb(alpha,Green);
                    g.DrawLine(outline,Screen(a),Screen(b));g.DrawLine(line,Screen(a),Screen(b));
                }
            }
        }
    }
    public static Color Hue(Kind k)=>k==Kind.Npc?ItemIcons.ColorOf(ItemGroup.Npc):k==Kind.Gate?Purple:k==Kind.Crystal?Green:k==Kind.Lift?White:k==Kind.Pin?Coral:Gold;
    public static void Symbol(Graphics g,Kind kind,bool seen,float x,float y,float r){
        var c=Hue(kind);
        using(var back=new SolidBrush(Ink))
        using(var fill=new SolidBrush(c))
        using(var pen=new Pen(c,1.7f)) {
            g.FillEllipse(back,x-r-2,y-r-2,2*r+4,2*r+4);
            var diamond=new[]{new PointF(x,y-r),new PointF(x+r*.72f,y),new PointF(x,y+r),new PointF(x-r*.72f,y)};
            switch(kind) {
                case Kind.Npc:ItemIcons.Draw(g,ItemGroup.Npc,x,y,r*2.15f,c);break;
                case Kind.Crystal: if(seen)g.FillPolygon(fill,diamond); else g.DrawPolygon(pen,diamond);break;
                case Kind.Gate:
                    g.DrawEllipse(pen,x-r,y-r,2*r,2*r);
                    if(seen)g.FillEllipse(fill,x-r*.48f,y-r*.48f,.96f*r,.96f*r);break;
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
    void Marks(Graphics g) {
        Hits.Clear();labels.Clear();
        var player=Screen(Player.Point);
        labels.Add(new RectangleF(player.X-17,player.Y-17,34,34));
        if(!Mini)labels.Add(new RectangleF(Size.Width-140,0,140,49));
        Landmark nearby=null;
        float nearest=12;
        foreach(var m in Trail.Available?World.Marks.Concat(Trail.Pins):World.Marks) {
            if(m.Kind==Kind.Npc && (Items&ItemGroup.Npc)==0)continue;
            if(m.IsLoot && (Scale<1.6f || !m.Remaining || (m.Kind==Kind.Item?(m.Group&Items)==0:!Loot)))continue;
            float dz=m.Point.Z-FloorZ;
            if(Math.Abs(dz)>Band)continue;
            PointF p=Screen(m.Point);if(!Inside(p,5))continue;
            if(m.IsLoot) {
                float dist=V.Distance(m.Point,Player.Point);
                if(dist<nearest && Math.Abs(dz)<3.5f && m.Kind!=Kind.Item){nearest=dist;nearby=m;}
            }
            Hits.Add((p,m));
            if(!Mini)labels.Add(new RectangleF(p.X-10,p.Y-10,20,20));
        }
        ItemGroup VisibleGroup(Landmark mark) {
            var group=mark.Group&Items;
            return (group&ItemGroup.Key)!=0?ItemGroup.Key:group;
        }
        foreach(var (p,m) in Hits) {
            float dz=m.Point.Z-FloorZ;
            bool important=m.Kind==Kind.Crystal || m.Kind==Kind.Gate || m.Kind==Kind.Pin || (m.Kind==Kind.Npc && Scale>=3) ||
                (m.IsLoot && Scale>3.3f && (m.Kind!=Kind.Item || Scale>7));
            var arrow=dz>2.5f?"↑":dz< -2.5f?"↓":"";
            if(!Mini && important) {
                string t=m.IsLoot?m.Title:(Scale<1.6f ? m.Area : m.Name)??m.Name;
                if(Scale>=1.6f && arrow!="")t+=" "+arrow+Math.Abs(dz).ToString("F0")+"m";
                var size=g.MeasureString(t,Bold);
                foreach(int offset in new[]{-25,25,-49,49}) {
                    var rect=new RectangleF(p.X-size.Width*.5f-6,p.Y+offset-size.Height*.5f-3,size.Width+12,size.Height+6);
                    if(rect.Left<0 || rect.Right>Size.Width || rect.Top<0 || rect.Bottom>Size.Height || labels.Any(rect.IntersectsWith))continue;
                    var color=m.Kind==Kind.Item?ItemIcons.ColorOf(VisibleGroup(m)):Hue(m.Kind);
                    Text(g,t,p.X,p.Y+offset,color,Bold,true);labels.Add(rect);break;
                }
            } else if(arrow!="" && m.Kind!=Kind.Item && m.Kind!=Kind.Npc) Text(g,arrow,p.X,p.Y-15,White,Tiny,true);
        }
        for(int i=Hits.Count-1;i>=0;i--) {
            var h=Hits[i];
            if(h.mark.Kind==Kind.Item) {
                var group=VisibleGroup(h.mark);
                var color=ItemIcons.ColorOf(group);
                float x=h.pixel.X,y=h.pixel.Y;
                if(!Mini && Scale>=6) {
                    using(var bg=new SolidBrush(Ink))g.FillEllipse(bg,x-10,y-10,20,20);
                    ItemIcons.Draw(g,group,x,y,17,color);
                } else {
                    using(var bg=new SolidBrush(Ink))g.FillEllipse(bg,x-4,y-4,8,8);
                    using(var dot=new SolidBrush(color))g.FillEllipse(dot,x-2.7f,y-2.7f,5.4f,5.4f);
                }
                continue;
            }
            float radius=h.mark.Kind==Kind.Npc?(Mini?5:Scale<12?6:8):h.mark.Kind==Kind.Lift && Scale<1.5f?5:Mini?7:8;
            Symbol(g,h.mark.Kind,h.mark.Seen,h.pixel.X,h.pixel.Y,radius);
        }
        if(Mini && nearby!=null) {
            string title=nearby.Title;
            if(title.Length>13) title=title.Substring(0,12)+"…";
            Text(g,title,player.X,player.Y+(nearby.Point.Y>=Player.Point.Y?-55:55),Gold,Caption,true);
        }
    }
    void Arrow(Graphics g) {
        var pos=Screen(Player.Point);if(!Inside(pos,25))return;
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
    void Dial(Graphics g) {
        float c=Size.Width*.5f;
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
            string bottom=$"{area}  ·  {c/Scale:F0} m";
            if(g.MeasureString(bottom,Bold).Width>c*1.04f)bottom=area;
            float y=Size.Height-32, w=g.MeasureString(bottom,Bold).Width*.5f+6;
            var plate=new[]{new PointF(c-w-9,y),new PointF(c-w,y-12),new PointF(c+w,y-12),
                new PointF(c+w+9,y),new PointF(c+w,y+12),new PointF(c-w,y+12)};
            g.FillPolygon(black,plate);
            for(int i=0;i<6;i+=3)g.DrawLines(trim,new[]{plate[(i+5)%6],plate[i],plate[i+1]});
            Text(g,bottom,c,y,White,Bold);
        }
    }
    public void Draw(Graphics g,Size size) {
        Size=size;int start=0;
        bool persistent=Trail.Available && Trail.Keep;
        bool dense=Mini && persistent && Trail.Samples.Count>2048;
        using(var transform=g.Transform) {
            if(Mini && transform.Elements[0]==2)start=MiniGround(g,dense);
            else Ground(g);
        }
        g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        if(persistent) {
            if(dense)g.SmoothingMode=SmoothingMode.None;
            Lines(g,Trail.Samples,false,start);
            g.SmoothingMode=SmoothingMode.AntiAlias;
        }else RecentTrail(g,Environment.TickCount);
        Lines(g,Route.Path,true);Marks(g);
        if(Route.Goal.HasValue) {
            var target=Screen(Route.Goal.Value);
            float cx=size.Width*.5f,cy=size.Height*.5f,dx=target.X-cx,dy=target.Y-cy;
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
            float span=Scale>9?10:Scale>4?20:Scale>1.8?50:Scale>.7f?100:200;
            float x=28,y=size.Height-23;
            using(var pen=new Pen(White,2)) {
                g.DrawLines(pen,new[]{new PointF(x,y-6),new PointF(x,y),new PointF(x+span*Scale,y),new PointF(x+span*Scale,y-6)});
            }
            Text(g,span+" m",x+span*Scale*.5f,y-18,White,Caption,true);
            Text(g,$"图层  {FloorZ:F0} m",size.Width-78,30,White,Bold,true);
        }
    }
}
}
