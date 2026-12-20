using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Numerics;
using System.Collections.Generic;

namespace QueensMap {
sealed class TerrainInk : IDisposable {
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
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Depth(float dz,bool only) {
        float d=Math.Abs(dz);
        if(only && d>Floors.SameFloor)d+=Math.Min(45,(d-Floors.SameFloor)*9);
        else if(dz>3)d+=Math.Min(14,(dz-3)*1.5f);
        return d<=12?(int)(d*4+.5f):Math.Min(Steps,36+(int)(d+.5f));
    }
    static readonly int[,] fill=new int[colors.Length,Steps+1];
    public const int EdgeCount=24;
    readonly Pen[] edge=new Pen[EdgeCount];
    static readonly float[] light=new float[Steps+1];
    static int Shade(Color color,float value,bool deepWater=false) {
        if(deepWater)value=Math.Max(.17f,value*value);
        int Mix(int a,int b)=>(int)Math.Round(a+(b-a)*value);
        var bg=deepWater?MapArt.Sea:Color.FromArgb(23,44,60);
        return (255<<24) | (Mix(bg.R,color.R)<<16) | (Mix(bg.G,color.G)<<8) | Mix(bg.B,color.B);
    }
    static TerrainInk() {
        for(int depth=0;depth<=Steps;depth++) {
            float metres=depth<=48?depth*.25f:depth-36;
            float value=light[depth]=.17f+.83f/(1+Math.Max(0,metres-3)*.115f);
            for(int s=0;s<colors.Length;s++) {
                // Distant water needs to stay darker than the routes above it.
                fill[s,depth]=Shade(colors[s],value,s==(int)Surface.DeepWater);
            }
        }
    }
    public static Color Fill(Surface surface,int depth)=>Color.FromArgb(fill[(int)surface,depth]);
    public Pen Edge(int depth)=>edge[depth]??(edge[depth]=new Pen(Color.FromArgb(Math.Min(228,(EdgeCount-depth)*19),207,210,181),1.2f));
    public void Dispose(){foreach(var pen in edge)pen?.Dispose();}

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
    // One GDI batch per strip, in far-to-near order. Round in full map coordinates.
    [StructLayout(LayoutKind.Sequential)]
    struct Vertex {
        public int x,y;
        public ushort r,g,b,a;
        public long Cross(Vertex a,Vertex b)=>(long)(a.x-x)*(b.y-y)-(long)(a.y-y)*(b.x-x);
        public void Tint(int rgb) {
            // GDI reads the high byte of each 16-bit channel.
            r=(ushort)((rgb>>8)&0xff00);g=(ushort)(rgb&0xff00);b=(ushort)(rgb<<8);
        }
    }
    [DllImport("msimg32.dll")]
    static extern bool GradientFill(IntPtr dc,Vertex[] vertices,int count,int[] triangles,int triangleCount,int mode);
    Vertex[] vertices=new Vertex[8192];
    int[] indices=new int[24576];
    int n,m;
    Vector3 origin;
    float halfWidth,halfHeight,zoom,scale,focus;
    int top,shadeLimit;
    bool only;
    // Each strip owns its ink. The camera and depth settings stay fixed until Paint.
    public void Begin(MapArt art,float scale,int top,int shadeLimit) {
        origin=art.Center;zoom=art.Scale;
        halfWidth=art.Size.Width*.5f;halfHeight=art.Size.Height*.5f;
        focus=art.FocusZ;only=art.LimitToFloor;
        this.scale=scale;this.top=top;this.shadeLimit=shadeLimit;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Place(Vector3 p) {
        // Preserve MapArt.Screen's operation order, including rounding before the strip offset.
        ref var v=ref vertices[n++];
        v.x=(int)Math.Round((halfWidth+(p.X-origin.X)*zoom)*scale);
        v.y=(int)Math.Round((halfHeight+(p.Y-origin.Y)*zoom)*scale)-top;
    }
    // Start with one triangle per face and leave room for fans. Grow while the buffers
    // are empty to avoid copying a partially drawn strip. Add still checks the actual size.
    public void Reserve(int faces) {
        if(vertices.Length<faces*3)vertices=new Vertex[faces*6];
        if(indices.Length<faces*3)indices=new int[faces*9];
    }
    public void Add(Face face,Surface material,int depth) {
        int start=n,firstIndex=m;
        int length=face.Corners.Length;
        if(n+length+1>vertices.Length)Array.Resize(ref vertices,vertices.Length*2);
        if(m+length*3>indices.Length)Array.Resize(ref indices,indices.Length*2);
        Place(face.Center);
        foreach(var p in face.Corners)Place(p);
        var center=vertices[start];
        bool left=false,right=false;
        for(int i=start+1;i<n;i++) {
            int j=i+1==n?start+1:i+1;
            long cross=center.Cross(vertices[i],vertices[j]);
            if(cross==0)continue;
            if(cross>0)left=true;else right=true;
            indices[m++]=start;indices[m++]=i;indices[m++]=j;
        }
        // At distant zooms many faces have no drawable triangles after pixel rounding.
        if(m==firstIndex){n=start;return;}
        int color=fill[(int)material,Math.Min(depth,shadeLimit)];
        vertices[start].Tint(color);
        bool uniform=material!=Surface.DeepWater;
        for(int i=0;i<length;i++) {
            int d=Math.Min(Depth(face.Corners[i].Z-focus,only),shadeLimit);
            int c=face.CornerColors==null || material==Surface.Water?fill[(int)material,d]:Shade(face.CornerColors[i],light[d]);
            vertices[start+i+1].Tint(c);
            if(c!=color)uniform=false;
        }
        // Use a corner instead of the centre only if both fans keep the same winding after rounding.
        if(!uniform || (left && right) || m-firstIndex<=(length-2)*3)return;
        var first=vertices[start+1];
        for(int i=start+2;i<n-1;i++) {
            long cross=first.Cross(vertices[i],vertices[i+1]);
            if(left?cross<=0:cross>=0)return;
        }
        m=firstIndex;
        for(int i=start+2;i<n-1;i++) {
            indices[m++]=start+1;indices[m++]=i;indices[m++]=i+1;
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
