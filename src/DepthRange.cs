using System;
using System.Drawing;
using System.Numerics;
using static QueensMap.MapArt;

namespace QueensMap {
// Follow the floor until a handle is moved. Manual limits are absolute world heights.
sealed class DepthRange {
    readonly Route route;
    Vector3 anchor;
    bool only;
    public bool Automatic {get;private set;}
    // The 3D views share this range even when the scene is recreated.
    public const int MinRadius=Overlay.Radius,MaxRadius=2*Overlay.Radius;
    public int AutoRadius {get;private set;}=MinRadius;
    public void SetRadius(int metres)=>AutoRadius=Math.Max(MinRadius,Math.Min(MaxRadius,metres));
    public readonly int Min,Max;
    public int Low {get;private set;}
    public int High {get;private set;}
    public bool Limited=>Low!=Min || High!=Max;
    public bool Collapsed {get;private set;}
    public Rectangle Bounds {get;private set;}
    enum Part { None, Upper, Lower, Band }
    Part drag;
    int startY,startLow,startHigh;
    public bool Dragging=>drag!=Part.None;
    public int Rail=>Bounds.Left+51;
    public int Top=>Bounds.Top+68;
    public int Bottom=>Bounds.Bottom-85;
    const int Gap=30;
    bool Tight=>Y(Low)-Y(High)<16;
    public DepthRange(Route route) {
        this.route=route;
        var world=route.World;
        Min=10*(int)Math.Floor(world.Bounds.low.Z/10);
        Max=Math.Max(Min+10,10*(int)Math.Ceiling(world.Bounds.high.Z/10));
        Reset();
    }
    public void Track(Vector3 point,bool currentFloor=false) {
        anchor=point;only=currentFloor;
        if(!Automatic || Dragging)return;
        var range=route.AutoRange(point,only);
        Low=(int)Math.Max(Min,Math.Min(Max-1,range.low));
        High=(int)Math.Max(Low+1,Math.Min(Max,range.high));
    }
    public void Follow3D(Vector3 player,float bottom,float ceiling) {
        anchor=player;
        if(!Automatic || Dragging)return;
        Low=Math.Max(Min,Math.Min(Max-1,(int)Math.Floor(bottom)));
        High=(int)Math.Max(Low+1,Math.Min(Max,Math.Floor(ceiling)));
    }
    public void NudgeTop(float floor,int direction) {
        if(Dragging || direction==0)return;
        if(direction<0 && High==Max) {
            int start=(int)Math.Floor(floor+Terrain3D.Above);
            direction=Math.Min(direction,start-High);
        }
        Adjust(Part.Upper,Low,High,direction);
    }
    public void Reset(){End();Automatic=true;wheelRemainder=0;Track(anchor,only);}
    // Start at the displayed limits and hold them even before the first drag.
    public void Manual(){End();Automatic=false;wheelRemainder=0;Collapsed=false;}
    public void ShowAll(){End();Automatic=false;wheelRemainder=0;Low=Min;High=Max;}
    public void Layout(Size size,bool hideAutomatic=false) {
        if(hideAutomatic && Automatic){Bounds=Rectangle.Empty;return;}
        // Leave room for one row of icons above and two columns on the right.
        const int top=26,right=48,width=132;
        int height=Collapsed?54:Math.Min(452,Math.Max(204,size.Height-2*top));
        Bounds=new Rectangle(size.Width-width-right,top,width,height);
    }
    public int Y(float z)=>Top+(int)Math.Round((Max-Math.Max(Min,Math.Min(Max,z)))*(Bottom-Top)/(Max-Min));
    int Delta(int pixels)=>(int)Math.Round(pixels*(double)(Max-Min)/(Bottom-Top));
    // Separate the number grips even when the selected interval is only one metre wide.
    int UpperLabel=>Math.Max(Top,Math.Min(Y(High),Math.Min(Bottom-Gap,(Y(High)+Y(Low)-Gap)/2)));
    int LowerLabel=>Math.Max(UpperLabel+Gap,Y(Low));
    Part Nearest(Point p) {
        bool label=p.X>Rail+9 || Tight;
        int upper=label?UpperLabel:Y(High),lower=label?LowerLabel:Y(Low);
        return p.Y<=(upper+lower)/2?Part.Upper:Part.Lower;
    }
    void Adjust(Part part,int low,int high,int delta) {
        if(delta!=0)Automatic=false;
        if(part==Part.Upper)High=Math.Min(Max,Math.Max(low+1,high+delta));
        else if(part==Part.Lower)Low=Math.Max(Min,Math.Min(high-1,low+delta));
        else {
            int shift=Math.Max(Min-low,Math.Min(Max-high,delta));
            Low=low+shift;High=high+shift;
        }
    }
    public void Begin(Point p) {
        End();
        if(Collapsed || p.Y<Bounds.Top+39){Collapsed=!Collapsed;return;}
        if(p.Y>=Bounds.Bottom-41){Reset();return;}
        bool grip=(p.X>Rail+9 || Tight && p.X>=Rail+4) && (Math.Abs(p.Y-UpperLabel)<=12 || Math.Abs(p.Y-LowerLabel)<=12);
        int inset=Tight?0:7;
        if(!grip && p.Y>Y(High)+inset && p.Y<Y(Low)-inset)drag=Part.Band;
        else {
            drag=Nearest(p);
            int handle=drag==Part.Upper?Y(High):Y(Low);
            if(!grip && Math.Abs(p.Y-handle)>7)Adjust(drag,Low,High,Delta(handle-p.Y));
        }
        startY=p.Y;startLow=Low;startHigh=High;
    }
    public void Move(int y){if(Dragging)Adjust(drag,startLow,startHigh,Delta(startY-y));}
    public void End()=>drag=Part.None;
    int wheelRemainder;
    public void Wheel(Point p,int delta) {
        if(Collapsed || Dragging || delta==0)return;
        wheelRemainder+=delta;
        Adjust(Nearest(p),Low,High,wheelRemainder/120);
        wheelRemainder%=120;
    }
    public void Draw(Graphics g,float playerZ,bool worldView) {
        if(Bounds.IsEmpty)return;
        int x=Bounds.Left,y=Bounds.Top,mid=x+66;
        using(var card=new SolidBrush(Color.FromArgb(245,13,25,27)))
        using(var border=new Pen(Color.FromArgb(74,96,92)))
        using(var accent=new Pen(Gold,2))
        using(var knob=new SolidBrush(Gold))
        using(var active=new SolidBrush(Green))
        using(var plate=new SolidBrush(Color.FromArgb(39,55,54))) {
            g.FillRectangle(card,Bounds);g.DrawRectangle(border,Bounds);
            Text(g,"查看深度",mid-8,y+18,White);
            int d=Collapsed?-1:1;
            g.DrawLines(accent,new[]{new Point(mid+40,y+18+d*2),new Point(mid+44,y+18-d*2),new Point(mid+48,y+18+d*2)});
            if(Collapsed){Text(g,$"{Low} ～ {High} m",mid,y+38,Gold,Tiny);return;}
            Text(g,$"角色  {playerZ:F0} m",mid,y+39,Green,Tiny);
            g.DrawLine(border,Rail,Top,Rail,Bottom);
            int step=100;
            while((long)step*(Bottom-Top)<23L*(Max-Min))step*=2;
            for(int z=Min/step*step;z<=Max;z+=step) {
                int ty=Y(z);
                g.DrawLine(border,Rail-9,ty,Rail-4,ty);
                Text(g,z.ToString(),x+22,ty,Muted,Tiny);
            }
            accent.Width=4;
            g.DrawLine(accent,Rail,Y(High),Rail,Math.Max(Y(High)+1,Y(Low)));
            void Grip(int value,int labelY) {
                int pos=Y(value);
                int gx=Tight?Rail+11:Rail,gy=Tight?labelY:pos;
                g.DrawLine(border,Rail,pos,Rail+13,labelY);
                g.FillRectangle(plate,Rail+12,labelY-11,61,22);
                Text(g,value+" m",Rail+42,labelY,Gold,Tiny);
                g.FillEllipse(Brushes.Black,gx-7,gy-7,14,14);
                g.FillEllipse(knob,gx-5,gy-5,10,10);
            }
            Grip(High,UpperLabel);Grip(Low,LowerLabel);
            int here=Y(playerZ);
            g.FillPolygon(active,new[]{new Point(Rail-7,here),new Point(Rail-15,here-5),new Point(Rail-15,here+5)});
            int legend=Bounds.Bottom-55;
            void Key(int left,Surface type,string name) {
                using(var swatch=new SolidBrush(TerrainInk.Fill(type,0)))g.FillRectangle(swatch,left,legend-5,10,10);
                Text(g,name,left+29,legend,Muted,Tiny);
            }
            if(worldView)Text(g,"全图已隐藏水面",mid,legend,Muted,Tiny);
            else {Key(x+16,Surface.Water,"浅滩");Key(x+76,Surface.DeepWater,"水面");}
            g.FillRectangle(plate,x+10,Bounds.Bottom-37,112,27);
            Text(g,Automatic?"自动跟随中":"恢复自动范围",mid,Bounds.Bottom-24,Automatic?Green:White);
        }
    }
}
}
