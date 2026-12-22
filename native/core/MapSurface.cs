using System;
using System.Collections.Generic;
using System.Drawing;
using static QueensMap.MapArt;

namespace QueensMap {

// Match the virtual-key codes delivered by the game window.
[Flags] enum Keys {
    D0=48,D9=57,A=65,M=77,Z=90,F1=112,F11=122,OemSemicolon=186,Oemplus,Oemcomma,OemMinus,OemPeriod,OemQuestion,
    OemOpenBrackets=219,OemPipe,OemCloseBrackets,OemQuotes,Shift=65536,Control=131072
}
enum MouseButtons { None, Left, Right }
enum Cursors { Default, Hand, Cross, SizeNS, SizeWE, SizeAll }
readonly record struct MouseEventArgs(Point Location,MouseButtons Button,int Delta) {
    public int X=>Location.X;
    public int Y=>Location.Y;
}
readonly record struct PaintEventArgs(Graphics Graphics);

sealed class SurfaceButton {
    public string Text;
    public readonly Action Click;
    public Color ForeColor=White;
    public Rectangle Bounds;
    public SurfaceButton(string text,Action click){Text=text;Click=click;}
    public void SetBounds(int x,int y,int w,int h)=>Bounds=new Rectangle(x,y,w,h);
}

[Flags] enum TextFormatFlags { Left=0,Right=1,VerticalCenter=2,SingleLine=4,NoPrefix=8,EndEllipsis=16 }
static class SurfaceText {
    public static void DrawText(Graphics g,string text,Font font,Rectangle box,Color color,TextFormatFlags flags) =>
        Label(g,text,font,box,color,(flags&TextFormatFlags.Right)!=0?StringAlignment.Far:StringAlignment.Near);
    public static void Label(Graphics g,string text,Font font,Rectangle box,Color color,StringAlignment align=StringAlignment.Near) {
        if(string.IsNullOrEmpty(text) || box.Width<=0 || box.Height<=0)return;
        using var b=new SolidBrush(color);
        using var style=new StringFormat(StringFormatFlags.NoWrap) {
            Trimming=StringTrimming.EllipsisCharacter, Alignment=align,LineAlignment=StringAlignment.Center
        };
        g.DrawString(text,font,b,box,style);
    }
}

// Dispatch surface-local events to the same camera, picking and depth handlers as the desktop view.
abstract class MapSurface {
    public readonly List<SurfaceButton> Controls=new();
    public Size ClientSize {get;private set;}
    public bool Visible;
    public bool Dirty {get;private set;}
    public Cursors Cursor {get;protected set;}
    protected Font Font {get;private set;}
    protected int Width=>ClientSize.Width;
    protected int Height=>ClientSize.Height;
    protected Rectangle ClientRectangle=>new(Point.Empty,ClientSize);
    protected Keys ModifierKeys {get;private set;}
    bool captured;
    protected bool Capture {
        get=>captured;
        set {
            if(captured==value)return;
            captured=value;
            if(!value)OnMouseCaptureChanged(EventArgs.Empty);
        }
    }
    public void Resize(Size size) {
        if(ClientSize==size)return;
        ClientSize=size;
        OnResize(EventArgs.Empty);
    }
    public void Draw(Graphics g,Font font) {
        Dirty=false;
        Font=font;
        OnPaint(new PaintEventArgs(g));
    }
    protected void Invalidate(Rectangle? rect=null)=>Dirty=true;
    protected void Focus()=>Visible=true;
    public void Leave()=>OnMouseLeave(EventArgs.Empty);
    public void Cancel(){Capture=false;Leave();}
    public void Input(Point point,MouseButtons button,bool down,bool up,int wheel,Keys modifiers) {
        ModifierKeys=modifiers;
        var e=new MouseEventArgs(point,button,wheel);
        if(down)OnMouseDown(e);
        else if(up)OnMouseUp(e);
        else OnMouseMove(e);
        if(wheel!=0)OnMouseWheel(e);
    }
    protected virtual void OnResize(EventArgs e) {}
    protected virtual void OnMouseCaptureChanged(EventArgs e) {}
    protected abstract void OnMouseLeave(EventArgs e);
    protected abstract void OnMouseDown(MouseEventArgs e);
    protected abstract void OnMouseMove(MouseEventArgs e);
    protected abstract void OnMouseUp(MouseEventArgs e);
    protected abstract void OnMouseWheel(MouseEventArgs e);
    protected abstract void OnPaint(PaintEventArgs e);
}
}
