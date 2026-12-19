using System;
using System.IO;
using System.Windows.Forms;
using System.Linq;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using static QueensMap.MapArt;
namespace QueensMap {
using V=Vector3;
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
                using(var view=new Explorer(w)) {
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
    const int Radius=45;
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
        var rect=Viewport(game);
        if(!active || !Art.Live || rect.Height<300) {if(Visible)Hide();return;}
        int side=Math.Max(207,(int)(rect.Height*.22f)), margin=rect.Height/120;
        var box=new Rectangle(rect.Right-side-margin,rect.Top+margin,side,side);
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
    protected override void OnPaintBackground(PaintEventArgs e) {}
    protected override void OnPaint(PaintEventArgs e) {
        if(Art.Player==null || Width<1)return;
        if(buffer==null || buffer.Width!=Width*2) {
            buffer?.Dispose();buffer=new Bitmap(Width*2,Height*2);
        }
        using(var g=Graphics.FromImage(buffer)) {g.ScaleTransform(2,2);Art.Draw(g,ClientSize);}
        e.Graphics.InterpolationMode=InterpolationMode.Bilinear;
        e.Graphics.PixelOffsetMode=PixelOffsetMode.Half;
        e.Graphics.DrawImage(buffer,ClientRectangle);
    }
    protected override void Dispose(bool disposing) {
        if(disposing){buffer?.Dispose();Art.Dispose();}
        base.Dispose(disposing);
    }
}

sealed class Canvas:Control {
    public readonly MapArt Art;
    public Action<string> Hint;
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
        Art=art;BackColor=Sea;DoubleBuffered=true;ResizeRedraw=true;Dock=DockStyle.Fill;Cursor=Cursors.Cross;
        Art.Depth=new DepthRange(art.World);
        Art.Depth.Layout(ClientSize);
    }
    protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        Art?.Depth?.Layout(ClientSize);
        if(WholeMap && Width>0 && Height>0)FitWorld();
    }
    protected override void OnPaint(PaintEventArgs e) {
        if(Art.Player!=null && ClientSize.Width>0 && ClientSize.Height>0)Art.Draw(e.Graphics,ClientSize);
    }
    public void Recenter(V position,float zoom,bool track) {
        Art.WorldView=false;
        mode=track?Frame.Player:Frame.Manual;landmark=track?(V?)null:position;
        Art.Center=position;Art.FloorZ=position.Z;Art.Scale=zoom;
        Art.Depth.Track(position);
        Art.Depth.Reset();
        Invalidate();
    }
    V FloorAnchor {
        get {var p=landmark??Art.Player.Point;p.Z=Art.FloorZ;return p;}
    }
    public void ShowFloor() {
        if(Art.WorldView)Art.Depth.Reset();
        Art.WorldView=false;
        framedFrom=FloorAnchor;
        var frame=Floors.Frame(Art.Route,framedFrom,Art.ThisFloorOnly,ClientSize);
        Art.Center=frame.center;Art.Scale=frame.zoom;
        mode=Frame.Floor;Invalidate();
    }
    public void ShowWorld() {
        if(Preview)Art.FloorZ=Art.Stack.Height;
        landmark=null;
        Art.Depth.Track(FloorAnchor);
        Art.Depth.ShowAll();
        Art.WorldView=true;
        mode=Frame.World;
        FitWorld();
    }
    // Resizing and reopening only reframe the map. Keep any range chosen after the button press.
    public void FitWorld() {
        int width=Math.Max(1,Art.Depth.Bounds.Left);
        var frame=Floors.WorldFrame(Art.World,Art.FloorZ,new Size(width,Height));
        Art.Center=frame.center+new V((Width-width)/(2*frame.zoom),0,0);
        Art.Scale=frame.zoom;
        Invalidate();
    }
    public void TrackFloor(float height) {
        // Dragging detaches the camera in XY only. A deliberately selected landmark keeps its own Z.
        if(landmark.HasValue)return;
        Art.FloorZ=height;
        Art.Depth.Track(FloorAnchor);
        if(WholeMap)return;
        if(Follow){Art.Center=Art.Player.Point;return;}
        if(Math.Abs(framedFrom.Z-height)<=2.5f && V.DistanceSquared(framedFrom,FloorAnchor)<=900)return;
        if(Overview) {if(Visible)ShowFloor();}
        else if(!held){mode=Frame.Player;Art.Center=FloorAnchor;Art.Scale=HomeZoom;Invalidate();}
    }
    protected override void OnMouseDown(MouseEventArgs e) {
        if(Art.Depth.Bounds.Contains(e.Location)) {
            Focus();held=false;moved=true;
            if(e.Button==MouseButtons.Left) {
                Art.Depth.Begin(e.Location);Art.Depth.Layout(ClientSize);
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
            Art.Depth.Move(e.Y);Cursor=Cursors.SizeNS;Invalidate();return;
        }
        if(held) {
            int dx=e.X-origin.X,dy=e.Y-origin.Y;
            if(Math.Abs(dx)+Math.Abs(dy)<4 && !moved)return;
            if(!moved)framedFrom=FloorAnchor;
            moved=true;mode=Frame.Manual;Cursor=Cursors.SizeAll;Art.Center=initial-new V(dx/Art.Scale,dy/Art.Scale,0);Invalidate();
            return;
        }
        if(Art.Depth.Bounds.Contains(e.Location)) {
            Cursor=Cursors.Hand;
            Hint(Art.Depth.Collapsed?"点击展开查看深度。":"默认向上 12 米，下至当地水面。拖动数字调整范围，滚轮微调 1 米，拖动中段平移。");
            return;
        }
        Cursor=Cursors.Cross;
        var m=Art.Hit(e.Location);
        if(m==null)Hint(null);
        else {
            string state=m.Kind==Kind.Crystal || m.Kind==Kind.Gate ? m.Seen?"  ·  已到访":"  ·  未到访":"";
            Hint($"{m.Title}{state}     高度 {m.Point.Z:F0} m     直线距离 {V.Distance(Art.Player.Point,m.Point):F0} m");
        }
    }
    protected override void OnMouseLeave(EventArgs e)=>Hint(null);
    protected override void OnMouseUp(MouseEventArgs e) {
        if(Art.Depth.Dragging) {Art.Depth.Move(e.Y);Art.Depth.End();Invalidate();}
        Capture=false;held=false;Cursor=Cursors.Cross;
        if(moved || Art.Player==null || Art.Depth.Bounds.Contains(e.Location))return;
        if(e.Button==MouseButtons.Right) Art.Route.Set(null);
        else if(e.Button==MouseButtons.Left) {
            var selected=Art.Target(e.Location);
            if(!selected.HasValue){Hint("这里没有可选的路面。可拖动深度条查看水面以下的道路。");return;}
            var target=selected.Value;
            if(ModifierKeys.HasFlag(Keys.Control))Art.Trail.Pin(target);
            else {Art.Route.Set(target);Art.Route.Update(Art.Player.Point);}
        }
        Hint(null);Invalidate();
    }
    protected override void OnMouseWheel(MouseEventArgs e) {
        if(Art.Depth.Dragging || Art.Depth.Bounds.Contains(e.Location)) {
            Art.Depth.Wheel(e.Location,e.Delta);Invalidate();return;
        }
        var point=Art.Position(e.Location);
        float zoom=Math.Max(.12f,Math.Min(50,Art.Scale*(float)Math.Pow(1.24,e.Delta/120.0)));
        if(zoom==Art.Scale)return;
        if(!Follow){framedFrom=FloorAnchor;mode=Frame.Manual;}
        Art.Scale=zoom;
        if(!Follow || !Art.Live)Art.Center+=point-Art.Position(e.Location);
        Invalidate();
    }
}

sealed class Explorer:Form {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr h,int id,int flags,int key);
    [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr h,int id);
    [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr handle);
    readonly Keys[] keys={Keys.M,Keys.L,Keys.P};
    bool menu;
    bool keysOn,anyFailed,alternateMapKey;
    readonly Game game=new Game();
    readonly Receiver receiver=new Receiver();
    readonly LootFeed lootFeed;
    readonly World world;
    readonly Trail trail;
    readonly Route route;
    readonly Canvas map;
    readonly MapArt large,mini;
    readonly Overlay overlay;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=80};
    readonly Label source,place,status,stats;
    readonly ComboBox locations;
    readonly Button layers;
    readonly Color panel=Color.FromArgb(27,39,39);
    int ticks;
    float ground;
    Progress save;
    Task<(Progress next,string legacy)> scan;
    DateTime sessionStart;
    bool tracking;
    string trackWarning;
    int missed;
    string hover;
    bool updateMini,updateLarge;
    const int Rail=267;
    public Explorer(World w,Trail history=null) {
        world=w;
        trail=history??new Trail();
        lootFeed=new LootFeed(world,trail.DirectoryPath);
        route=new Route(w);large=new MapArt(w,trail,route,false);mini=new MapArt(w,trail,route,true){Stack=large.Stack};
        overlay=new Overlay(mini);
        Text="女王魔域   /   QueensMap";BackColor=Sea;ForeColor=White;
        AutoScaleMode=AutoScaleMode.None;Font=new Font("Microsoft YaHei UI",14,FontStyle.Regular,GraphicsUnit.Pixel);
        StartPosition=FormStartPosition.Manual;FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;TopMost=true;KeyPreview=true;Size=new Size(1260,790);
        var bar=new Panel {Dock=DockStyle.Left,Width=Rail,BackColor=panel,AutoScroll=true};
        var footer=new Panel{Dock=DockStyle.Bottom,Height=41,BackColor=Ink};
        status=new Label{Dock=DockStyle.Fill,Padding=new Padding(15,0,6,0),AutoEllipsis=true,
            TextAlign=ContentAlignment.MiddleLeft,ForeColor=Muted};
        var credit=new Label{Name="Credit",Dock=DockStyle.Right,Width=120,Padding=new Padding(0,0,14,0),
            Text="whenix制作\nby GPT-6.3 Astra",TextAlign=ContentAlignment.MiddleRight,
            Font=new Font(Font.FontFamily,11,FontStyle.Regular,GraphicsUnit.Pixel),ForeColor=Color.FromArgb(115,125,129)};
        footer.Controls.Add(status);footer.Controls.Add(credit);
        map=new Canvas(large){Hint=s=>{hover=s;Message();}};
        Controls.Add(map);Controls.Add(footer);Controls.Add(bar);
        var section=bar;
        Label LabelAt(string text,int y,int height,Color color,int size=14,bool bold=false){
            var l=new Label{AutoSize=false,Text=text,Location=new Point(18,y),Size=new Size(Rail-34,height),
                Font=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel),
                TextAlign=ContentAlignment.MiddleLeft,ForeColor=color};
            section.Controls.Add(l);return l;
        }
        Button Btn(string t,int x,int y,int width,Action action) {
            var button=new Button {FlatStyle=FlatStyle.Flat,Text=t,Location=new Point(x,y),Size=new Size(width,36),
                ForeColor=White,BackColor=Color.FromArgb(39,55,54),Cursor=Cursors.Hand,TabStop=false};
            button.FlatAppearance.BorderSize=width>40?1:0;
            button.FlatAppearance.BorderColor=Color.FromArgb(77,93,84);
            button.FlatAppearance.MouseOverBackColor=Color.FromArgb(57,76,72);
            button.FlatAppearance.MouseDownBackColor=Color.FromArgb(67,77,65);
            button.Click+=(o,e)=>{action();map.Invalidate();updateMini=true;Sync();};section.Controls.Add(button);return button;
        }
        var heading=LabelAt("女王魔域",15,43,White,25,true);
        heading.Paint+=(o,e)=>{
            var g=e.Graphics;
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
        locations=new ComboBox {Location=new Point(19,231),Width=229,DropDownStyle=ComboBoxStyle.DropDownList,
            DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=25,DropDownWidth=330,FlatStyle=FlatStyle.Flat,BackColor=Ink,ForeColor=White};
        locations.DrawItem+=(o,e)=>{
            if(e.Index<0)return;
            bool active=(e.State&DrawItemState.Selected)!=0;
            using(var bg=new SolidBrush(active?Color.FromArgb(54,75,70):Ink))e.Graphics.FillRectangle(bg,e.Bounds);
            var text=Rectangle.Inflate(e.Bounds,-6,0);
            TextRenderer.DrawText(e.Graphics,locations.Items[e.Index].ToString(),Font,text,active?Gold:White,
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
        };
        var spots=world.Locations.Values.ToList();
        locations.Items.Add("选择晶石碑或飞翼祭坛");
        foreach(var m in spots)locations.Items.Add(m.Title);locations.SelectedIndex=0;
        locations.SelectionChangeCommitted+=(o,e)=>{
            if(locations.SelectedIndex<1)return;
            var pt=spots[locations.SelectedIndex-1];map.Recenter(pt.Point,6,false);Sync();
            locations.SelectedIndex=0;map.Focus();
        };
        bar.Controls.Add(locations);
        layers=Btn("",19,273,229,Layer);
        var materials=LabelAt("",313,26,Muted,12);
        materials.Paint+=(o,e)=>{
            int x=2;
            void Key(Surface type,string name) {
                using(var b=new SolidBrush(TerrainInk.Fill(type,0)))e.Graphics.FillRectangle(b,x,9,10,10);
                TextRenderer.DrawText(e.Graphics,name,materials.Font,new Point(x+12,5),Muted);
                x+=name.Length*12+31;
            }
            Key(Surface.Tile,"石");Key(Surface.Earth,"土");Key(Surface.Sand,"沙");
            Key(Surface.Timber,"木");Key(Surface.Metal,"金属");
        };
        var keep=new CheckBox{Name="KeepTrail",Text="开启足迹保留",Location=new Point(20,340),
            Size=new Size(130,28),Checked=trail.Keep,ForeColor=White,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
        var duration=LabelAt("",343,23,Muted,12);
        duration.SetBounds(152,343,95,23);
        duration.Text=trail.Keep?"长期记录":"最近 10 秒";
        keep.CheckedChanged+=(o,e)=>{
            if(!trail.SetKeep(keep.Checked))trackWarning="足迹偏好无法保存，本次切换仍然有效。";
            duration.Text=trail.Keep?"长期记录":"最近 10 秒";
            map.Invalidate();updateMini=true;
        };
        keep.MouseEnter+=(o,e)=>map.Hint("关闭时只显示最近 10 秒的足迹。已保存的足迹和手动标记会保留。");
        keep.MouseLeave+=(o,e)=>map.Hint(null);
        bar.Controls.Add(keep);
        var filters=new Panel{Name="LootFilters",Location=new Point(0,418),Size=new Size(Rail-18,124),Visible=false};
        var actions=new Panel{Location=filters.Location,Size=new Size(Rail-18,262)};
        bar.Controls.AddRange(new Control[]{filters,actions});
        var chests=new CheckBox{Location=new Point(20,0),Size=new Size(227,28),Text="显示剩余宝箱和暗格",
            ForeColor=White,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand};
        var prefs=new LootPreferences(trail.DirectoryPath);
        void SaveFilters() {
            if(!prefs.Save())trackWarning="无法保存物品提示偏好，本次选择仍然有效。";
        }
        chests.CheckedChanged+=(o,e)=>{
            if(!prefs.Enabled || prefs.Chests==chests.Checked)return;
            prefs.Chests=large.Loot=mini.Loot=chests.Checked;
            SaveFilters();map.Invalidate();updateMini=true;
        };
        filters.Controls.Add(chests);
        const string openLoot="开启 NPC 和物品提示";
        Button toggle=null;
        toggle=Btn(openLoot,19,375,229,ToggleLoot);
        toggle.Name="ToggleLoot";
        void ToggleLoot() {
            if(!prefs.Confirmed) {
                using(var prompt=new LootPrompt())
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
            if(show)lootFeed.Enable();else lootFeed.Dispose();
            chests.Checked=large.Loot=mini.Loot=show && prefs.Chests;
            large.Items=mini.Items=show?prefs.Items:ItemGroup.None;
            filters.Visible=show;
            actions.Top=show?filters.Bottom:filters.Top;
            bar.ResumeLayout();
        }
        ApplyFilters();
        section=filters;
        LabelAt("NPC 和散落物品   ·   可多选",33,25,Gold,13,true);
        int left=19;
        foreach(var (group,label,name) in ItemIcons.Choices) {
            var chip=Btn("",left,63,31,()=>{
                prefs.Items=large.Items=mini.Items=large.Items^group;SaveFilters();
                hover=null;Message();bar.Invalidate(true);
            });
            left+=33;chip.Height=52;chip.AccessibleName=name;
            chip.Paint+=(o,e)=>{
                bool on=(large.Items&group)==group;
                var color=on?ItemIcons.ColorOf(group):Muted;
                if(on) {
                    e.Graphics.Clear(Color.FromArgb(53,77,71));
                    using(var b=new SolidBrush(color))e.Graphics.FillRectangle(b,0,50,31,2);
                }
                ItemIcons.Draw(e.Graphics,group,15.5f,15,23,color);
                MapArt.Text(e.Graphics,label,15.5f,37,on?White:Muted,MapArt.Tiny);
            };
            chip.MouseEnter+=(o,e)=>map.Hint(group==ItemGroup.Npc?"显示 NPC 可能出现的位置，实际是否在场取决于剧情。":name+"   ·   点击显示或隐藏，可同时选择多类。");
            chip.MouseLeave+=(o,e)=>map.Hint(null);
        }
        section=actions;
        LabelAt("地图操作",0,25,Gold,13,true);
        Btn("收起地图    M",19,30,229,()=>Fold(true));
        Btn("在脚下标记或取消   Alt + P",19,75,229,()=>trail.Pin(large.Player.Point));
        LabelAt("滚轮缩放，按住左键拖动\n左键找路，右键清除路线\nCtrl + 左键添加或移除标记",124,70,Muted,13);
        var legend=LabelAt("",206,56,Muted,13);
        legend.Paint+=(o,e)=>{
            var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;
            Symbol(g,Kind.Crystal,true,11,14,7);Symbol(g,Kind.Gate,true,111,14,7);
            TextRenderer.DrawText(g,"晶石碑",legend.Font,new Point(24,5),CrystalBlue);
            TextRenderer.DrawText(g,"飞翼祭坛",legend.Font,new Point(125,5),Jade);
            TextRenderer.DrawText(g,"亮心表示已到访，绿线表示足迹",legend.Font,new Point(0,31),Muted);
        };
        Sync();
        large.Player=mini.Player=new Pose(3871,-1723,145,0);
        ground=large.Player.Point.Z-.9f;
        Home();
        timer.Tick+=(o,e)=>Tick();
        KeyDown+=(o,e)=>{if(e.KeyCode==Keys.Escape){e.SuppressKeyPress=true;Fold(true);}};
        FormClosed+=(o,e)=>{timer.Stop();KeysActive(false);overlay.Close();lootFeed.Dispose();trail.Save();};
    }
    public void Start() {var window=Handle;receiver.Start();timer.Start();Tick();}
    void Fold(bool focus) {
        Hide();updateMini=true;
        if(focus && game.Window!=IntPtr.Zero)SetForegroundWindow(game.Window);
    }
    void Expand() {
        if(Visible){Fold(true);return;}
        if(game.Window==IntPtr.Zero || !large.Live || menu)return;
        var area=Overlay.Viewport(game.Window);
        if(area.Height<300)return;
        area.Inflate(-area.Width/24,-area.Height/24);
        overlay.Hide();Bounds=area;
        if(map.Preview)Home();
        else if(map.Follow)map.TrackFloor(ground);
        else if(map.Overview)map.ShowFloor();
        else if(map.WholeMap)map.FitWorld();
        Show();SetForegroundWindow(Handle);Activate();map.Focus();
    }
    void BeginTrack(V start) {
        sessionStart=DateTime.UtcNow;
        (save,string legacy)=Progress.Scan(start,DateTime.MinValue,null);
        tracking=trail.Load(save?.Slot??"Pending-"+Guid.NewGuid().ToString("N"),legacy);
        trackWarning=tracking?null:"无法读取或保存足迹，已暂停记录。请检查本地记录文件。";
        (save??new Progress()).Apply(world);
        route.Set(null);Home();hover=null;updateMini=true;
        Stats();
    }
    void EndTrack() {
        // Discard any outstanding scan before the next session can use its result.
        scan=null;
        if(!tracking)return;
        ApplySave(Progress.Scan(large.Player.Point,sessionStart,save));
        trail.Save();tracking=false;
    }
    void Stats() {
        stats.Text=save==null?"待首次保存   ·   单独记录足迹":$"晶石碑   {Count(Kind.Crystal)}       祭坛   {Count(Kind.Gate)}";
    }
    void ApplySave((Progress next,string legacy) result) {
        var (next,legacy)=result;
        if(next==null)return;
        if(!trail.Bind(next.Slot,legacy)) {
            trackWarning="足迹合并失败，暂存记录已保留。";return;
        }
        trackWarning=null;next.Apply(world);save=next;Stats();
        map.Invalidate();updateMini=true;
    }
    string Count(Kind k)=>world.Marks.Count(m=>m.Kind==k && m.Seen)+" / "+world.Marks.Count(m=>m.Kind==k);
    void Home() {
        large.ThisFloorOnly=mini.ThisFloorOnly;
        map.Recenter(large.Player.Point,Canvas.HomeZoom,true);map.TrackFloor(ground);Sync();
    }
    void Layer(){
        large.ThisFloorOnly=mini.ThisFloorOnly=!large.LimitToFloor;
        if(large.WorldView)large.Depth.Reset();
        large.WorldView=false;
        if(map.Overview)map.ShowFloor();
        hover=null;Message();
    }
    void Sync() {
        layers.Text=(large.LimitToFloor?"查看本层":"自动分层")+"   ·   Alt + L";
    }
    void Message(){
        status.Text=trackWarning??hover??(route.Goal.HasValue?route.Status:alternateMapKey?"M 被占用，请用 Alt + M 展开或收起地图。":anyFailed?"部分快捷键被占用，可使用侧栏按钮":
             "");
    }
    void KeysActive(bool active) {
        if(active==keysOn)return;keysOn=active;anyFailed=false;alternateMapKey=false;
        for(int i=0;i<keys.Length;i++) {
            if(!active){UnregisterHotKey(Handle,i+1);continue;}
            if(RegisterHotKey(Handle,i+1,i==0?0x4000:0x4001,(int)keys[i]))continue;
            anyFailed=true;
            if(i==0)alternateMapKey=RegisterHotKey(Handle,1,0x4001,(int)Keys.M);
        }
    }
    protected override void WndProc(ref Message msg) {
        if(msg.Msg==0x312 && msg.WParam.ToInt32()>0 && msg.WParam.ToInt32()<=keys.Length){
            var active=GetForegroundWindow();
            if(active!=Handle && active!=game.Window)return;
            if(!large.Live && keys[msg.WParam.ToInt32()-1]!=Keys.M)return;
            switch(keys[msg.WParam.ToInt32()-1]) {
                case Keys.M:Expand();break;
                case Keys.L:Layer();break;
                case Keys.P:trail.Pin(large.Player.Point);break;
            }
            updateMini=true;Sync();map.Invalidate();return;
        }
        base.WndProc(ref msg);
    }
    void Tick() {
        if(ticks%15==0) {
            game.Refresh();
            int pid=game.Process?.Id??0;
            if(receiver.GamePid!=pid){EndTrack();receiver.GamePid=pid;}
        }
        if(game.Process==null && ticks>=30){Close();return;}
        IntPtr active=GetForegroundWindow();
        bool onGame=active!=IntPtr.Zero && active==game.Window;
        if(Visible && !onGame && active!=Handle && active!=IntPtr.Zero && !locations.DroppedDown &&
           !(Control.FromHandle(active) is LootPrompt)) Fold(false);
        Pose live=game.Window!=IntPtr.Zero?receiver.Read():null;
        if(scan!=null && scan.IsCompleted) {
            ApplySave(scan.GetAwaiter().GetResult());scan=null;
        }
        if(live!=null){
            missed=0;
            if(!tracking && (trackWarning==null || ticks%40==0))BeginTrack(live.Point);
            else if(tracking && ticks%40==0) {
                if(scan==null) {
                    var since=sessionStart;var current=save;var position=live.Point;
                    scan=Task.Run(()=>Progress.Scan(position,since,current));
                }
                if(!trail.Save())trackWarning="无法写入足迹，记录暂时保留在内存中。";
            }
            if(lootFeed.Apply(receiver.Loot))updateMini=true;
        }
        else if(++missed>45 && tracking && !Visible)EndTrack();
        if(onGame && !Visible)menu=live==null || (live.Menu && !Hud.InPlay(game.Window));
        KeysActive((onGame && live!=null && !menu) || (Visible && active==Handle));
        Pose p=live??large.Player;
        bool changed=large.Live!=(live!=null) || p.Point!=large.Player.Point || p.Yaw!=large.Player.Yaw;
        int now=Environment.TickCount;
        bool fading=trail.Expire(now);
        if(fading)updateLarge=true;
        if(live==null || menu || Visible)trail.Break();else if(tracking)trail.Add(p.Point,now);
        large.Live=mini.Live=live!=null;
        large.Player=mini.Player=p;
        changed|=large.Stack.Update(p.Point);
        if(changed || ticks==0 || updateMini) {
            ground=large.Stack.Height;
            mini.Center=p.Point;mini.FloorZ=ground;
            map.TrackFloor(ground);
            route.Update(p.Point);
            updateLarge=true;
        }
        if(updateLarge && (ticks%3==0 || !large.Live || updateMini)) {
            if(Visible)map.Invalidate();
            updateLarge=false;
        }
        if(ticks%6==0) {
            source.Text=large.Live?"●   实时定位     "+ground.ToString("F0")+" m":"定位中断   ·   上次位置";
            source.ForeColor=large.Live?Green:Gold;
            var m=world.Locations.Values.OrderBy(a=>V.DistanceSquared(a.Point,p.Point)).First();
            place.Text=large.Live || save!=null ? world.AreaAt(p.Point)+"   ·   近 "+m.Name:"等待角色进入地图";
            if(!large.Live && game.Window!=IntPtr.Zero && hover==null && !route.Goal.HasValue)
               status.Text="等待实时坐标。进入游戏后小地图会自动出现，若未出现请检查 UE4SS 是否已加载 QueensMap。";
            else Message();
            Sync();
        }
        overlay.UpdateView(game.Window,onGame && !menu && !Visible,changed||updateMini||fading);
        Report(onGame,live);
        updateMini=false;ticks++;
    }
    string previous;
    void Report(bool gameFocused,Pose player) {
        string state=$"connected={player!=null} gameFocus={gameFocused} paused={player?.Menu==true} mini={overlay.Visible} map={Visible} keyConflict={anyFailed} lootSync={lootFeed.Connected}";
        if(state==previous)return;
        try {
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QueensMap");
            Directory.CreateDirectory(dir);
            string path=Path.Combine(dir,"status.log");
            using(var log=new StreamWriter(path,previous!=null && new FileInfo(path).Exists && new FileInfo(path).Length<65536))
                log.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff")+" "+state);
        } catch(IOException){}catch(UnauthorizedAccessException){}
        previous=state;
    }
}
}
