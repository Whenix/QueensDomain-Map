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
    // Check only the fixed blue life-bar crest in the game client, never the desktop.
    public static bool InPlay(IntPtr game) {
        int now=Environment.TickCount;
        if(unchecked(now-last)>=0 && unchecked(now-last)<150)return visible;
        last=now;
        var r=Overlay.Viewport(game);
        if(r.Height<300)return false;
        int n=Math.Max(12,(int)(Math.Min(r.Height,r.Width*.5625f)*.055f));
        IntPtr src=GetDC(game);if(src==IntPtr.Zero)return false;
        try {
            using(var crest=new Bitmap(n,n))
            using(var g=Graphics.FromImage(crest)) {
                var dest=g.GetHdc();
                try {
                    if(!BitBlt(dest,0,0,n,n,src,n*3/4,n*3/4,0x00cc0020))return false;
                } finally {g.ReleaseHdc(dest);}
                int ice=0,light=0;
                for(int i=0;i<9;i++)for(int j=0;j<9;j++) {
                    Color c=crest.GetPixel((2*i+1)*n/18,(2*j+1)*n/18);
                    if(c.B>175 && c.G>146 && c.B>=c.R-4)ice++;
                    if(c.B>234 && c.G>213 && c.R>163)light++;
                }
                visible=ice>=38 && light>=7;
                return visible;
            }
        } finally{ReleaseDC(game,src);}
    }
}
}
