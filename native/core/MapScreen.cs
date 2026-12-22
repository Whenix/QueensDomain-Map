using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Linq;
using static QueensMap.MapArt;

namespace QueensMap {

// Runs only on the map worker. Coordinates and edges come from the game viewport.
sealed partial class MapScreen : IDisposable {
    readonly World world;
    readonly Trail trail;
    readonly Route route;
    readonly MapSession session;
    readonly LootPreferences prefs=new();
    Keys shortcut=MiniShortcut.Default;
    readonly MapArt large,mini;
    readonly Canvas flat;
    readonly DepthRange depth;
    readonly List<Landmark> locations;
    Terrain3D scene;
    VoxelView volume;
    Bitmap oversample;
    bool mini3D,large3D,showPassages=true,visible=true,dirty=true;
    Size viewport;
    Rectangle field;
    string hint,warning,keyHint;
    MapSurface Camera=>(MapSurface)volume??flat;
    UiScale Ui=>large.Ui;
    public MapViewState View {get;}
    public bool Expanded {get;private set;}
    public bool Visible {
        get=>visible;
        set {
            if(!value)Cancel();
            visible=value;
            dirty=true;
        }
    }
    public bool ChoosingKey {get;private set;}
    public int Shortcut=>(int)shortcut;
    public bool Dirty=>dirty || (Expanded && Camera.Dirty) || scene?.Ready==true ||
        route.TerrainReady || (waiting && Environment.TickCount64>=confirmAfter);
    public static int MiniSide(Size viewport)=>Math.Max(207,(int)(viewport.Height*.22f));

    public MapScreen(World world,Trail trail,Route route,MapSession session) {
        this.world=world;this.trail=trail;this.route=route;this.session=session;
        View=new MapViewState(session.State);
        mini=new MapArt(world,trail,route,true,View);
        large=new MapArt(world,trail,route,false,View);
        flat=new Canvas(large){Pin=session.Pin,Hint=s=>hint=s};
        depth=new DepthRange(route);
        locations=world.Locations.Values.ToList();
        ApplyLoot();
    }
    public void Dispose() {
        scene?.Dispose();
        large.Dispose();mini.Dispose();oversample?.Dispose();
        title.Dispose();normal.Dispose();small.Dispose();spatialFont?.Dispose();
    }

    public void Update(Pose player,bool reset) {
        if(player==null) {
            if(View.Live){Cancel();View.Live=false;}
            return;
        }
        reset|=View.Player==null;
        bool changed=reset || !View.Live || View.Player.Point!=player.Point || View.Player.Yaw!=player.Yaw;
        if(reset) {
            route.Set(null);View.Stack.Reset();large.Hits.Clear();mini.Hits.Clear();
            depth.Reset();volume?.ResetView();hint=null;
        }
        View.Player=player;
        View.Live=true;
        changed|=route.SetTerrain(player.Dekanima);
        changed|=route.TerrainReady;
        changed|=View.Stack.Update(player.Point);
        if(!changed)return;
        mini.Center=player.Point;
        mini.FloorZ=View.Stack.Height;
        if(reset)Home();else flat.TrackFloor(View.Stack.Height);
        route.Update(player.Point);
        dirty=true;
    }
    void Home() {
        flat.Recenter(View.Player.Point,Canvas.HomeZoom,true);
        flat.TrackFloor(View.Stack.Height);
    }
    void SwitchCamera() {
        Camera.Cancel();
        ClearInput();
        if(Expanded?large3D:mini3D)scene??=new Terrain3D(route,depth,showPassages);
        else if(scene!=null) {
            showPassages=scene.ShowPassages;
            scene.Dispose();scene=null;
        }
        volume=Expanded && large3D?
            new VoxelView(large,scene,()=>Select(false),Cancel,session.Pin){Visible=true}:null;
        flat.Visible=Expanded && !large3D;
        large.Hits.Clear();
        dirty=true;
    }
    void Select(bool spatial) {mini3D=large3D=spatial;SwitchCamera();}
    public void Cancel() {
        Expanded=false;
        SwitchCamera();
    }
    void Expand() {
        if(!View.Live || View.Player==null)return;
        visible=Expanded=true;
        if(flat.Preview)Home();
        else if(flat.Follow)flat.TrackFloor(View.Stack.Height);
        else if(flat.Overview)flat.ShowFloor();
        else if(flat.WholeMap)flat.FitWorld();
        haveMouse=false;
        SwitchCamera();
    }
    void Layer() {
        View.ThisFloorOnly=!large.LimitToFloor;
        if(large.WorldView)large.Depth.Reset();
        large.WorldView=false;
        flat.TrackDepth();
        if(flat.Overview)flat.ShowFloor();
    }
    void ApplyLoot() {
        warning=null;
        if(prefs.Enabled) {
            if(session.Feed.Enable())session.State.WaitForLoot(Environment.TickCount);
            else warning="无法启动物品同步，暂时按存档进度显示。";
        } else {session.Feed.Dispose();session.State.ClearLive();}
        View.Items=prefs.Enabled?prefs.Items:ItemGroup.None;
    }
    void ToggleLoot() {
        if(!prefs.Confirmed){prompt=1;return;}
        prefs.Enabled=!prefs.Enabled;
        ApplyLoot();
    }
    void ChooseKey(bool start) {
        ChoosingKey=start;
        keyHint=start?"请按一个字母、数字、标点或 F1 至 F11。M 展开地图，Esc 取消。":null;
    }
    void Bind(Keys key) {
        if(MiniShortcut.Name(key)==null)keyHint="这个键无法使用，请换一个单键。Esc 取消。";
        else {shortcut=key;ChooseKey(false);}
    }
    public void KeyDown(int vk) {
        dirty=true;
        const int escape=27, map=77, hide=119;
        if(ChoosingKey) {
            if(vk==escape)ChooseKey(false);else Bind((Keys)vk);
        } else if(prompt!=0) {
            if(vk==escape){prompt=0;waiting=false;}
        } else if(vk==escape && dropdown)dropdown=false;
        else if(vk==escape && Expanded)Cancel();
        else if(vk==map){if(Expanded)Cancel();else Expand();}
        else if(vk==Shortcut) {
            if(!Visible || dropdown)return;
            if(Expanded)Select(!large3D);
            else {mini3D=!mini3D;SwitchCamera();}
        } else if(vk==hide)Visible=!Visible;
        else if(Expanded && (vk==107 || vk==109)) {
            var p=new Point(field.Width/2,field.Height/2);
            Camera.Input(p,MouseButtons.None,false,false,vk==107?120:-120,0);
        }
    }

    Point mouse;
    bool haveMouse;
    int lastButtons;
    MouseButtons drag;
    readonly List<(Rectangle box,Action click,string tip)> buttons=new();
    (Rectangle box,Action click,string tip) pressed;
    (Rectangle box,Action click,string tip) At(Point p) {
        for(int i=buttons.Count-1;i>=0;--i)if(buttons[i].box.Contains(p))return buttons[i];
        return default;
    }
    void ClearInput() {
        drag=MouseButtons.None;lastButtons=0;pressed=default;
        buttons.Clear();prompt=0;dropdown=false;waiting=false;hint=null;
        ChooseKey(false);
    }
    public void Pointer(int x,int y,int buttons,int wheel,bool ctrl,bool shift=false) {
        if(!Expanded || viewport.IsEmpty)return;
        var p=new Point(x,y);
        int down=buttons&~lastButtons;
        dirty|=!haveMouse || p!=mouse || buttons!=lastButtons || wheel!=0;
        mouse=p;haveMouse=true;lastButtons=buttons;
        var mods=(ctrl?Keys.Control:0)|(shift?Keys.Shift:0);
        var local=new Point(x-field.Left,y-field.Top);
        if(drag!=MouseButtons.None) {
            bool up=(buttons&(int)drag)==0;
            if(up && !field.Contains(p))Camera.Cancel();
            else Camera.Input(local,drag,false,up,wheel,mods);
            if(up)drag=MouseButtons.None;
            return;
        }
        if(pressed.click!=null) {
            if((buttons&1)==0) {
                var hit=pressed;
                pressed=default;
                if(hit.box.Contains(p))hit.click();
            }
            return;
        }
        var target=At(p);
        if(dropdown && wheel!=0) {
            ScrollList(-Math.Sign(wheel)*3);
            return;
        }
        if(prompt==0 && !dropdown && volume==null && x<field.Left && wheel!=0) {
            scroll=Math.Clamp(scroll-Math.Sign(wheel)*52,0,maxScroll);
            return;
        }
        if(target.click!=null) {
            Camera.Leave();
            if((down&1)!=0) {
                if(ChoosingKey && target.box!=bindBox)ChooseKey(false);
                pressed=target;
            }
            return;
        }
        if(prompt!=0)return;
        if(dropdown) {if(down!=0)dropdown=false;return;}
        if(down!=0 && ChoosingKey)ChooseKey(false);
        if(!field.Contains(p)){Camera.Leave();return;}
        if((down&1)!=0)drag=MouseButtons.Left;
        else if((down&2)!=0)drag=MouseButtons.Right;
        Camera.Input(local,drag,drag!=MouseButtons.None,false,wheel,mods);
    }

    public void Draw(Graphics g,Size size) {
        dirty=false;
        if(!Visible || View.Player==null || size.Width<=0 || size.Height<=0)return;
        var saved=g.Save();
        try {
            if(!Expanded){DrawMini(g,size);return;}
            if(viewport!=size) {
                viewport=size;
                float zoom=large.Zoom;
                large.Ui=new UiScale(size);
                large.Zoom=zoom;
                spatialFont?.Dispose();spatialFont=MakeFont(Ui.Px(14));
            }
            field=new Rectangle(0,0,size.Width,Math.Max(1,size.Height-Ui.Px(41)));
            if(volume==null){field.X=Ui.Px(Rail);field.Width=Math.Max(1,size.Width-field.X);}
            Camera.Resize(field.Size);
            g.Clear(Sea);
            var map=g.Save();
            g.SetClip(field);g.TranslateTransform(field.X,field.Y);
            Camera.Draw(g,spatialFont);
            g.Restore(map);
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            buttons.Clear();
            if(volume==null)DrawSidebar(g);
            else foreach(var b in volume.Controls)Button(g,b.Bounds,b.Text,b.Click,b.ForeColor);
            DrawFooter(g);
            if(dropdown)DrawLocations(g);
            if(prompt!=0)DrawPrompt(g);
            if(haveMouse)DrawCursor(g);
        } finally {g.Restore(saved);}
    }
    void DrawMini(Graphics g,Size size) {
        var uiHeight=(int)(size.Height/.22f);
        mini.Ui=new UiScale(new Size(uiHeight*16/9,uiHeight));
        mini.Scale=size.Width*.5f/Overlay.Radius;
        if(mini3D) {VoxelView.DrawMini(g,size,mini,scene);return;}
        if(oversample==null || oversample.Width!=size.Width*2 || oversample.Height!=size.Height*2) {
            oversample?.Dispose();
            oversample=new Bitmap(size.Width*2,size.Height*2,PixelFormat.Format32bppPArgb);
        }
        using(var layer=Graphics.FromImage(oversample)){layer.ScaleTransform(2,2);mini.Draw(layer,size);}
        g.InterpolationMode=InterpolationMode.Bilinear;
        g.PixelOffsetMode=PixelOffsetMode.Half;
        g.DrawImage(oversample,new Rectangle(Point.Empty,size));
    }
}
}
