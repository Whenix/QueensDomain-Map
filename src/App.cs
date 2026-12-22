using System;
using System.IO;
#if QUEENS_NATIVE
using Control=QueensMap.MapSurface;
#else
using System.Windows.Forms;
#endif
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using Stopwatch=System.Diagnostics.Stopwatch;
using static QueensMap.MapArt;
namespace QueensMap {
using V=Vector3;
#if QUEENS_NATIVE
static class Overlay { internal const int Radius=45; }
#else
static class App {
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [STAThread] static void Main(string[] args) {
        SetProcessDPIAware();
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
        using(var guard=new Mutex(true,"Local\\QueensMap.Explorer",out bool first)) {
            if(!first){if(!args.Contains("--mod"))MessageBox.Show("地图正在运行。切回游戏按 M 查看大地图。","女王魔域");return;}
            try {
                string pak=Game.FindPak(args.FirstOrDefault());
                if(pak==null) {
                    using(var dialog=new OpenFileDialog{Title="选择女王魔域地图包",Filter="QueensDomain|QueensDomain-WindowsNoEditor.pak"}) {
                        if(dialog.ShowDialog()!=DialogResult.OK)return; pak=dialog.FileName;
                    }
                }
                var w=new World(pak);
                string directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QueensMap");
                using(var view=new Explorer(w,new Trail(directory))) {
                    view.FormClosed+=(o,e)=>Application.ExitThread();
                    view.Start();
                    Application.Run();
                }
            }catch(Exception ex){MessageBox.Show("无法打开地图。\n"+ex.Message,"女王魔域地图",MessageBoxButtons.OK,MessageBoxIcon.Warning);}
        }
    }
}

sealed class Overlay:Form {
    public readonly MapArt Art;
    public Terrain3D Scene;
    internal const int Radius=45;
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window,out Rectangle r);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window,ref Point origin);
    protected override bool ShowWithoutActivation=>true;
    protected override CreateParams CreateParams {
        get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x00080000|0x20|0x80;return p;}
    }
    public Overlay(MapArt art) {
        Art=art;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
        StartPosition=FormStartPosition.Manual; DoubleBuffered=true;TopMost=true;
        Opacity=.999; BackColor=Sea;AutoScaleMode=AutoScaleMode.None;
    }
    public static Rectangle Viewport(IntPtr game) {
        Point origin=Point.Empty;
        if(game==IntPtr.Zero || !GetClientRect(game,out var r) || !ClientToScreen(game,ref origin))return Rectangle.Empty;
        return new Rectangle(origin,r.Size);
    }
    public void UpdateView(IntPtr game,bool active,bool redraw) {
        var rect=active && Art.Live?Viewport(game):Rectangle.Empty;
        if(rect.Height<300) {if(Visible)Hide();return;}
        int side=Math.Max(207,(int)(rect.Height*.22f)), margin=rect.Height/120;
        var box=new Rectangle(rect.Right-side-margin,rect.Top+margin,side,side);
        var ui=new UiScale(rect.Size);
        if(Art.Ui.Factor!=ui.Factor){Art.Ui=ui;redraw=true;}
        if(Bounds!=box) {
            Bounds=box;
            using(var path=new GraphicsPath()) {
                path.AddEllipse(1,1,side-2,side-2);
                var old=Region;Region=new Region(path);old?.Dispose();
            }
            redraw=true;
        }
        Art.Scale=side*.5f/Radius;
        if (!Visible)Show();
        if(redraw)Invalidate();
    }
    Bitmap buffer;
    readonly double[] drawMs=new double[128];
    int draws,over20,tileFrames,points;
    public bool TimingsReady=>draws==drawMs.Length;
    public string TakeTimings() {
        if(draws==0)return "";
        Array.Sort(drawMs,0,draws);
        double median=(drawMs[(draws-1)/2]+drawMs[draws/2])/2;
        double p95=drawMs[(int)Math.Ceiling(draws*.95)-1];
        var text=FormattableString.Invariant($" miniDraws={draws} medianMs={median:F2} p95Ms={p95:F2} maxMs={drawMs[draws-1]:F2} over20ms={over20} tileFrames={tileFrames} trailPoints={points}");
        draws=over20=tileFrames=0;
        return text;
    }
    protected override void OnPaintBackground(PaintEventArgs e) {}
    protected override void OnPaint(PaintEventArgs e) {
        if(Art.Player==null || Width<1)return;
        long start=Stopwatch.GetTimestamp();
        if(Scene!=null) {
            VoxelView.DrawMini(e.Graphics,ClientSize,Art,Scene);
            return;
        }
        if(buffer==null || buffer.Width!=Width*2) {
            buffer?.Dispose();buffer=new Bitmap(Width*2,Height*2);
        }
        using(var g=Graphics.FromImage(buffer)) {g.ScaleTransform(2,2);Art.Draw(g,ClientSize);}
        e.Graphics.InterpolationMode=InterpolationMode.Bilinear;
        e.Graphics.PixelOffsetMode=PixelOffsetMode.Half;
        e.Graphics.DrawImage(buffer,ClientRectangle);
        // Time the real overlay including downsampling. Keep disk I/O out of the paint callback.
        if(!TimingsReady) {
            double elapsed=(Stopwatch.GetTimestamp()-start)*1000.0/Stopwatch.Frequency;
            drawMs[draws++]=elapsed;
            if(elapsed>20)over20++;
            if(Art.TilesPainted>0)tileFrames++;
            points=Art.Trail.Available && Art.Trail.Keep?Art.Trail.Samples.Count:Art.Trail.Recent.Count;
        }
    }
    protected override void Dispose(bool disposing) {
        if(disposing){Scene?.Dispose();buffer?.Dispose();Art.Dispose();}
        base.Dispose(disposing);
    }
}
#endif

sealed class Canvas:Control {
    public readonly MapArt Art;
    UiScale Ui=>Art.Ui;
    public Action<string> Hint;
    public Action<V> Pin;
    enum Frame { Player, Manual, Floor, World }
    Frame mode;
    public bool Follow=>mode==Frame.Player;
    public bool Overview=>mode==Frame.Floor;
    public bool WholeMap=>mode==Frame.World;
    public bool Preview=>landmark.HasValue;
    public const float HomeZoom=5.25f;
    V? landmark;
    V framedFrom;
    bool held,moved;
    Point origin;
    V initial;
    public Canvas(MapArt art){
        Art=art;Cursor=Cursors.Cross;
#if !QUEENS_NATIVE
        BackColor=Sea;DoubleBuffered=true;ResizeRedraw=true;Dock=DockStyle.Fill;
#endif
        Art.Depth=new DepthRange(art.Route);
        Art.Depth.Layout(Ui.Units(ClientSize));
    }
    protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        Art?.Depth?.Layout(Ui.Units(ClientSize));
        if(WholeMap && Width>0 && Height>0)FitWorld();
        else if(Overview && Width>0 && Height>0)ShowFloor();
    }
    int paintFailures;
    public bool DrawFailed=>paintFailures>=2;
    protected override void OnPaint(PaintEventArgs e) {
        if(Art.Player==null || ClientSize.Width<=0 || ClientSize.Height<=0)return;
        try {
            Art.Draw(e.Graphics,ClientSize,cache:paintFailures==0);
            paintFailures=0;
        } catch(Exception error) {
            // WinForms stops painting a control after an exception escapes OnPaint.
            // Retry once on a fresh Graphics without the bitmap cache or worker strips.
            Art.DiscardFrame();
            if(DrawFailed)return;
            paintFailures++;
#if QUEENS_NATIVE
            System.Diagnostics.Debug.WriteLine(error);
#else
            try {
                var file=new FileInfo(Path.Combine(Art.Trail.DirectoryPath,"render-error.log"));
                using(var log=new StreamWriter(file.FullName,file.Exists && file.Length<65536)) {
                    log.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} 2D {Width}x{Height} zoom={Art.Zoom} attempt={paintFailures}");
                    log.WriteLine(error);
                }
            } catch(IOException){}catch(UnauthorizedAccessException){}
#endif
            if(!DrawFailed)Invalidate();
        }
    }
    public void Recenter(V position,float zoom,bool track) {
        Art.PassagePreview=null;
        Art.WorldView=false;
        mode=track?Frame.Player:Frame.Manual;landmark=track?(V?)null:position;
        Art.Center=position;Art.FloorZ=position.Z;Art.Zoom=zoom;
        Art.Depth.Track(position,Art.LimitToFloor);
        Art.Depth.Reset();
        Invalidate();
    }
    V FloorAnchor {
        get {var p=landmark??Art.Player.Point;p.Z=Art.FloorZ;return p;}
    }
    public void TrackDepth()=>Art.Depth.Track(FloorAnchor,Art.LimitToFloor);
    public void ShowFloor() {
        if(Art.WorldView)Art.Depth.Reset();
        Art.WorldView=false;
        framedFrom=FloorAnchor;
        var frame=Floors.Frame(Art.Route,framedFrom,Art.ThisFloorOnly,Ui.Units(ClientSize));
        Art.Center=frame.center;Art.Zoom=frame.zoom;
        mode=Frame.Floor;Invalidate();
    }
    public void ShowWorld() {
        if(Preview)Art.FloorZ=Art.Stack.Height;
        Art.PassagePreview=null;
        landmark=null;
        TrackDepth();
        Art.Depth.ShowAll();
        Art.WorldView=true;
        mode=Frame.World;
        FitWorld();
    }
    // Resizing and reopening only reframe the map. Keep any range chosen after the button press.
    public void FitWorld() {
        int width=Math.Max(1,Art.Depth.Bounds.Left);
        var frame=Floors.WorldFrame(Art.World,Art.FloorZ,new Size(width,Ui.Units(Height)));
        Art.Zoom=frame.zoom;
        Art.Center=frame.center+new V((Width-Ui.Px(width))/(2*Art.Scale),0,0);
        Invalidate();
    }
    public void TrackFloor(float height) {
        // Dragging detaches the camera in XY only. A deliberately selected landmark keeps its own Z.
        if(landmark.HasValue)return;
        Art.FloorZ=height;
        TrackDepth();
        if(WholeMap)return;
        if(Follow){Art.Center=Art.Player.Point;return;}
        if(Math.Abs(framedFrom.Z-height)<=2.5f && V.DistanceSquared(framedFrom,FloorAnchor)<=900)return;
        if(Overview) {if(Visible)ShowFloor();}
        else if(!held){mode=Frame.Player;Art.Center=FloorAnchor;Art.Zoom=HomeZoom;Invalidate();}
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        var point=Ui.Units(e.Location);
        if(Art.Depth.Bounds.Contains(point)) {
            Focus();held=false;moved=true;
            if(e.Button==MouseButtons.Left) {
                Art.Depth.Begin(point);Art.Depth.Layout(Ui.Units(ClientSize));
                Capture=Art.Depth.Dragging;
                Invalidate();
            }
            return;
        }
        Focus();origin=e.Location;held=e.Button==MouseButtons.Left;moved=false;initial=Art.Center;Capture=held;
    }
    protected override void OnMouseCaptureChanged(EventArgs e) {
        base.OnMouseCaptureChanged(e);
        if(!Capture){Art?.Depth?.End();held=false;}
    }
    protected override void OnMouseMove(MouseEventArgs e) {
        if(Art.Depth.Dragging) {
            Art.Depth.Move(Ui.Units(e.Location).Y);Cursor=Cursors.SizeNS;Invalidate();return;
        }
        if(held) {
            int dx=e.X-origin.X,dy=e.Y-origin.Y;
            if(Math.Abs(dx)+Math.Abs(dy)<Ui.Px(4) && !moved)return;
            if(!moved)framedFrom=FloorAnchor;
            moved=true;mode=Frame.Manual;Cursor=Cursors.SizeAll;Art.Center=initial-new V(dx/Art.Scale,dy/Art.Scale,0);Invalidate();
            return;
        }
        if(Art.Depth.Bounds.Contains(Ui.Units(e.Location))) {
            Cursor=Cursors.Hand;
            Hint(Art.Depth.Collapsed?"点击展开查看深度。":
                Art.WorldView?"当前为全游戏地图，深度条筛选地形和地标。点“回到位置”或“本层全图”查看水面。":
                "自动分层保留周围道路，重叠时优先显示脚下这层。拖动数字调整范围，滚轮微调 1 米，拖动中段平移。");
            return;
        }
        Cursor=Cursors.Cross;
        var m=Art.Hit(e.Location);
        if(m==null)Hint(null);
        else if(m is Passage door) {
            float dz=door.To.Point.Z-door.From.Point.Z;
            Hint($"传送回廊  ·  {door.Name}     {(dz>=0?"上升":"下降")} {Math.Abs(dz):F1} 米     Shift + 左键查看落点");
        }
        else if(m.Kind==Kind.Passage) {
            var exits=Art.World.MarksByKind[Kind.Passage].OfType<Passage>().Where(d=>d.From==m).Select(d=>d.To.Name);
            Hint("传送回廊  ·  可到"+string.Join("、",exits)+"     Shift + 左键查看入口");
        }
        else Hint(Art.Describe(m));
    }
    protected override void OnMouseLeave(EventArgs e)=>Hint(null);
    internal void PreviewPassage(Landmark mark) {
        var door=mark as Passage;
        Recenter((door?.To??mark).Point,8,false);
        Art.PassagePreview=door;
        Hint(door==null?"两侧入口通往不同的回廊。":"传送落点  ·  "+door.To.Name+"     缩小地图可查看两端，点“回到位置”返回角色所在处");
    }
    protected override void OnMouseUp(MouseEventArgs e) {
        var point=Ui.Units(e.Location);
        if(Art.Depth.Dragging) {Art.Depth.Move(point.Y);Art.Depth.End();Invalidate();}
        Capture=false;held=false;Cursor=Cursors.Cross;
        if(moved || paintFailures!=0 || Art.Player==null || Art.Depth.Bounds.Contains(point))return;
        if(e.Button==MouseButtons.Right) Art.Route.Set(null);
        else if(e.Button==MouseButtons.Left) {
            if(ModifierKeys==Keys.Shift && Art.Hit(e.Location) is Landmark mark && mark.Kind==Kind.Passage) {
                PreviewPassage(mark);return;
            }
            var selected=Art.Target(e.Location);
            if(!selected.HasValue){Hint("这里没有可选的路面。可拖动深度条查看水面以下的道路。");return;}
            var target=selected.Value;
            if(ModifierKeys.HasFlag(Keys.Control))Pin(target);
            else {Art.Route.Set(target);Art.Route.Update(Art.Player.Point);}
        }
        Hint(null);Invalidate();
    }
    protected override void OnMouseWheel(MouseEventArgs e) {
        var mouse=Ui.Units(e.Location);
        if(Art.Depth.Dragging || Art.Depth.Bounds.Contains(mouse)) {
            Art.Depth.Wheel(mouse,e.Delta);Invalidate();return;
        }
        var point=Art.Position(e.Location);
        float zoom=Math.Max(.12f,Math.Min(50,Art.Zoom*(float)Math.Pow(1.24,e.Delta/120.0)));
        if(zoom==Art.Zoom)return;
        if(!Follow){framedFrom=FloorAnchor;mode=Frame.Manual;}
        Art.Zoom=zoom;
        if(!Follow || !Art.Live)Art.Center+=point-Art.Position(e.Location);
        Invalidate();
    }
}

#if !QUEENS_NATIVE
sealed class Explorer:Form {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,int flags,int key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr handle);
    const int MapHotkeyId=1,ViewHotkeyId=2,NoRepeat=0x4000;
    bool menu;
    bool keysOn,anyFailed,alternateMapKey;
    readonly MiniShortcut shortcut;
    readonly Button shortcutButton;
    bool choosingKey,viewKeyOn,viewConflict;
    string keyHint;
    readonly Game game=new Game();
    readonly Receiver receiver=new Receiver();
    readonly LootFeed lootFeed;
    readonly World world;
    readonly Trail trail;
    readonly Route route;
    readonly DepthRange spatialDepth;
    bool showPassages=true;
    readonly Canvas map;
    readonly Panel bar;
    VoxelView volume;
    bool large3D,mini3D;
    Control ActiveMap=>(Control)volume??map;
    readonly MapArt large,mini;
    readonly Overlay overlay;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=80};
    readonly Label source,place,status,stats;
    readonly ComboBox locations;
    readonly Button layers;
    readonly Color panel=Color.FromArgb(27,39,39);
    int ticks;
    float ground;
    readonly MapSession session;
    readonly MapViewState view;
    string preferenceWarning;
    string hover;
    bool updateMini,updateLarge;
    const int Rail=267;
    UiScale Ui=>large.Ui;
    readonly Action layoutControls;
    internal static Button MapButton(string text,int x,int y,int width) {
        var button=new Button {FlatStyle=FlatStyle.Flat,Text=text,Location=new Point(x,y),Size=new Size(width,36),
            ForeColor=White,BackColor=Color.FromArgb(39,55,54),Cursor=Cursors.Hand,TabStop=false};
        button.FlatAppearance.BorderSize=width>40?1:0;
        button.FlatAppearance.BorderColor=Color.FromArgb(77,93,84);
        button.FlatAppearance.MouseOverBackColor=Color.FromArgb(57,76,72);
        button.FlatAppearance.MouseDownBackColor=Color.FromArgb(67,77,65);
        return button;
    }
    public Explorer(World w,Trail history) {
        world=w;
        trail=history;
        lootFeed=new LootFeed(world,trail.DirectoryPath);
        session=new MapSession(trail,lootFeed);
        view=new MapViewState(session.State);
        route=new Route(w);
        spatialDepth=new DepthRange(route);
        large=new MapArt(w,trail,route,false,view);mini=new MapArt(w,trail,route,true,view);
        overlay=new Overlay(mini);
        Text="女王魔域   /   QueensMap";BackColor=Sea;ForeColor=White;
        AutoScaleMode=AutoScaleMode.None;Font=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);
        StartPosition=FormStartPosition.Manual;FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;TopMost=true;KeyPreview=true;Size=new Size(1260,790);
        bar=new Panel {Dock=DockStyle.Left,Width=Rail,BackColor=panel,AutoScroll=true};
        var footer=new Panel{Dock=DockStyle.Bottom,Height=41,BackColor=Ink};
        status=new Label{Dock=DockStyle.Fill,Padding=new Padding(15,0,6,0),AutoEllipsis=true,
            TextAlign=ContentAlignment.MiddleLeft,ForeColor=Muted};
        var credit=new Label{Name="Credit",Dock=DockStyle.Right,Width=120,Padding=new Padding(0,0,14,0),
            Text="whenix制作\nby GPT-6.3 Astra",TextAlign=ContentAlignment.MiddleRight,
            Font=new Font(Font.FontFamily,11,FontStyle.Regular,GraphicsUnit.Pixel),ForeColor=Color.FromArgb(115,125,129)};
        footer.Controls.Add(status);footer.Controls.Add(credit);
        map=new Canvas(large){Pin=point=>{session.Pin(point);updateMini=true;},Hint=s=>{hover=s;Message();}};
        Controls.Add(map);Controls.Add(footer);Controls.Add(bar);
        var section=bar;
        Label LabelAt(string text,int y,int height,Color color,int size=14,bool bold=false){
            var l=new Label{AutoSize=false,Text=text,Location=new Point(18,y),Size=new Size(Rail-34,height),
                Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel),
                TextAlign=ContentAlignment.MiddleLeft,ForeColor=color};
            section.Controls.Add(l);return l;
        }
        Button Btn(string t,int x,int y,int width,Action action) {
            var button=MapButton(t,x,y,width);
            button.Click+=(o,e)=>{action();map.Invalidate();updateMini=true;Sync();};section.Controls.Add(button);return button;
        }
        var heading=LabelAt("女王魔域",15,43,White,25,true);
        heading.Paint+=(o,e)=>{
            var g=e.Graphics;
            Ui.Apply(g);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TranslateTransform(210,21);
            using(var pen=new Pen(Color.FromArgb(148,129,88)))
            using(var brass=new SolidBrush(Gold)) {
                g.DrawLine(pen,-86,0,-23,0);g.DrawEllipse(pen,-12,-12,24,24);
                for(int i=0;i<4;i++) {
                    var needle=new[]{new PointF(0,-18),new PointF(4,-4),PointF.Empty,new PointF(-4,-4)};
                    g.DrawPolygon(pen,needle);
                    g.FillPolygon(brass,new[]{needle[0],needle[1],needle[2]});
                    g.RotateTransform(90);
                }
            }
        };
        source=LabelAt("",57,26,Green,13);
        place=LabelAt("",83,32,White,15,true);
        stats=LabelAt("",114,26,Muted,13);
        var viewFont=new Font(Font.FontFamily,11,FontStyle.Regular,GraphicsUnit.Pixel);
        Btn("回到位置",19,151,70,Home).Font=viewFont;
        Btn("本层全图",93,151,70,map.ShowFloor).Font=viewFont;
        var worldButton=Btn("全游戏地图",167,151,81,map.ShowWorld);
        worldButton.Font=viewFont;worldButton.ForeColor=Gold;
        worldButton.MouseEnter+=(o,e)=>map.Hint("显示所有区域，恢复全部深度。小地图的分层设置保持不变。");
        worldButton.MouseLeave+=(o,e)=>map.Hint(null);
        LabelAt("地标定位",202,24,Gold,13,true);
        var spatial=MapButton("3D 地图",0,0,132);
        spatial.ForeColor=Gold;spatial.FlatAppearance.BorderColor=Gold;
        spatial.Click+=(o,e)=>SelectView(true);
        map.Controls.Add(spatial);
        void Place3D() {
            int bottom=map.Height-Ui.Px(16)-spatial.Height;
            int right=map.Width-Ui.Px(16);
            if(bottom<Ui.Px(16+452+8))right-=spatial.Width+Ui.Px(8);
            spatial.Location=new Point(Math.Max(0,right-spatial.Width),Math.Max(0,bottom));
        }
        map.Resize+=(o,e)=>Place3D();
        Place3D();
        locations=new ComboBox {Location=new Point(19,231),Width=229,DropDownStyle=ComboBoxStyle.DropDownList,
            DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=25,DropDownWidth=330,FlatStyle=FlatStyle.Flat,BackColor=Ink,ForeColor=White};
        locations.DrawItem+=(o,e)=>{
            if(e.Index<0)return;
            bool active=(e.State&DrawItemState.Selected)!=0;
            using(var bg=new SolidBrush(active?Color.FromArgb(54,75,70):Ink))e.Graphics.FillRectangle(bg,e.Bounds);
            var text=Rectangle.Inflate(e.Bounds,-Ui.Px(6),0);
            TextRenderer.DrawText(e.Graphics,locations.Items[e.Index].ToString(),Font,text,active?Gold:White,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        };
        var spots=world.Locations.Values.ToList();
        locations.Enabled=spots.Count>0;
        locations.Items.Add(locations.Enabled?"选择晶石碑或飞翼祭坛":"地标数据不可用");
        foreach(var m in spots)locations.Items.Add(m.Title);locations.SelectedIndex=0;
        locations.SelectionChangeCommitted+=(o,e)=>{
            if(locations.SelectedIndex<1)return;
            var pt=spots[locations.SelectedIndex-1];map.Recenter(pt.Point,6,false);Sync();
            locations.SelectedIndex=0;map.Focus();
        };
        bar.Controls.Add(locations);
        layers=Btn("",19,273,229,Layer);
        var keep=new CheckBox{Name="KeepTrail",Text="开启足迹保留",Location=new Point(20,316),
            Size=new Size(130,28),Checked=trail.Keep,ForeColor=White,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
        var duration=LabelAt("",319,23,Muted,12);
        duration.SetBounds(152,319,95,23);
        duration.Text=trail.Keep?"最近 2 公里":"最近 10 秒";
        keep.CheckedChanged+=(o,e)=>{
            preferenceWarning=trail.SetKeep(keep.Checked)?null:"足迹偏好无法保存，本次切换仍然有效。";
            duration.Text=trail.Keep?"最近 2 公里":"最近 10 秒";
            map.Invalidate();updateMini=true;
        };
        keep.MouseEnter+=(o,e)=>map.Hint("开启后保留最近 2 公里的足迹，传送不计距离。关闭时只显示最近 10 秒，手动标记始终保留。");
        keep.MouseLeave+=(o,e)=>map.Hint(null);
        bar.Controls.Add(keep);
        var prefs=new LootPreferences(trail.DirectoryPath);
        view.MiniNoSpoilers=prefs.MiniNoSpoilers;
        var noSpoilers=new CheckBox{Name="MiniNoSpoilers",Text="小地图不剧透",Location=new Point(keep.Left,keep.Bottom),
            Size=keep.Size,Checked=view.MiniNoSpoilers,ForeColor=White,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
        // WinForms scales the label but keeps the native check glyph at the desktop DPI.
        void DrawOption(object sender,PaintEventArgs e) {
            if(Ui.Factor<=1)return;
            var option=(CheckBox)sender;
            var g=e.Graphics;
            g.Clear(option.BackColor);
            int side=Ui.Px(16),y=(option.Height-side)/2;
            using(var fill=new SolidBrush(option.Checked?Green:Color.FromArgb(123,165,164)))
                g.FillRectangle(fill,0,y,side,side);
            g.DrawRectangle(Pens.White,0,y,side,side);
            if(option.Checked) {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var pen=new Pen(Ink,2*Ui.Factor))g.DrawLines(pen,new[]{
                    new Point(Ui.Px(3),y+Ui.Px(8)),new Point(Ui.Px(7),y+Ui.Px(12)),new Point(Ui.Px(14),y+Ui.Px(4))});
            }
            var label=new Rectangle(Ui.Px(20),0,option.Width-Ui.Px(20),option.Height);
            TextRenderer.DrawText(g,option.Text,option.Font,label,option.ForeColor,TextFormatFlags.Left|TextFormatFlags.VerticalCenter);
            if(option.Focused)ControlPaint.DrawFocusRectangle(g,label,White,option.BackColor);
        }
        keep.Paint+=DrawOption;noSpoilers.Paint+=DrawOption;
        noSpoilers.MouseEnter+=(o,e)=>map.Hint("小地图隐藏 NPC、宝箱、暗格和散落物品。大地图仍按下方筛选显示。");
        noSpoilers.MouseLeave+=(o,e)=>map.Hint(null);
        bar.Controls.Add(noSpoilers);
        int toggleTop=noSpoilers.Bottom+7;
        var filters=new Panel{Name="LootFilters",Location=new Point(0,toggleTop+43),Size=new Size(Rail-18,147),Visible=false};
        var actions=new Panel{Location=filters.Location,Size=new Size(Rail-18,326)};
        bar.Controls.AddRange(new Control[]{filters,actions});
        void SaveFilters() {
            preferenceWarning=prefs.Save()?null:"无法保存物品提示偏好，本次选择仍然有效。";
        }
        const string openLoot="开启 NPC 和物品提示";
        Button toggle=null;
        toggle=Btn(openLoot,19,toggleTop,229,ToggleLoot);
        toggle.Name="ToggleLoot";
        void ToggleLoot() {
            if(!prefs.Confirmed) {
                using(var prompt=new LootPrompt(Ui))
                    if(prompt.ShowDialog(this)!=DialogResult.OK)return;
                prefs.Confirmed=true;
            }
            prefs.Enabled=!prefs.Enabled;
            SaveFilters();ApplyFilters();map.Hint(null);
        }
        void ApplyFilters() {
            bool show=prefs.Enabled;
            bar.SuspendLayout();
            toggle.Text=show?"关闭 NPC 和物品提示":openLoot;
            if(show) {
                if(lootFeed.Enable())session.State.WaitForLoot(Environment.TickCount);
                else preferenceWarning="无法启动物品同步，暂时按存档进度显示。";
            } else {lootFeed.Dispose();session.State.ClearLive();}
            view.Items=show?prefs.Items:ItemGroup.None;
            filters.Visible=show;
            actions.Top=show?filters.Bottom:filters.Top;
            bar.ResumeLayout();
        }
        ApplyFilters();
        section=filters;
        string FilterTitle()=>view.MiniNoSpoilers?"大地图标记   ·   可多选":"标记筛选   ·   可多选";
        var filterTitle=LabelAt(FilterTitle(),0,25,Gold,13,true);
        noSpoilers.CheckedChanged+=(o,e)=>{
            view.MiniNoSpoilers=noSpoilers.Checked;
            filterTitle.Text=FilterTitle();
            preferenceWarning=prefs.SetMiniNoSpoilers(noSpoilers.Checked)?null:"无法保存小地图偏好，本次切换仍然有效。";
            updateMini=true;
        };
        for(int i=0;i<ItemIcons.Choices.Length;i++) {
            var (group,label,name)=ItemIcons.Choices[i];
            // Each button in the first row spans two of the six item columns.
            bool first=i<3;
            int column=first?2*i:i-3;
            var chip=Btn("",19+39*column,first?30:87,first?73:34,()=>{
                prefs.Items=view.Items=view.Items^group;SaveFilters();
                hover=null;Message();filters.Invalidate(true);
            });
            chip.Height=52;chip.FlatAppearance.BorderSize=0;chip.AccessibleName=name;
            chip.Paint+=(o,e)=>{
                bool on=(view.Items&group)==group;
                var color=on?ItemIcons.ColorOf(group):Muted;
                Ui.Apply(e.Graphics);
                float center=chip.Width*.5f/Ui.Factor;
                if(on) {
                    e.Graphics.Clear(Color.FromArgb(53,77,71));
                    using(var b=new SolidBrush(color))e.Graphics.FillRectangle(b,0,chip.Height/Ui.Factor-2,center*2,2);
                }
                ItemIcons.Draw(e.Graphics,group,center,15,23,color);
                MapArt.Text(e.Graphics,label,center,37,on?White:Muted,MapArt.Tiny);
            };
            chip.MouseEnter+=(o,e)=>map.Hint(group switch {
                ItemGroup.Npc=>"显示可交互的 NPC。获得记忆之镜后，还会显示尚未交谈的灵魂。",
                ItemGroup.Chest=>"显示或隐藏还没拿完的宝箱。",
                ItemGroup.Secret=>"显示或隐藏还没拿完的暗格。",
                _=>name+"   ·   点击显示或隐藏，可同时选择多类。"
            });
            chip.MouseLeave+=(o,e)=>map.Hint(null);
        }
        section=actions;
        LabelAt("地图操作",0,25,Gold,13,true);
        Btn("收起地图    M",19,30,229,()=>Fold(true));
        Btn("在脚下标记或取消",19,75,229,()=>session.Pin(view.Player.Point));
        LabelAt("滚轮缩放，按住左键拖动\n左键找路，右键清除路线\nCtrl + 左键添加或移除标记\nShift + 左键预览回廊落点",118,84,Muted,13);
        var legend=LabelAt("",206,28,Muted,13);
        legend.Paint+=(o,e)=>{
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            var state=g.Save();Ui.Apply(g);
            Symbol(g,Kind.Crystal,true,11,14,7);Symbol(g,Kind.Gate,true,82,14,7);Symbol(g,Kind.Passage,true,165,14,7);
            g.Restore(state);
            TextRenderer.DrawText(g,"晶石碑",legend.Font,new Point(Ui.Px(24),Ui.Px(5)),CrystalBlue);
            TextRenderer.DrawText(g,"飞翼祭坛",legend.Font,new Point(Ui.Px(94),Ui.Px(5)),Jade);
            TextRenderer.DrawText(g,"回廊",legend.Font,new Point(Ui.Px(178),Ui.Px(5)),Purple);
        };
        shortcut=new MiniShortcut(trail.DirectoryPath);
        LabelAt("地图快捷键",245,25,Gold,13,true);
        LabelAt("切换 2D / 3D",275,36,White,13).Width=106;
        shortcutButton=Btn(shortcut.Caption,126,275,72,()=>ChooseKey(!choosingKey));
        shortcutButton.Name="MiniShortcut";shortcutButton.ForeColor=Gold;
        shortcutButton.MouseEnter+=(o,e)=>map.Hint("点击后按下新键。大地图打开时切换大地图，收起后只切换小地图。");
        shortcutButton.MouseLeave+=(o,e)=>map.Hint(null);
        shortcutButton.Leave+=(o,e)=>ChooseKey(false);
        Btn("重置",203,275,45,()=>BindKey(MiniShortcut.Default)).Font=viewFont;
        // Always resize from the original bounds. Scaling the previous layout drifts
        // by a few pixels each time the player switches between 1440p and 4K.
        var normal=Font;
        var small=credit.Font;
        var controls=new[]{bar,filters,actions}.SelectMany(p=>p.Controls.Cast<Control>())
            .Select(c=>(control:c,bounds:c.Bounds,font:c.Font)).ToArray();
        layoutControls=()=>{
            bar.AutoScrollPosition=Point.Empty;
            bar.SuspendLayout();
            Ui.SetFont(this,normal);
            Ui.SetFont(credit,small);
            bar.Width=Ui.Px(Rail);footer.Height=Ui.Px(41);
            credit.Width=Ui.Px(120);credit.Padding=new Padding(0,0,Ui.Px(14),0);
            status.Padding=new Padding(Ui.Px(15),0,Ui.Px(6),0);
            foreach(var (control,b,font) in controls) {
                if(font!=normal)Ui.SetFont(control,font);
                control.SetBounds(Ui.Px(b.X),Ui.Px(b.Y),Ui.Px(b.Right)-Ui.Px(b.X),Ui.Px(b.Bottom)-Ui.Px(b.Y));
            }
            locations.ItemHeight=Ui.Px(25);locations.DropDownWidth=Ui.Px(330);
            actions.Top=prefs.Enabled?filters.Bottom:filters.Top;
            bar.ResumeLayout(true);
            spatial.Size=new Size(Ui.Px(132),Ui.Px(36));Place3D();
        };
        Sync();
        view.Player=new Pose(3871,-1723,145,0);
        ground=view.Player.Point.Z-.9f;
        Home();
        timer.Tick+=(o,e)=>Tick();
        KeyDown+=(o,e)=>{
            if(choosingKey) {
                e.SuppressKeyPress=true;
                if(e.KeyCode==Keys.Escape)ChooseKey(false);
                else BindKey(e.KeyData);
            } else if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;Fold(true);}
        };
        FormClosed+=(o,e)=>{timer.Stop();KeysActive(false);ViewKeyActive(false);volume?.Scene.Dispose();overlay.Close();large.Dispose();lootFeed.Dispose();session.Finish(receiver.Read());};
    }
    public void Start() {var window=Handle;receiver.Start();timer.Start();Tick();}
    void Fold(bool focus) {
        ChooseKey(false);
        Hide();updateMini=true;
        if(volume!=null) {
            if(mini3D)overlay.Scene=volume.Scene;
            ShowVolume(false);
        }
        if(focus && game.Window!=IntPtr.Zero)SetForegroundWindow(game.Window);
    }
    Terrain3D NewScene()=>new Terrain3D(route,spatialDepth,showPassages);
    void ReleaseScene(Terrain3D scene) {
        showPassages=scene.ShowPassages;
        scene.Dispose();
    }
    // A map button selects both views. Reopening M must not undo a subsequent
    // mini-only shortcut, even when the large scene has been released.
    void SelectView(bool show3D) {
        large3D=mini3D=show3D;
        ShowVolume(show3D);
    }
    void ShowVolume(bool show) {
        if(show==(volume!=null))return;
        SuspendLayout();
        if(show) {
            map.Hide();bar.Hide();
            volume=new VoxelView(large,overlay.Scene??NewScene(),()=>SelectView(false),()=>Fold(true),map.Pin);
            overlay.Scene=null;
            Controls.Add(volume);volume.BringToFront();
        } else {
            if(overlay.Scene!=volume.Scene)ReleaseScene(volume.Scene);
            volume.Dispose();volume=null;
            large.Hits.Clear();
            bar.Show();map.Show();
        }
        hover=null;
        ResumeLayout(true);
        if(Visible)ActiveMap.Focus();
        Message();
    }
    internal void FitWindow(Rectangle area) {
        var next=new UiScale(area.Size);
        area.Inflate(-area.Width/24,-area.Height/24);
        if(Bounds==area && next.Factor==Ui.Factor)return;
        SuspendLayout();
        if(next.Factor!=Ui.Factor) {
            float zoom=large.Zoom;
            large.Ui=next;
            large.Zoom=zoom;
            large.Hits.Clear();
            layoutControls();
        }
        Bounds=area;
        ResumeLayout(true);
        Invalidate(true);
    }
    void Expand() {
        if(Visible){Fold(true);return;}
        if(game.Window==IntPtr.Zero || !view.Live || menu)return;
        var area=Overlay.Viewport(game.Window);
        if(area.Height<300)return;
        overlay.Hide();FitWindow(area);
        if(map.Preview)Home();
        else if(map.Follow)map.TrackFloor(ground);
        else if(map.Overview)map.ShowFloor();
        else if(map.WholeMap)map.FitWorld();
        if(large3D)ShowVolume(true);
        Show();SetForegroundWindow(Handle);Activate();ActiveMap.Focus();
    }
    void Stats() {
        stats.Text=session.State.Disk==null?"":$"晶石碑   {Count(Kind.Crystal)}       祭坛   {Count(Kind.Gate)}";
    }
    string Count(Kind kind) {
        var marks=world.MarksByKind[kind];
        return marks.Count(session.State.Seen)+" / "+marks.Count();
    }
    void Home() {
        map.Recenter(view.Player.Point,Canvas.HomeZoom,true);map.TrackFloor(ground);Sync();
    }
    void Layer(){
        view.ThisFloorOnly=!large.LimitToFloor;
        if(large.WorldView)large.Depth.Reset();
        large.WorldView=false;
        map.TrackDepth();
        if(map.Overview)map.ShowFloor();
        hover=null;Message();
    }
    void Sync() {
        layers.Text=large.LimitToFloor?"查看本层":"自动分层";
    }
    void Message(){
        if(volume!=null) {
            status.Text=session.Warning??"左键寻路    右键清除路线    Ctrl + 左键标记或取消    左键拖动平移    右键拖动旋转    滚轮缩放    Shift + 滚轮调整上限    Esc 收起";
            return;
        }
        if(map.DrawFailed){status.Text="2D 绘制失败，请尝试缩放或切换视图。详情见 render-error.log。";return;}
        status.Text=keyHint??hover??session.Warning??preferenceWarning??(viewConflict?"地图切换键被占用，请在左侧重新设置。":route.Goal.HasValue?route.Status:alternateMapKey?"M 被占用，请用 Alt + M 展开或收起地图。":anyFailed?"部分快捷键被占用，可使用侧栏按钮":
             world.Limits==MapLimit.None?"":"部分游戏资源无法读取，已保留可用图层。详情见 status.log。");
    }
    void KeysActive(bool active) {
        if(active==keysOn)return;keysOn=active;anyFailed=false;alternateMapKey=false;
        if(!active){UnregisterHotKey(Handle,MapHotkeyId);return;}
        const int alt=0x0001;
        anyFailed=!RegisterHotKey(Handle,MapHotkeyId,NoRepeat,(int)Keys.M);
        if(anyFailed)alternateMapKey=RegisterHotKey(Handle,MapHotkeyId,NoRepeat|alt,(int)Keys.M);
    }
    void ChooseKey(bool start) {
        if(start){KeysActive(false);ViewKeyActive(false);}
        choosingKey=start;
        shortcutButton.Text=start?"请按键":shortcut.Caption;
        keyHint=start?"按一个字母、数字、标点或 F1 至 F11。M 用于大地图，Esc 取消。":null;
        Message();
    }
    void BindKey(Keys key) {
        ViewKeyActive(false);
        if(MiniShortcut.Name(key)==null) {
            keyHint="请换一个单键。M 用于大地图，Esc 取消。";
        } else if(!RegisterHotKey(Handle,ViewHotkeyId,NoRepeat,(int)key)) {
            keyHint="这个键已被占用，请换一个。";
        } else {
            UnregisterHotKey(Handle,ViewHotkeyId);
            if(shortcut.Save(key)){viewConflict=false;ChooseKey(false);return;}
            keyHint="快捷键未能保存，已保留原设置。";
        }
        Message();
    }
    bool LargeViewActive(IntPtr active)=>Visible && !choosingKey && !locations.DroppedDown &&
        (active==Handle || (active!=IntPtr.Zero && active==game.Window));
    void ViewKeyActive(bool active) {
        if(active==viewKeyOn)return;
        viewKeyOn=active;
        if(active)viewConflict=!RegisterHotKey(Handle,ViewHotkeyId,NoRepeat,(int)shortcut.Key);
        else if(!viewConflict)UnregisterHotKey(Handle,ViewHotkeyId);
    }
    void ToggleMini() {
        mini3D=overlay.Scene==null;
        if(mini3D)overlay.Scene=NewScene();
        else {ReleaseScene(overlay.Scene);overlay.Scene=null;}
        updateMini=true;
        overlay.Invalidate();
    }
    bool MenuOpen(Pose live)=>live==null || (live.Menu && !Hud.InPlay(game.Window,live.Save.slot==null));
    protected override void WndProc(ref Message msg) {
        if(msg.Msg==0x312 && msg.WParam==(IntPtr)ViewHotkeyId) {
            if(!viewKeyOn || viewConflict || choosingKey || ((msg.LParam.ToInt64()>>16)&0xffff)!=(int)shortcut.Key)return;
            var active=GetForegroundWindow();
            if(LargeViewActive(active))SelectView(volume==null);
            else if(!Visible && overlay.Visible && !menu && game.Window!=IntPtr.Zero &&
               active==game.Window && !MenuOpen(receiver.Read()))
                ToggleMini();
            return;
        }
        if(msg.Msg==0x312 && msg.WParam==(IntPtr)MapHotkeyId){
            var active=GetForegroundWindow();
            if(active!=Handle && active!=game.Window)return;
            Expand();
            Sync();return;
        }
        base.WndProc(ref msg);
    }
    void Tick() {
        if(ticks%15==0) {
            game.Refresh();
            if(Visible && game.Window!=IntPtr.Zero) {
                var area=Overlay.Viewport(game.Window);
                if(area.Height>=300)FitWindow(area);
            }
            int pid=game.Process?.Id??0;
            if(receiver.GamePid!=pid) {
                if(pid==0)session.Finish(view.Player);else session.End();
                receiver.GamePid=pid;
            }
        }
        if(game.Process==null && ticks>=30){Close();return;}
        IntPtr active=GetForegroundWindow();
        bool onGame=active!=IntPtr.Zero && active==game.Window;
        if(Visible && !onGame && active!=Handle && active!=IntPtr.Zero && !locations.DroppedDown &&
           !(Control.FromHandle(active) is LootPrompt)) Fold(false);
        Pose live=game.Window!=IntPtr.Zero?receiver.Read():null;
        if(onGame && !Visible)menu=MenuOpen(live);
        KeysActive(!choosingKey && ((onGame && live!=null && !menu) || (Visible && active==Handle)));
        Pose p=live??view.Player;
        bool changed=view.Live!=(live!=null) || p.Point!=view.Player.Point || p.Yaw!=view.Player.Yaw;
        var disk=session.State.Disk;
        updateMini|=session.Update(live,Environment.TickCount,!menu && !Visible,Visible,ticks%40==0);
        if(session.Restarted) {
            route.Set(null);view.Stack.Reset();hover=null;
            if(volume!=null)volume.ResetView();else spatialDepth.Reset();
            large.Hits.Clear();mini.Hits.Clear();
        }
        if(live!=null)changed|=route.SetTerrain(live.Dekanima);
        changed|=route.TerrainReady;
        if(session.Restarted || disk!=session.State.Disk)Stats();
        view.Live=live!=null;
        view.Player=p;
        changed|=view.Stack.Update(p.Point);
        if(changed || ticks==0 || updateMini) {
            ground=view.Stack.Height;
            mini.Center=p.Point;mini.FloorZ=ground;
            if(session.Restarted)Home();else map.TrackFloor(ground);
            route.Update(p.Point);
            updateLarge=true;
        }
        if(updateLarge && (ticks%3==0 || !view.Live || updateMini)) {
            if(Visible)ActiveMap.Invalidate();
            updateLarge=false;
        }
        if(ticks%6==0) {
            source.Text=view.Live?"●   实时定位     "+ground.ToString("F0")+" m":"定位中断   ·   上次位置";
            source.ForeColor=view.Live?Green:Gold;
            if(view.Live || session.State.Disk!=null) {
                var area=world.AreaAt(p.Point,out var nearest);
                place.Text=area+(nearest==null?"":"   ·   近 "+nearest.Name);
            } else place.Text="等待角色进入地图";
            if(!view.Live && game.Window!=IntPtr.Zero && hover==null && !route.Goal.HasValue)
               status.Text="等待实时坐标。进入游戏后小地图会自动出现，若未出现请检查 UE4SS 是否已加载 QueensMap。";
            else Message();
            Sync();
        }
        if(volume!=null && volume.Scene.Ready)volume.Invalidate();
        overlay.UpdateView(game.Window,onGame && !menu && !Visible,changed||updateMini || overlay.Scene?.Ready==true);
        ViewKeyActive(LargeViewActive(active) || (overlay.Visible && onGame && !menu && !Visible && live!=null));
        Report(onGame,live);
        updateMini=false;ticks++;
    }
    string previous;
    void Report(bool gameFocused,Pose player) {
        string identity=player==null?"offline":player.Save.slot==null?"legacy":player.Save.slot<0?"unknown":"known";
        string state=$"connected={player!=null} gameFocus={gameFocused} paused={player?.Menu==true} mini={overlay.Visible} map={Visible} keyConflict={anyFailed} viewKeyConflict={viewConflict} lootSync={session.State.Connected} slot={identity} save={session.Issue} bound={session.State.Disk!=null} mapLimits={world.Limits} dekanima={route.Terrain!=null}";
        if(state==previous && !overlay.TimingsReady)return;
        string timings=overlay.TakeTimings();
        try {
            string dir=trail.DirectoryPath;
            Directory.CreateDirectory(dir);
            string path=Path.Combine(dir,"status.log");
            using(var log=new StreamWriter(path,previous!=null && new FileInfo(path).Exists && new FileInfo(path).Length<65536))
                log.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff")+" "+state+timings);
        } catch(IOException){}catch(UnauthorizedAccessException){}
        previous=state;
    }
}
#endif
}
