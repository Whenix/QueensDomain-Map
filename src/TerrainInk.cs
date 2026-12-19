using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Numerics;
using System.Collections.Generic;

namespace QueensMap {
sealed class TerrainInk {
    // Use a quiet, common value for nearby surfaces, independent of height and zoom.
    static readonly Color[] colors={
        Color.FromArgb(130,145,137), Color.FromArgb(143,151,143), Color.FromArgb(155,161,148),
        Color.FromArgb(119,148,121), Color.FromArgb(188,164,122), Color.FromArgb(160,132,101),
        Color.FromArgb(113,146,154), Color.FromArgb(162,112,97), Color.FromArgb(95,175,175),
        Color.FromArgb(26,94,106)
    };
    // Quarter-metre buckets nearby, metre buckets farther away. No lower height cutoff.
    public const int Steps=1060;
    public const float DetailZoom=1.4f;
    public static int Depth(float dz,bool only) {
        float d=Math.Abs(dz);
        if(only && d>Floors.SameFloor)d+=Math.Min(45,(d-Floors.SameFloor)*9);
        else if(dz>3)d+=Math.Min(14,(dz-3)*1.5f);
        return d<=12?(int)(d*4+.5f):Math.Min(Steps,36+(int)(d+.5f));
    }
    static readonly Color[,] fill=new Color[colors.Length,Steps+1];
    static readonly Pen[] edge=new Pen[24];
    public static int EdgeCount=>edge.Length;
    static readonly float[] light=new float[Steps+1];
    static Color Shade(Color color,float value) {
        int Mix(int a,int b)=>(int)Math.Round(a+(b-a)*value);
        var bg=Color.FromArgb(23,44,60);
        return Color.FromArgb(Mix(bg.R,color.R),Mix(bg.G,color.G),Mix(bg.B,color.B));
    }
    static TerrainInk() {
        for(int depth=0;depth<=Steps;depth++) {
            float metres=depth<=48?depth*.25f:depth-36;
            float value=light[depth]=.17f+.83f/(1+Math.Max(0,metres-3)*.115f);
            if(depth<edge.Length)edge[depth]=new Pen(Color.FromArgb(Math.Min(228,(24-depth)*19),207,210,181),1.2f);
            for(int s=0;s<colors.Length;s++) {
                // Keep the landing distinguishable from empty space on long drops.
                bool water=s==(int)Surface.Water || s==(int)Surface.DeepWater;
                fill[s,depth]=Shade(colors[s],water?Math.Max(.6f,value):value);
            }
        }
    }
    public static Color Fill(Surface surface,int depth)=>fill[(int)surface,depth];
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
    // One GDI triangle batch per frame, in far-to-near order. Keep the arrays for the next frame.
    [StructLayout(LayoutKind.Sequential)]
    struct Vertex {
        public int x,y;
        public ushort r,g,b,a;
        public Vertex(PointF p,float scale,Color c) {
            x=(int)Math.Round(p.X*scale);y=(int)Math.Round(p.Y*scale);
            r=(ushort)(c.R<<8);g=(ushort)(c.G<<8);b=(ushort)(c.B<<8);a=0;
        }
    }
    [DllImport("msimg32.dll")]
    static extern bool GradientFill(IntPtr dc,Vertex[] vertices,int count,int[] triangles,int triangleCount,int mode);
    Vertex[] vertices=new Vertex[8192];
    int[] indices=new int[24576];
    int n,m;
    public void Add(MapArt art,Face face,Surface material,int depth,float scale,float focus,int shadeLimit) {
        int start=n;
        int length=face.Corners.Length;
        if(n+length+1>vertices.Length)Array.Resize(ref vertices,vertices.Length*2);
        if(m+length*3>indices.Length)Array.Resize(ref indices,indices.Length*2);
        vertices[n++]=new Vertex(art.Screen(face.Center),scale,Fill(material,Math.Min(depth,shadeLimit)));
        for(int i=0;i<length;i++) {
            var p=face.Corners[i];
            int d=Math.Min(Depth(p.Z-focus,art.LimitToFloor),shadeLimit);
            var c=face.CornerColors==null || material==Surface.Water?Fill(material,d):Shade(face.CornerColors[i],light[d]);
            vertices[n++]=new Vertex(art.Screen(p),scale,c);
        }
        var center=vertices[start];
        for(int i=start+1;i<n;i++) {
            int j=i+1==n?start+1:i+1;
            var a=vertices[i];var b=vertices[j];
            if((a.x-center.x)*(b.y-center.y)==(a.y-center.y)*(b.x-center.x))continue;
            indices[m++]=start;indices[m++]=i;indices[m++]=j;
        }
    }
    public bool Paint(Graphics g) {
        if(m==0){n=0;return true;}
        IntPtr dc=g.GetHdc();
        try {return GradientFill(dc,vertices,n,indices,m/3,2);}
        finally {g.ReleaseHdc(dc);n=m=0;}
    }
}
}
