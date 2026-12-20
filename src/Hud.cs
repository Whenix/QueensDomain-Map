using System;
using System.Drawing;
using System.Runtime.InteropServices;
namespace QueensMap {
static class Hud {
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window,IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest,int x,int y,int width,int height,IntPtr src,int sx,int sy,int rop);
    static int last;
    static bool visible;
    // A menu widget can remain in the viewport even after its closing animation.
    // Check the life bar in the game client, never the desktop.
    public static bool InPlay(IntPtr game,bool legacy) {
        int now=Environment.TickCount;
        if(unchecked((uint)(now-last))<150)return visible;
        last=now;visible=false;
        var r=Overlay.Viewport(game);
        if(r.Height<300)return false;
        int n=Math.Max(12,(int)(Math.Min(r.Height,r.Width*.5625f)*.055f));
        int width=legacy?4*n:n;
        IntPtr src=GetDC(game);if(src==IntPtr.Zero)return false;
        try {
            using(var hud=new Bitmap(width,n))
            using(var g=Graphics.FromImage(hud)) {
                var dest=g.GetHdc();
                try {
                    if(!BitBlt(dest,0,0,width,n,src,n*3/4,n*3/4,0x00cc0020))return false;
                } finally {g.ReleaseHdc(dest);}
                visible=InPlay(hud);
                return visible;
            }
        } finally{ReleaseDC(game,src);}
    }
    internal static bool InPlay(Bitmap hud) {
        int n=hud.Height,ice=0,light=0;
        for(int i=0;i<9;i++)for(int j=0;j<9;j++) {
            Color c=hud.GetPixel((2*i+1)*n/18,(2*j+1)*n/18);
            if(c.B>175 && c.G>146 && c.B>=c.R-4)ice++;
            if(c.B>234 && c.G>213 && c.R>163)light++;
        }
        if(ice>=38 && light>=7)return true;
        // Older scripts also report a pickup as a menu. Look for red above the silver rim.
        if(hud.Width<4*n)return false;
        int matches=0;
        for(int i=0;i<9;i++) {
            int x=5*n/2+(2*i+1)*n/12;
            var bar=hud.GetPixel(x,n/8);
            var edge=hud.GetPixel(x,(9*n+10)/20);
            if(bar.R>180 && bar.G<60 && bar.B<60 && edge.G>125 &&
               Math.Abs(edge.R-edge.G)<30 && Math.Abs(edge.B-edge.G)<25)matches++;
        }
        return matches>=6;
    }
}
}
