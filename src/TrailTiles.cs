using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace QueensMap {
sealed class LinePens : IDisposable {
    readonly Pen outline,line,ghost;
    public LinePens(bool route,float weight) {
        outline=new Pen(Color.FromArgb(179,MapArt.Ink),(route?5:4)*weight);
        line=new Pen(route?MapArt.Gold:MapArt.Green,(route?2.7f:2.1f)*weight);
        ghost=new Pen(route?MapArt.Gold:Color.FromArgb(140,MapArt.Green),1.5f*weight){DashStyle=DashStyle.Dot};
        line.StartCap=line.EndCap=LineCap.Round;
        outline.LineJoin=line.LineJoin=LineJoin.Round;
    }
    public void Draw(Graphics g,PointF[] path,bool faded) {
        if(faded)g.DrawLines(ghost,path);
        else {g.DrawLines(outline,path);g.DrawLines(line,path);}
    }
    public void Dispose(){outline.Dispose();line.Dispose();ghost.Dispose();}
}

// The viewport overlaps at most four tiles. Keep the original stroke order across all of them.
sealed class TrailTiles : IDisposable {
    public readonly float Weight;
    public readonly Size Size;
    Rectangle view;
    readonly List<(Point origin,Bitmap image)> missing=new List<(Point,Bitmap)>(4);
    readonly List<(RectangleF bounds,PointF[] path,bool faded)> strokes=new List<(RectangleF,PointF[],bool)>();
    readonly List<(Point? origin,Bitmap image)> tiles=new List<(Point?,Bitmap)>(4);
    public TrailTiles(Size size,float weight){Size=size;Weight=weight;}
    public void Dispose() {
        foreach(var tile in tiles)tile.image.Dispose();
        tiles.Clear();
    }
    public void Reset() {
        strokes.Clear();
        for(int i=0;i<tiles.Count;i++)tiles[i]=(null,tiles[i].image);
    }
    public void Add(PointF[] path,bool faded) {
        float left=path[0].X,top=path[0].Y,right=left,bottom=top;
        foreach(var p in path) {
            left=Math.Min(left,p.X);right=Math.Max(right,p.X);
            top=Math.Min(top,p.Y);bottom=Math.Max(bottom,p.Y);
        }
        // Include the pen width and joins when a centreline misses a tile.
        float padding=8*Weight;
        strokes.Add((RectangleF.FromLTRB(left-padding,top-padding,right+padding,bottom+padding),path,faded));
    }
    // Path coordinates are logical pixels. Tile origins and scrolling use the 2x bitmap grid.
    public int Plan(int dx,int dy) {
        missing.Clear();
        int w=Size.Width*2,h=Size.Height*2;
        view=new Rectangle(-dx,-dy,w,h);
        int left=(int)Math.Floor(-dx/(double)w)*w,top=(int)Math.Floor(-dy/(double)h)*h;
        for(int x=left;x<view.Right;x+=w)for(int y=top;y<view.Bottom;y+=h) {
            var origin=new Point(x,y);
            int index=tiles.FindIndex(t=>t.origin==origin);
            bool fill=index<0;
            if(fill) {
                var area=new RectangleF(x*.5f,y*.5f,Size.Width,Size.Height);
                if(!strokes.Exists(s=>area.IntersectsWith(s.bounds)))continue;
                // Reuse the least recently drawn off-screen bitmap, including invalidated ones.
                index=tiles.FindIndex(t=>!t.origin.HasValue);
                if(index<0 && tiles.Count==4)
                    index=tiles.FindIndex(t=>!view.IntersectsWith(new Rectangle(t.origin.Value,view.Size)));
            }
            var image=index<0?new Bitmap(w,h,PixelFormat.Format32bppPArgb):tiles[index].image;
            if(index>=0)tiles.RemoveAt(index);
            tiles.Add((origin,image));
            if(fill)missing.Add((origin,image));
        }
        return missing.Count;
    }
    public void Paint(int i) {
        var (p,image)=missing[i];
        var area=new RectangleF(p.X*.5f,p.Y*.5f,Size.Width,Size.Height);
        using var ink=Graphics.FromImage(image);
        using var pens=new LinePens(false,Weight);
        ink.Clear(Color.Transparent);
        ink.TranslateTransform(-p.X,-p.Y);
        ink.ScaleTransform(2,2);
        foreach(var s in strokes)
            if(area.IntersectsWith(s.bounds))pens.Draw(ink,s.path,s.faded);
    }
    public void Draw(Graphics g) {
        foreach(var tile in tiles)
            if(tile.origin.HasValue && view.IntersectsWith(new Rectangle(tile.origin.Value,view.Size)))
                g.DrawImageUnscaled(tile.image,tile.origin.Value.X-view.X,tile.origin.Value.Y-view.Y);
    }
}
}
