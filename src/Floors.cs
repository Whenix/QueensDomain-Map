using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Numerics;

namespace QueensMap {
using V=Vector3;
sealed class Floors {
    public float Height {get;private set;}
    public List<float> Levels {get;}=new List<float>();
    public int PlayerIndex=>Levels.IndexOf(Height);
    V last;
    int direction,frames;
    public bool Update(World world,V p) {
        float feet=p.Z-.9f, delta=feet-Height;
        int d=delta>1?1:delta< -1?-1:0;
        frames=d==direction?frames+1:1;direction=d;
        // Ignore walking bob and brief jumps. A teleport must switch floors immediately.
        bool change=Levels.Count==0 || Math.Abs(delta)>6 || (d!=0 && frames>=3);
        if(!change && V.DistanceSquared(last,p)<16)return false;
        if(change){Height=feet;frames=0;}
        last=p;
        // Find local height peaks by walkable surface area, not triangle count.
        var weights=new float[49];
        foreach(int i in world.Near(p.X,p.Y,11,11)) {
            var f=world.Ground[i];
            V v=f.Center-p;
            float d2=v.X*v.X+v.Y*v.Y;
            int bin=(int)Math.Round(f.Center.Z-Height)+24;
            if(d2>100 || bin<1 || bin>47)continue;
            float area=0;
            var a=f.Corners[0];
            for(int k=2;k<f.Corners.Length;k++) {
                var b=f.Corners[k-1]-a;var c=f.Corners[k]-a;
                area+=Math.Abs(b.X*c.Y-b.Y*c.X)*.5f;
            }
            weights[bin]+=Math.Min(area,40)*(1-d2/110);
        }
        Levels.Clear();Levels.Add(Height);
        var candidates=Enumerable.Range(1,47).Select(j=>(z:Height+j-24,w:weights[j]+.6f*(weights[j-1]+weights[j+1])));
        foreach(var peak in candidates.Where(c=>c.w>4).OrderByDescending(c=>c.w)) {
            if(Levels.All(z=>Math.Abs(z-peak.z)>=3.5f)) Levels.Add(peak.z);
            if(Levels.Count>=5)break;
        }
        Levels.Sort((a,b)=>b.CompareTo(a));
        return true;
    }
    public static float Y(int height,bool mini,int count,int i) {
        return (mini?height/2f:94)+(i-(count-1)*.5f)*(mini?13:18);
    }
    public void Draw(Graphics g,Size size,bool mini,float focus) {
        int n=Levels.Count;if(n==0)return;
        float x=mini?size.Width*.825f:size.Width-50,rx=mini?17:21,ry=rx*.53f;
        int selected=Enumerable.Range(0,n).OrderBy(i=>Math.Abs(Levels[i]-focus)).First();
        using(var shade=new SolidBrush(Color.FromArgb(180,MapArt.Ink)))
        using(var rim=new Pen(MapArt.Ink,2))
        using(var gold=new Pen(MapArt.Gold,2))
        using(var rest=new SolidBrush(Color.FromArgb(173,192,185))) {
            float top=Y(size.Height,mini,n,0)-ry-6;
            g.FillRectangle(shade,x-rx-17,top,rx*2+24,Y(size.Height,mini,n,n-1)+ry+6-top);
            for(int i=n-1;i>=0;i--) {
                float y=Y(size.Height,mini,n,i);
                var diamond=new[]{new PointF(x,y-ry),new PointF(x+rx,y),new PointF(x,y+ry),new PointF(x-rx,y)};
                g.FillPolygon(i==selected?Brushes.White:rest,diamond);
                g.DrawPolygon(i==selected && i!=PlayerIndex?gold:rim,diamond);
                if(i==PlayerIndex) {
                    float px=x-rx-8;
                    g.FillEllipse(Brushes.White,px-2.4f,y-5.4f,4.8f,4.8f);
                    g.FillPolygon(Brushes.White,new[]{new PointF(px-1.7f,y-1),new PointF(px+1.7f,y-1),new PointF(px+4,y+4),new PointF(px-4,y+4)});
                }
            }
        }
    }
}
}
