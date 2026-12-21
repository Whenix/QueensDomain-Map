using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Numerics;
using System.Windows.Forms;
using static QueensMap.MapArt;

namespace QueensMap {
using V=Vector3;

sealed class VoxelView:Control {
    readonly MapArt art;
    readonly Action<V> pin;
    public readonly Terrain3D Scene;
    readonly Button layers,passages;
    UiScale Ui=>art.Ui;
    int Header=>Ui.Px(54);
    Point FieldPoint(MouseEventArgs e)=>Ui.Units(new Point(e.X,e.Y-Header));
    float yaw,pitch,zoom,scale;
    bool only;
    V right,down,center;
    V? anchor;
    MouseButtons drag;
    Point origin,previous;
    bool moved;
    Size field;
    RectangleF scaleBar;
    Point? pointer;
    Landmark Hovered=>pointer.HasValue?art.Hit(pointer.Value,spatial:true):null;
    bool OverControls(Point point)=>Scene.Range.Bounds.Contains(point) || scaleBar.Contains(point) ||
        (point.X-47)*(point.X-47)+(point.Y-47)*(point.Y-47)<=30*30;
    void Hover(Point? pixel) {
        var before=Hovered;
        pointer=pixel;
        if(before!=Hovered)Invalidate(new Rectangle(0,0,Width,Header));
    }
    protected override void OnMouseLeave(EventArgs e)=>Hover(null);
    public VoxelView(MapArt source,Terrain3D scene,Action flat,Action fold,Action<V> pin) {
        art=source;Scene=scene;this.pin=pin;Dock=DockStyle.Fill;DoubleBuffered=true;ResizeRedraw=true;BackColor=Sea;
        AccessibleName="3D 地图";
        Button Add(string title,Action action) {
            var button=Explorer.MapButton(title,0,9,88);
            button.Click+=(s,e)=>{action();if(!IsDisposed){Focus();Invalidate();}};
            Controls.Add(button);return button;
        }
        passages=Add("",()=>{Scene.TogglePassages();UpdatePassages();});
        UpdatePassages();
        layers=Add("只看本层",()=>{only=!only;UpdateLayers();});
        Add("回到位置",ResetView);
        Add("收起  M",fold);
        var toggle=Add("2D 地图",flat);
        toggle.ForeColor=Gold;toggle.FlatAppearance.BorderColor=Gold;
        Home();
    }
    void UpdatePassages() {
        passages.Text=Scene.ShowPassages?"通道透视  开":"通道透视  关";
        passages.ForeColor=Scene.ShowPassages?Color.FromArgb(166,223,255):Muted;
    }
    void UpdateLayers()=>layers.Text=only?"显示多层":"只看本层";
    public void ResetView() {Scene.Range.Reset();Home();}
    void Home() {
        yaw=.58f;pitch=.82f;zoom=1;anchor=null;only=false;
        UpdateLayers();Invalidate();
    }
    protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        int n=Controls.Count;
        if(n==0)return;
        int gap=Ui.Px(8);
        int w=Math.Min(Ui.Px(124),Math.Max(1,(Width-Ui.Px(24))/n-gap));
        for(int i=0;i<n;i++)Controls[i].SetBounds(Width-Ui.Px(16)-w-(n-1-i)*(w+gap),Height-Ui.Px(52),w,Ui.Px(36));
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        if(e.Y<Header || (e.Button!=MouseButtons.Left && e.Button!=MouseButtons.Right))return;
        Hover(null);
        var panel=Scene.Range;
        var p=FieldPoint(e);
        if(panel.Bounds.Contains(p)) {
            if(e.Button==MouseButtons.Left) {
                Focus();
                if(!panel.Collapsed && p.Y>=panel.Bounds.Top+39){only=false;UpdateLayers();}
                panel.Begin(p);Capture=panel.Dragging;Invalidate();
            }
            return;
        }
        Focus();origin=previous=e.Location;moved=false;drag=e.Button;Capture=true;Cursor=Cursors.SizeAll;
    }
    bool IsDrag(Point p)=>Math.Abs(p.X-origin.X)+Math.Abs(p.Y-origin.Y)>=Ui.Px(4);
    protected override void OnMouseMove(MouseEventArgs e) {
        if(Scene.Range.Dragging) {
            var range=Scene.Range;
            var before=(range.Low,range.High,range.Automatic);
            range.Move(FieldPoint(e).Y);Cursor=Cursors.SizeNS;
            if(before!=(range.Low,range.High,range.Automatic))Invalidate();
            return;
        }
        if(drag==MouseButtons.None) {
            Hover(e.Y<Header || OverControls(FieldPoint(e))?null:new Point(e.X,e.Y-Header));
            return;
        }
        if(scale<=0 || previous==e.Location)return;
        if(!moved && !IsDrag(e.Location))return;
        moved=true;
        float x=e.X-previous.X,y=e.Y-previous.Y;
        previous=e.Location;
        if(drag==MouseButtons.Right) {
            yaw-=x*.0054f;pitch=Math.Max(.18f,Math.Min(1.54f,pitch+y*.0048f));
        } else {
            var forward=new V(-right.Y,right.X,0);
            // Move the camera opposite the drag so the grabbed point follows the cursor.
            anchor=(anchor??center)-(right*x+forward*(y/(float)Math.Sin(pitch)))/scale;
            var bounds=art.World.Bounds;
            anchor=V.Min(bounds.high,V.Max(bounds.low,anchor.Value));
        }
        Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        if(Scene.Range.Dragging && e.Button==MouseButtons.Left) {
            Scene.Range.Move(FieldPoint(e).Y);Scene.Range.End();Capture=false;Invalidate();return;
        }
        if(drag==MouseButtons.None || e.Button!=drag)return;
        bool click=!moved && !IsDrag(e.Location);
        drag=MouseButtons.None;Capture=false;
        if(!click || art.Player==null || e.Y<Header || !ClientRectangle.Contains(e.Location) ||
           field.Width!=Width || field.Height!=Height-Header)return;
        var point=FieldPoint(e);
        if(OverControls(point))return;
        if(e.Button==MouseButtons.Right) {
            art.Route.Set(null);Invalidate();return;
        }
        var pixel=new Point(e.X,e.Y-Header);
        var target=art.Hit(pixel,spatial:true)?.Point??Scene.Pick(art.Route,pixel);
        if(!target.HasValue)return;
        if(ModifierKeys.HasFlag(Keys.Control))pin(target.Value);
        else {art.Route.Set(target);art.Route.Update(art.Player.Point);}
        Invalidate();
    }
    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if(!Capture){Scene?.Range.End();drag=MouseButtons.None;Cursor=Cursors.Default;Invalidate();}
    }
    protected override void OnMouseWheel(MouseEventArgs e) {
        var p=FieldPoint(e);
        if(Scene.Range.Dragging)return;
        if(Scene.Range.Bounds.Contains(p)) {
            if(Scene.Range.Collapsed)return;
            only=false;UpdateLayers();
            Scene.Range.Wheel(p,e.Delta);
        } else if((ModifierKeys&Keys.Shift)!=0) {
            only=false;UpdateLayers();
            Scene.Range.NudgeTop(art.Stack.Height,e.Delta/120);
        } else {
            float next=Math.Max(Scene.Hardware?.35f:.5f,Math.Min(5,zoom*(float)Math.Pow(1.2,e.Delta/120.0)));
            if(next==zoom)return;
            zoom=next;
        }
        Invalidate();
    }
    PointF Screen(V point) {
        V p=point-center;
        return new PointF(field.Width*.5f+V.Dot(p,right)*scale,field.Height*.5f+V.Dot(p,down)*scale);
    }
    protected override void OnPaint(PaintEventArgs e) {
        if(art.Player==null || Width<=0 || Height<=Header)return;
        var g=e.Graphics;
        field=new Size(Width,Height-Header);
        var player=art.Player.Point;player.Z=art.Stack.Height;
        center=anchor??player;center.Z=only?player.Z:Scene.FocusHeight(player.Z);
        var depth=Scene.Range;
        var units=Ui.Units(field);
        depth.Layout(new Size(units.Width,units.Height-54));
        float s=(float)Math.Sin(yaw),c=(float)Math.Cos(yaw),rise=(float)Math.Sin(pitch);
        right=new V(c,-s,0);down=new V(s*rise,c*rise,-(float)Math.Cos(pitch));
        scale=zoom*Math.Min(field.Width*.46f,field.Height*.65f)/Overlay.Radius;
        // Project a viewport corner back onto the ground. Limit the distance
        // at grazing angles, where a small tilt can reveal most of the world.
        float across=field.Width*.5f/scale,along=field.Height*.5f/(scale*rise);
        int radius=Math.Min(Scene.MaxRadius,(int)Math.Ceiling(Math.Sqrt(across*across+along*along)));
        var state=g.Save();
        g.TranslateTransform(0,Header);
        Grid(g,radius);
        Scene.Draw(g,art.Route,field,center,right,down,scale,player,radius,moving:drag!=MouseButtons.None || depth.Dragging,only:only);
        Decorate(g,art,Scene,player,field);
        Ui.Apply(g);
        if(!Scene.HasTerrain)MapArt.Text(g,Scene.Loading?"正在读取附近的地形":"当前范围没有可显示的地形，点击“回到位置”返回角色处",units.Width*.5f,units.Height*.66f,White,null,true);
        Dial(g,units.Height,scale/Ui.Factor);
        depth.Draw(g,player.Z,false);
        g.Restore(state);
        using(var panel=new SolidBrush(Color.FromArgb(27,39,39)))g.FillRectangle(panel,0,0,Width,Header);
        var title=new Rectangle(Ui.Px(18),0,Math.Max(0,Width-Ui.Px(36)),Header);
        if(Hovered is Landmark mark) {
            TextRenderer.DrawText(g,art.Describe(mark),Font,title,White,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            return;
        }
        string area=art.World.AreaAt(player);
        string status=art.Route.Goal.HasValue?"     "+art.Route.Status:"";
        string range=only?"本层 ±2.5 m":depth.Automatic?Scene.RoofCut?"通道内 · 已隐藏顶部":"自动跟随":$"{depth.Low} ～ {depth.High} m";
        if(Scene.ShowPassages && Width>=Ui.Px(840)) {
            title.Width-=Ui.Px(208);
            TextRenderer.DrawText(g,"浅蓝轮廓标出被挡住的路面",Font,new Rectangle(Width-Ui.Px(226),0,Ui.Px(208),Header),
                passages.ForeColor,TextFormatFlags.Right|TextFormatFlags.VerticalCenter);
        }
        if(title.Width>Ui.Px(55))TextRenderer.DrawText(g,$"3D 地图  ·  {(Scene.Hardware?"GPU":"CPU")}    /    {area}      {(art.Live?"脚下":"上次位置")} {player.Z:F1} m     {range}{status}",
            Font,title,White,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
    }
    public static void DrawMini(Graphics g,Size size,MapArt art,Terrain3D scene) {
        var player=art.Player.Point;player.Z=art.Stack.Height;
        g.Clear(Sea);
        // North stays up on the compass regardless of the large map's orbit or pan.
        var focus=player;focus.Z=scene.FocusHeight(player.Z);
        scene.Draw(g,art.Route,size,focus,V.UnitX,new V(0,.8f,-.6f),size.Width*.65f/Overlay.Radius,
            player,Overlay.Radius,true);
        Decorate(g,art,scene,player,size);
        var state=g.Save();
        art.Ui.Apply(g);art.Dial(g);
        g.Restore(state);
    }
    static void Decorate(Graphics g,MapArt art,Terrain3D terrain,V player,Size size) {
        bool mini=art.Mini;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
        art.Draw3DOverlays(g,terrain,size,player);
        if(terrain.Visible(player))Arrow(g,art,terrain,player,mini);
    }
    void Grid(Graphics g,int r) {
        using(var pen=new Pen(Color.FromArgb(24,Muted))) {
            int step=r>100?10:5;
            for(int i=-(r/step)*step;i<=r;i+=step) {
                float span=(float)Math.Sqrt(r*r-i*i);
                g.DrawLine(pen,Screen(center+new V(-span,i,0)),Screen(center+new V(span,i,0)));
                g.DrawLine(pen,Screen(center+new V(i,-span,0)),Screen(center+new V(i,span,0)));
            }
        }
    }
    static void Arrow(Graphics g,MapArt art,Terrain3D terrain,V player,bool mini) {
        var p=terrain.Screen(player);
        double angle=art.Player.Yaw*Math.PI/180;
        var tip=terrain.Screen(player+new V((float)Math.Sin(angle),-(float)Math.Cos(angle),0));
        var saved=g.Save();
        g.TranslateTransform(p.X,p.Y);
        art.Ui.Apply(g);
        if(mini)g.ScaleTransform(.82f,.82f);
        g.RotateTransform((float)(Math.Atan2(tip.X-p.X,p.Y-tip.Y)*180/Math.PI));
        var shape=new[]{new PointF(0,-16),new PointF(11,12),new PointF(0,7),new PointF(-11,12)};
        using(var line=new Pen(Ink,5){LineJoin=LineJoin.Round})
        using(var fill=new SolidBrush(art.Live?Gold:White)) {
            g.DrawPolygon(line,shape);g.FillPolygon(fill,shape);
            fill.Color=art.Live?Color.FromArgb(255,237,168):Muted;
            g.FillPolygon(fill,new[]{shape[0],shape[2],shape[3]});
        }
        g.Restore(saved);
    }
    void Dial(Graphics g,int height,float scale) {
        float northX=-right.Y,northY=-down.Y;
        float length=(float)Math.Sqrt(northX*northX+northY*northY);
        northX/=length;northY/=length;
        float y=height-26;
        using(var rim=new Pen(Gold,1.5f))
        using(var bg=new SolidBrush(Color.FromArgb(224,Ink))) {
            g.FillEllipse(bg,17,17,60,60);g.DrawEllipse(rim,17,17,60,60);
            g.DrawLine(rim,47-15*northX,47-15*northY,47+10*northX,47+10*northY);
            MapArt.Text(g,"N",47+19*northX,47+19*northY,Gold,Tiny);
            float span=scale>22?2:scale>12?5:10;
            scaleBar=new RectangleF(16,y-25,span*scale+20,36);
            g.FillRectangle(bg,scaleBar);
            g.DrawLines(rim,new[]{new PointF(26,y-5),new PointF(26,y),new PointF(26+span*scale,y),new PointF(26+span*scale,y-5)});
            MapArt.Text(g,span+" m",26+span*scale*.5f,y-13,White,Tiny);
        }
    }
}
}
