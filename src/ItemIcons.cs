using System.Drawing;
using System.Drawing.Drawing2D;
using static QueensMap.MapArt;

namespace QueensMap {
static class ItemIcons {
    public static readonly (ItemGroup group,string label,string name)[] Choices={
        (ItemGroup.Npc,"NPC","NPC"),
        (ItemGroup.Chest,"宝箱","宝箱"),
        (ItemGroup.Secret,"暗格","暗格"),
        (ItemGroup.Consumable,"消耗","消耗品"),
        (ItemGroup.Weapon,"武器","武器"),
        (ItemGroup.Thrown,"投掷","投掷武器"),
        (ItemGroup.Accessory,"饰品","饰品"),
        (ItemGroup.Key,"关键","关键道具"),
        (ItemGroup.Treasure,"宝物","宝物")
    };
    public static Color ColorOf(ItemGroup group)=>group switch {
        ItemGroup.Npc=>Color.FromArgb(110,221,255), ItemGroup.Chest=>Gold, ItemGroup.Secret=>Jade,
        ItemGroup.Consumable=>Green, ItemGroup.Weapon=>White,
        ItemGroup.Thrown=>Color.FromArgb(138,204,254), ItemGroup.Accessory=>Purple,
        ItemGroup.Key=>Gold, ItemGroup.Treasure=>Coral, _=>Gold
    };
    public static void Draw(Graphics g,ItemGroup group,float x,float y,float size,Color color) {
        var state=g.Save();
        g.SmoothingMode=SmoothingMode.AntiAlias;
        g.TranslateTransform(x,y);g.ScaleTransform(size/24,size/24);
        using(var brush=new SolidBrush(color))
        using(var pen=new Pen(color,2){StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round}) {
            void Shape(params Point[] p)=>g.FillPolygon(brush,p);
            switch(group) {
                case ItemGroup.Npc:
                    g.FillEllipse(brush,-4.5f,-10,9,9);
                    g.FillPie(brush,-9,1,18,16,180,180);break;
                case ItemGroup.Chest:
                    Shape(new Point(-10,-2),new Point(-7,-8),new Point(7,-8),new Point(10,-2));
                    g.DrawRectangle(pen,-9,1,18,7);
                    g.FillRectangle(brush,-2,0,4,5);break;
                case ItemGroup.Secret:
                    g.FillRectangle(brush,-10,-9,9,4);g.FillRectangle(brush,1,-9,9,4);
                    foreach(int left in new[]{-10,6}) {
                        g.FillRectangle(brush,left,-3,4,5);g.FillRectangle(brush,left,4,4,5);
                    }
                    Shape(new Point(0,-2),new Point(4,3),new Point(0,8),new Point(-4,3));break;
                case ItemGroup.Consumable:
                    g.DrawLine(pen,-3,-10,3,-10);
                    g.DrawPolygon(pen,new[]{new Point(-2,-9),new Point(-2,-4),new Point(-7,4),new Point(-6,8),
                        new Point(-4,9),new Point(4,9),new Point(6,8),new Point(7,4),new Point(2,-4),new Point(2,-9)});
                    Shape(new Point(-4,1),new Point(4,1),new Point(6,5),new Point(4,9),new Point(-4,9),new Point(-6,5));break;
                case ItemGroup.Weapon:
                    g.RotateTransform(-39);
                    Shape(new Point(-2,-3),new Point(2,-3),new Point(2,7),new Point(0,11),new Point(-2,7));
                    g.DrawLine(pen,-5,-3,5,-3);g.DrawLine(pen,0,-10,0,-3);g.FillEllipse(brush,-2,-11,4,4);break;
                case ItemGroup.Thrown:
                    g.RotateTransform(-45);g.DrawEllipse(pen,-2,-11,4,4);g.DrawLine(pen,0,-7,0,-4);
                    Shape(new Point(0,-6),new Point(4,-1),new Point(0,12),new Point(-4,-1));break;
                case ItemGroup.Accessory:
                    g.DrawEllipse(pen,-7,-10,14,14);
                    Shape(new Point(0,1),new Point(4,6),new Point(0,11),new Point(-4,6));break;
                case ItemGroup.Key:
                    g.RotateTransform(-48);g.DrawEllipse(pen,-4,-11,8,8);
                    g.DrawLine(pen,0,-3,0,10);g.DrawLine(pen,0,9,-4,9);g.DrawLine(pen,0,5,-3,5);break;
                default:
                    Shape(new Point(-4,-10),new Point(4,-10),new Point(2,-6),new Point(-2,-6));
                    Shape(new Point(-3,-4),new Point(3,-4),new Point(8,3),new Point(7,8),new Point(4,10),
                        new Point(-4,10),new Point(-7,8),new Point(-8,3));break;
            }
        }
        g.Restore(state);
    }
}
}
