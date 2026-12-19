using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Numerics;
using System.Collections.Generic;

namespace QueensMap {
static class TerrainInk {
    // Use a quiet, common value for nearby surfaces, independent of height and zoom.
    static readonly Color[] colors={
        Color.FromArgb(130,145,137), Color.FromArgb(143,151,143), Color.FromArgb(155,161,148),
        Color.FromArgb(119,148,121), Color.FromArgb(188,164,122), Color.FromArgb(160,132,101),
        Color.FromArgb(113,146,154), Color.FromArgb(162,112,97), Color.FromArgb(75,132,141)
    };
    public const int Steps=48;
    static readonly SolidBrush[,] fill=new SolidBrush[colors.Length,Steps+1];
    static readonly Pen[] edge=new Pen[Steps+1];
    static readonly float[] light=new float[Steps+1];
    static Color Shade(Color color,float value) {
        int Mix(int a,int b)=>(int)Math.Round(a+(b-a)*value);
        var bg=MapArt.Sea;
        return Color.FromArgb(Mix(bg.R,color.R),Mix(bg.G,color.G),Mix(bg.B,color.B));
    }
    static TerrainInk() {
        for(int depth=0;depth<=Steps;depth++) {
            float t=Math.Max(0,(depth-12f)/(Steps-12f));
            float value=light[depth]=1-t*t*(3-2*t);
            edge[depth]=new Pen(Shade(Color.FromArgb(207,210,181),value),1.25f);
            for(int s=0;s<colors.Length;s++)fill[s,depth]=new SolidBrush(Shade(colors[s],value));
        }
    }
    public static SolidBrush Fill(Surface surface,int depth)=>fill[(int)surface,depth];
    public static Pen Edge(int depth)=>edge[depth];

    // Give adjoining faces the same colour at a seam without blending stacked floors.
    public static void BlendCorners(List<Face> faces) {
        var sums=new Dictionary<Vector3,(int red,int green,int blue,int count)>();
        Vector3 Key(Vector3 p)=>new Vector3(p.X,p.Y,(float)Math.Round(p.Z/2));
        foreach(var f in faces) {
            var c=colors[(int)f.Material];
            foreach(var p in f.Corners) {
                var key=Key(p);
                sums.TryGetValue(key,out var a);
                sums[key]=(a.red+c.R,a.green+c.G,a.blue+c.B,a.count+1);
            }
        }
        foreach(var f in faces) {
            var c=colors[(int)f.Material];
            for(int j=0;j<f.Corners.Length;j++) {
                var a=sums[Key(f.Corners[j])];
                var mixed=Color.FromArgb(a.red/a.count,a.green/a.count,a.blue/a.count);
                if(mixed==c)continue;
                if(f.CornerColors==null) {
                    f.CornerColors=new Color[f.Corners.Length];
                    for(int i=0;i<f.Corners.Length;i++)f.CornerColors[i]=c;
                }
                f.CornerColors[j]=mixed;
            }
        }
    }
    public static void Paint(Graphics g,Face f,PointF[] points,Color[] tint,int depth,float floor,float zoom) {
        var brush=Fill(f.Material,depth);
        float x0=points[0].X,x1=x0,y0=points[0].Y,y1=y0;
        foreach(var p in points) {
            x0=Math.Min(x0,p.X);x1=Math.Max(x1,p.X);y0=Math.Min(y0,p.Y);y1=Math.Max(y1,p.Y);
        }
        if(zoom<2 || x1-x0<3 || y1-y0<3 || (x1-x0)*(y1-y0)<60 || (f.CornerColors==null && (depth<10 || depth>=Steps))) {
            g.FillPolygon(brush,points);return;
        }
        int red=0,green=0,blue=0;
        for(int i=0;i<points.Length;i++) {
            int d=Math.Min(Steps,(int)(Math.Abs(f.Corners[i].Z-floor)*4+.5f));
            var color=f.CornerColors==null?Fill(f.Material,d).Color:Shade(f.CornerColors[i],light[d]);
            tint[i]=color;red+=color.R;green+=color.G;blue+=color.B;
        }
        using(var gradient=new PathGradientBrush(points)) {
            var c=brush.Color;
            gradient.SurroundColors=tint;
            gradient.CenterColor=Color.FromArgb((red/points.Length+c.R)/2,(green/points.Length+c.G)/2,(blue/points.Length+c.B)/2);
            g.FillPolygon(gradient,points);
        }
    }
}
}
