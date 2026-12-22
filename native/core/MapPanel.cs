using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using static QueensMap.MapArt;
using static QueensMap.SurfaceText;

namespace QueensMap {
sealed partial class MapScreen {
    const int Rail=267;
    static Font MakeFont(int size,bool bold=false)=>new("Microsoft YaHei UI",size,
        bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
    readonly Font title=MakeFont(24,true),normal=MakeFont(14),small=MakeFont(12);
    Font spatialFont;
    static readonly Color Panel=Color.FromArgb(27,39,39),Plate=Color.FromArgb(39,55,54),
        Hover=Color.FromArgb(57,76,72),Edge=Color.FromArgb(77,93,84);
    int scroll,maxScroll,listOffset,rows,prompt;
    Rectangle bindBox;
    bool dropdown,waiting;
    long confirmAfter;

    static void Fill(Graphics g,Rectangle r,Color color) {
        using var b=new SolidBrush(color);
        g.FillRectangle(b,r);
    }
    static void Frame(Graphics g,Rectangle r,Color color) {
        using var p=new Pen(color);
        g.DrawRectangle(p,r.X,r.Y,r.Width-1,r.Height-1);
    }
    void Button(Graphics g,Rectangle r,string text,Action click,Color color,string tip=null,Font font=null) {
        bool over=click!=null && r.Contains(mouse);
        if(click!=null)buttons.Add((r,click,tip));
        Fill(g,r,over?Hover:Plate);
        Frame(g,r,over || color==Gold?Gold:Edge);
        Label(g,text,font??normal,r,color,StringAlignment.Center);
    }
    void DrawSidebar(Graphics g) {
        int width=field.X,height=viewport.Height;
        const int pad=18,wide=Rail-pad*2;
        int actions=prefs.Enabled?526:398;
        maxScroll=Math.Max(0,actions+308-Ui.Units(height));
        scroll=Math.Min(scroll,maxScroll);
        Fill(g,new Rectangle(0,0,width,height),Panel);
        var saved=g.Save();
        g.SetClip(new Rectangle(0,0,width,height));
        Ui.Apply(g);
        g.TranslateTransform(0,-scroll);
        Rectangle Row(int y,int h=34,int x=pad,int w=wide)=>new(x,y,w,h);
        Rectangle Box(Rectangle r)=>new(Ui.Px(r.X),Ui.Px(r.Y-scroll),Ui.Px(r.Width),Ui.Px(r.Height));
        bool Hot(Rectangle r,Action click,string tip=null) {
            var box=Box(r);
            if(box.Top<height && box.Bottom>0)buttons.Add((box,click,tip));
            return box.Contains(mouse);
        }
        void RailButton(Rectangle r,string text,Action click,Color color,string tip=null,Font font=null) {
            bool over=Hot(r,click,tip);
            Fill(g,r,over?Hover:Plate);
            Frame(g,r,over?Gold:Edge);
            Label(g,text,font??normal,r,color,StringAlignment.Center);
        }
        void Check(int y,bool on,string text,Action action,string tip) {
            bool over=Hot(Row(y,27),action,tip);
            var box=Row(y+6,15,pad,15);
            Fill(g,box,on?Green:Ink);
            Frame(g,box,over?Gold:Muted);
            if(on) {
                using var p=new Pen(Ink,2);
                g.DrawLines(p,new Point[]{new(pad+3,y+13),new(pad+6,y+16),new(pad+12,y+10)});
            }
            Label(g,text,normal,Row(y,27,pad+21,wide-21),over?Gold:White);
        }
        Label(g,"女王魔域",title,Row(10,39),White);
        using(var pen=new Pen(Gold,1.2f)) {
            g.DrawLine(pen,137,29,196,29);
            g.DrawEllipse(pen,209,17,24,24);
            g.DrawPolygon(pen,new Point[]{new(221,12),new(226,29),new(221,46),new(216,29)});
        }
        Label(g,View.Live?$"●   实时定位     {View.Stack.Height:F0} m":"定位中断   ·   上次位置",normal,Row(54,22),View.Live?Green:Gold);
        var area=world.AreaAt(View.Player.Point,out var near);
        Label(g,area+(near==null?"":"   ·   近 "+near.Name),normal,Row(78,25),White);
        string Count(Kind k)=>world.MarksByKind[k].Count(session.State.Seen)+" / "+world.MarksByKind[k].Count();
        var summary=session.State.Disk==null?"等待存档进度":$"晶石碑   {Count(Kind.Crystal)}      祭坛   {Count(Kind.Gate)}";
        Label(g,summary,small,Row(106,22),Muted);
        RailButton(Row(139,34,pad,70),"回到位置",Home,White,font:small);
        RailButton(Row(139,34,93,70),"本层全图",flat.ShowFloor,White,font:small);
        RailButton(Row(139,34,168,81),"全游戏地图",flat.ShowWorld,Gold,"显示所有区域和全部深度。小地图保留当前分层设置。",small);
        Label(g,"地标定位",normal,Row(184,24),Gold);
        if(locations.Count==0)Label(g,"地标数据不可用",normal,Row(211),Muted);
        else RailButton(Row(211),"选择晶石碑或飞翼祭坛    ▾",()=>dropdown=true,White);
        RailButton(Row(253),large.LimitToFloor?"查看本层":"自动分层",Layer,large.LimitToFloor?Gold:Green,
            "点击切换自动分层和只看本层。");
        Check(295,trail.Keep,"延长本局足迹",trail.ToggleLength,
            "开启后显示最近 2 公里，关闭时显示最近 10 秒。读档或退出后清空足迹和手动标记。");
        Label(g,trail.Keep?"最近 2 公里":"最近 10 秒",small,Row(295,27,150,99),Muted,StringAlignment.Far);
        Check(322,View.MiniNoSpoilers,"小地图不剧透",()=>{
            View.MiniNoSpoilers=!View.MiniNoSpoilers;
        },"小地图隐藏 NPC、宝箱、暗格和散落物品。大地图仍按下方筛选显示。");
        RailButton(Row(355),prefs.Enabled?"关闭 NPC 和物品提示":"开启 NPC 和物品提示",ToggleLoot,White);
        if(prefs.Enabled) {
            Label(g,View.MiniNoSpoilers?"大地图标记   ·   可多选":"标记筛选   ·   可多选",normal,Row(395,23),Gold);
            for(int i=0;i<ItemIcons.Choices.Length;i++) {
                var (group,label,name)=ItemIcons.Choices[i];
                int col=i<3?2*i:i-3;
                var r=Row(i<3?420:471,47,pad+39*col,i<3?74:35);
                bool hot=Hot(r,()=>{
                    prefs.Items=View.Items=View.Items^group;
                },group switch {
                    ItemGroup.Npc=>"显示可交互的 NPC。获得记忆之镜后，还会显示尚未交谈的灵魂。",
                    ItemGroup.Chest=>"显示或隐藏还没拿完的宝箱。",
                    ItemGroup.Secret=>"显示或隐藏还没拿完的暗格。",
                    _=>name+"   ·   点击显示或隐藏，可同时选择多类。"
                });
                bool on=(View.Items&group)==group;
                Color color=on?ItemIcons.ColorOf(group):Muted;
                Fill(g,r,hot?Hover:on?Color.FromArgb(53,77,71):Plate);
                if(on)Fill(g,new Rectangle(r.Left,r.Bottom-2,r.Width,2),color);
                ItemIcons.Draw(g,group,r.X+r.Width*.5f,r.Y+13,21,color);
                Text(g,label,r.X+r.Width*.5f,r.Y+34,on?White:Muted,Tiny);
            }
        }
        int y=actions;
        Label(g,"地图操作",normal,Row(y,24),Gold);
        RailButton(Row(y+27),"收起地图    M",Cancel,White);
        RailButton(Row(y+68),"在脚下标记或取消",()=>session.Pin(View.Player.Point),White);
        string[] help={"滚轮缩放，按住左键拖动","左键找路，右键清除路线","Ctrl + 左键添加或移除标记","Shift + 左键预览回廊落点"};
        for(int i=0;i<help.Length;i++)Label(g,help[i],small,Row(y+108+20*i,20),Muted);
        Symbol(g,Kind.Crystal,true,28,y+207,7);Symbol(g,Kind.Gate,true,102,y+207,7);Symbol(g,Kind.Passage,true,189,y+207,7);
        Label(g,"晶石碑",small,Row(y+193,28,40,53),CrystalBlue);
        Label(g,"飞翼祭坛",small,Row(y+193,28,114,67),Jade);
        Label(g,"回廊",small,Row(y+193,28,201,46),Purple);
        Label(g,"地图快捷键",normal,Row(y+229,23),Gold);
        Label(g,"切换 2D / 3D",small,Row(y+258,34,pad,103),White);
        var bind=Row(y+258,34,123,74);
        bindBox=Box(bind);
        RailButton(bind,ChoosingKey?"请按键":MiniShortcut.Name(shortcut),()=>ChooseKey(!ChoosingKey),Gold,
            "点击后按下新键。快捷键和地图偏好在重启游戏后恢复默认。");
        RailButton(Row(y+258,34,202,47),"重置",()=>Bind(MiniShortcut.Default),White,font:small);
        g.Restore(saved);
        if(maxScroll>0) {
            int thumb=Math.Max(20,height*height/Ui.Px(actions+308));
            Fill(g,new Rectangle(width-5,scroll*(height-thumb)/maxScroll,3,thumb),Muted);
        }
        int right=field.Right-Ui.Px(16),top=field.Bottom-Ui.Px(52);
        if(top<Ui.Px(large.Depth.Bounds.Bottom+6))right-=Ui.Px(176);
        int w=Math.Min(Ui.Px(132),Math.Max(60,right-width));
        Button(g,new Rectangle(Math.Max(width,right-w),top,w,Ui.Px(36)),"3D 地图",()=>Select(true),Gold);
    }

    void DrawFooter(Graphics g) {
        var footer=new Rectangle(field.X,field.Bottom,field.Width,viewport.Height-field.Bottom);
        Fill(g,footer,Ink);
        string status=keyHint??At(mouse).tip??hint??session.Warning??warning;
        if(status==null && volume!=null)status="左键寻路，右键清除    Ctrl + 左键标记    左拖平移，右拖旋转    滚轮缩放    Shift + 滚轮调整上限    Esc 收起";
        if(status==null && flat.DrawFailed)status="2D 绘制失败，请尝试缩放或切换视图。";
        if(status==null && route.Goal.HasValue)status=route.Status;
        if(status==null && world.Limits!=MapLimit.None)status="部分游戏资源无法读取，已保留可用图层。";
        var line=Rectangle.Inflate(footer,-12,0);
        if(footer.Width>=660) {
            Label(g,"whenix 制作\nby GPT-6.3 Astra",small,line,Muted,StringAlignment.Far);
            line.Width-=116;
        }
        Label(g,status,small,line,Muted);
    }
    void ScrollList(int n)=>listOffset=Math.Clamp(listOffset+n,0,Math.Max(0,locations.Count-rows));
    void DrawLocations(Graphics g) {
        buttons.Clear();
        rows=Math.Min(locations.Count,Math.Clamp((viewport.Height-95)/30,1,14));
        ScrollList(0);
        int width=Math.Min(380,viewport.Width-24);
        int y=Math.Clamp(Ui.Px(249-scroll),12,Math.Max(12,viewport.Height-rows*30-57));
        var box=new Rectangle(12,y,width,rows*30+45);
        Fill(g,box,Ink);Frame(g,box,Edge);
        for(int i=0;i<rows;i++) {
            var mark=locations[i+listOffset];
            var row=new Rectangle(17,y+5+i*30,width-10,29);
            buttons.Add((row,()=>{flat.Recenter(mark.Point,6,false);dropdown=false;},mark.Title));
            if(row.Contains(mouse))Fill(g,row,Hover);
            Symbol(g,mark.Kind,session.State.Seen(mark),34,row.Y+15,7);
            Label(g,mark.Title,normal,new Rectangle(49,row.Y,width-50,29),row.Contains(mouse)?Gold:White);
        }
        y+=rows*30+8;
        Button(g,new Rectangle(17,y,64,30),"上一页",()=>ScrollList(-rows),Muted);
        Label(g,$"{listOffset+1} – {listOffset+rows} / {locations.Count}",small,
            new Rectangle(82,y,width-140,30),Muted,StringAlignment.Center);
        Button(g,new Rectangle(12+width-69,y,64,30),"下一页",()=>ScrollList(rows),Muted);
    }
    void DrawPrompt(Graphics g) {
        buttons.Clear();
        Fill(g,new Rectangle(Point.Empty,viewport),Color.FromArgb(172,Ink));
        int w=Math.Min(viewport.Width-12,420),left=(viewport.Width-w)/2,y=(viewport.Height-216)/2;
        var box=new Rectangle(left,y,w,216);
        Fill(g,box,Panel);Frame(g,box,Gold);
        Label(g,"开启 NPC 和物品提示",normal,new Rectangle(left+24,y+16,w-48,30),Gold);
        Label(g,prompt==1?"开启此功能将大量损毁游戏体验，":"我个人仅推荐你在二周目及以后开启，",
            normal,new Rectangle(left+24,y+58,w-48,29),White);
        Label(g,prompt==1?"你将不再体验到尤里卡时刻，慎重！":"真的确定吗？",
            normal,new Rectangle(left+24,y+91,w-48,29),Coral);
        int half=(w-60)/2;
        Button(g,new Rectangle(left+24,y+151,half,40),"取消",()=>{prompt=0;waiting=false;},White);
        waiting=prompt==2 && Environment.TickCount64<confirmAfter;
        void Accept() {
            if(prompt==1) {prompt=2;confirmAfter=Environment.TickCount64+500;}
            else if(prompt==2 && Environment.TickCount64>=confirmAfter) {
                prompt=0;prefs.Confirmed=true;ToggleLoot();
            }
        }
        Button(g,new Rectangle(left+36+half,y+151,half,40),prompt==1?"继续":"确认开启",waiting?null:Accept,waiting?Muted:Gold);
    }
    void DrawCursor(Graphics g) {
        var state=g.Save();
        g.TranslateTransform(mouse.X,mouse.Y);
        Ui.Apply(g);
        using var dark=new Pen(Ink,3){LineJoin=LineJoin.Round};
        using var light=new SolidBrush(At(mouse).click!=null?Gold:White);
        if(Camera.Cursor==Cursors.Cross && field.Contains(mouse) && prompt==0 && !dropdown && At(mouse).click==null) {
            using var line=new Pen(White,1.5f);
            foreach(var p in new[]{dark,line}) {
                g.DrawLine(p,0,-10,0,10);g.DrawLine(p,-10,0,10,0);
            }
        } else {
            Point[] path={new(0,0),new(0,20),new(5,15),new(9,24),new(13,22),new(9,13),new(16,13)};
            g.DrawPolygon(dark,path);g.FillPolygon(light,path);
        }
        g.Restore(state);
    }
}
}
