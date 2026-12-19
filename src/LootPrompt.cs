using System;
using System.Drawing;
using System.Windows.Forms;
using static QueensMap.MapArt;

namespace QueensMap {
sealed class LootPrompt : Form {
    const string Warning="开启此功能将大量损毁游戏体验，你将不再体验到尤里卡时刻，慎重！";
    const string Question="我个人仅推荐你在二周目及以后开启，真的确定吗？";

    public LootPrompt() {
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;
        StartPosition=FormStartPosition.CenterParent;
        ClientSize=new Size(408,216);BackColor=Color.FromArgb(20,39,44);ForeColor=White;
        Font=new Font("Microsoft YaHei UI",15,FontStyle.Regular,GraphicsUnit.Pixel);
        Text="开启 NPC 和物品提示";
        Paint+=(o,e)=>{
            using(var pen=new Pen(Color.FromArgb(97,135,132)))e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);
        };
        var title=new Label{Text=Text,AutoSize=true,Location=new Point(22,19),ForeColor=Gold,Font=new Font(Font,FontStyle.Bold)};
        var message=new Label{Location=new Point(26,64),Size=new Size(356,69),
            Font=new Font(Font.FontFamily,18,GraphicsUnit.Pixel),AccessibleName=Warning};
        Controls.AddRange(new Control[]{title,message});
        message.Paint+=(o,e)=>{
            string text=message.AccessibleName;
            int split=text.IndexOf('，')+1;
            var point=Point.Empty;
            const TextFormatFlags flags=TextFormatFlags.NoPadding|TextFormatFlags.SingleLine;
            foreach(string part in System.Text.RegularExpressions.Regex.Split(text.Insert(split,"\n"),"(损毁|尤里卡时刻|\n)")) {
                if(part=="\n"){point=new Point(0,31);continue;}
                var color=part=="损毁" || part=="尤里卡时刻"?Color.FromArgb(255,92,92):White;
                TextRenderer.DrawText(e.Graphics,part,message.Font,point,color,flags);
                point.X+=TextRenderer.MeasureText(e.Graphics,part,message.Font,Size.Empty,flags).Width;
            }
        };
        Button AddButton(string caption,int left,Color bg,Color fg) {
            var b=new Button{Text=caption,Location=new Point(left,151),Size=new Size(172,40),
                FlatStyle=FlatStyle.Flat,BackColor=bg,ForeColor=fg,Cursor=Cursors.Hand};
            b.FlatAppearance.BorderSize=0;Controls.Add(b);return b;
        }
        var cancel=AddButton("取消",26,Color.FromArgb(36,64,69),White);
        cancel.DialogResult=DialogResult.Cancel;CancelButton=cancel;ActiveControl=cancel;
        var next=AddButton("继续",210,Gold,Ink);
        bool second=false;
        var delay=new Timer{Interval=SystemInformation.DoubleClickTime};
        delay.Tick+=(o,e)=>{delay.Stop();next.Enabled=true;};
        Disposed+=(o,e)=>delay.Dispose();
        next.Click+=(o,e)=>{
            if(second){DialogResult=DialogResult.OK;return;}
            second=true;
            message.AccessibleName=Question;message.Invalidate();
            next.Text="确认开启";cancel.Focus();
            // A double-click on Continue must not also accept the second warning.
            next.Enabled=false;delay.Start();
        };
        Deactivate+=(o,e)=>{if(DialogResult==DialogResult.None)DialogResult=DialogResult.Cancel;};
    }
}
}
