using System;
using System.Drawing;
#if !QUEENS_NATIVE
using System.Windows.Forms;
#endif

namespace QueensMap {
// Use the game client before the map margins. Keep the same layout on ultrawide
// screens and never shrink the existing controls in a small window.
readonly struct UiScale {
    readonly float ratio;
    public float Factor=>Math.Max(1,ratio);
    public UiScale(Size game){ratio=Math.Min(game.Width/1920f,game.Height/1080f);}
    public int Px(int units)=>(int)Math.Round(units*Factor);
    public int Units(int pixels)=>(int)Math.Round(pixels/Factor);
    public Size Units(Size s)=>new Size(Units(s.Width),Units(s.Height));
    public Point Units(Point p)=>new Point((int)Math.Floor(p.X/Factor),(int)Math.Floor(p.Y/Factor));
    public PointF Units(PointF p)=>new PointF(p.X/Factor,p.Y/Factor);
    public void Apply(Graphics g)=>g.ScaleTransform(Factor,Factor);
#if !QUEENS_NATIVE
    public void SetFont(Control control,Font original) {
        var old=control.Font;
        control.Font=Factor==1?original:new Font(original.FontFamily,original.Size*Factor,original.Style,GraphicsUnit.Pixel);
        if(old!=original)old.Dispose();
    }
#endif
}
}
