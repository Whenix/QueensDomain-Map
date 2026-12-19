using System;
using System.IO;
using System.Numerics;
using System.Linq;
using System.Reflection;
using System.Drawing;
using System.Windows.Forms;
using QueensMap;
class UiCheck {
   [STAThread] static void Main(string[] args) {
     try {
        App.SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        var w=new World(Game.FindPak(args.FirstOrDefault()));
        var p=new Pose(460,400,155,153);
        var fixture=Path.Combine(Path.GetTempPath(),"QueensMapUI-"+Guid.NewGuid().ToString("N"));
        var m=new Explorer(w,new Trail(fixture));
        var r=new Route(w);
        var t=new Trail();
        var xmap=typeof(Explorer).GetField("large",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(m) as MapArt;
        xmap.Trail.Samples.AddRange(t.Samples); xmap.Player=p;xmap.Live=true;xmap.Center=p.Point;xmap.FloorZ=p.Point.Z-.9f;
        xmap.Stack.Update(p.Point);
        object Field(string key)=>typeof(Explorer).GetField(key,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(m);
        void Call(string method,params object[] values)=>typeof(Explorer).GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(m,values);
        var area=new Form{FormBorderStyle=FormBorderStyle.None,Size=new Size(1500,920),Opacity=0};
        ((Game)Field("game")).Window=area.Handle;
        m.Opacity=0;Call("Expand");Application.DoEvents();
        if(!m.Visible || m.FormBorderStyle!=FormBorderStyle.None || m.ShowInTaskbar)throw new Exception("Map is not in game bounds");
        var canvas=(Canvas)Field("map");
        ((Label)Field("source")).Text="●   定位预览     1 m";
        ((Label)Field("place")).Text=w.AreaAt(p.Point)+"   ·   近 骑士营地";
        Call("Stats");Call("Message");
        if(((Label)Field("stats")).Text!="")throw new Exception("Unexpected pending save text");
        if(((Label)Field("status")).Text!="")throw new Exception("Unexpected idle map text");
        void Mouse(string method,int x,int y,int delta=0)=>typeof(Canvas).GetMethod(method,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(canvas,new object[]{new MouseEventArgs(MouseButtons.Left,1,x,y,delta)});
        Vtest();
        void Vtest(){
            var old=xmap.Center;var scale=xmap.Scale;
            Mouse("OnMouseDown",200,100);Mouse("OnMouseMove",340,190);Mouse("OnMouseUp",340,190);
            if(xmap.Center==old || canvas.Follow)throw new Exception("Pan failed");
            var floor=xmap.FloorZ;
            Mouse("OnMouseWheel",250,300,120);
            if(xmap.Scale<=scale || xmap.FloorZ!=floor)throw new Exception("Wheel must only zoom");
            Call("Home");
            var small=(MapArt)Field("mini");
            var layer=(Button)Field("layers");
            if(layer.Text!="自动分层")throw new Exception("Unexpected layer label");
            layer.PerformClick();
            if(!xmap.ThisFloorOnly || !small.ThisFloorOnly || layer.Text!="查看本层")throw new Exception("Layer button failed");
            var panel=m.Controls.OfType<Panel>().Single(c=>c.Dock==DockStyle.Left);
            if(!panel.Controls.OfType<Panel>().SelectMany(c=>c.Controls.OfType<Button>()).Any(b=>b.Visible && b.Text=="在脚下标记或取消"))
                throw new Exception("Missing marker button or stale shortcut");
            void Click(string name)=>panel.Controls.OfType<Button>().Single(b=>b.Text==name).PerformClick();
            var range=xmap.Depth;
            range.Begin(new Point(range.Rail,range.Top));range.Move(range.Y(-325));range.End();
            range.Begin(new Point(range.Rail,range.Bottom));range.Move(range.Y(-390));range.End();
            canvas.Recenter(w.Locations["Castle_Start_Save"].Point,5,false);
            Click("全游戏地图");
            if(!canvas.WholeMap || canvas.Preview || xmap.Scale>=1 || xmap.LimitToFloor || !small.LimitToFloor ||
               range.Limited || xmap.FloorZ!=xmap.Stack.Height || !layer.Text.StartsWith("自动分层"))
                throw new Exception("World map retained the depth, landmark or local filter");
            void EntireWorld() {
                using(var image=new Bitmap(canvas.Width,canvas.Height))using(var g=Graphics.FromImage(image)){
                    xmap.Draw(g,image.Size);
                    bool Outside(Vector3 point){
                        var pixel=xmap.Screen(point);
                        return pixel.X<0 || pixel.X>=range.Bounds.Left || pixel.Y<0 || pixel.Y>=canvas.Height;
                    }
                    if(w.Ground.Concat(w.MetalTops).SelectMany(f=>f.Corners).Any(Outside) ||
                       w.Locations.Values.Any(spot=>Outside(spot.Point) || !xmap.Hits.Any(h=>h.mark==spot)))
                        throw new Exception("World map clipped a region or landmark");
                }
            }
            EntireWorld();
            using(var image=new Bitmap(m.Width,m.Height)){
                m.DrawToBitmap(image,m.ClientRectangle);image.Save("test/world.png");
            }
            int savedWidth=m.Width;
            m.Width=800;EntireWorld();m.Width=savedWidth;
            range.Begin(new Point(range.Rail,range.Top));range.Move(range.Y(-320));range.End();
            canvas.FitWorld();
            if(!range.Limited)throw new Exception("Reframing discarded a new depth range");
            Click("全游戏地图");EntireWorld();
            Click("回到位置");
            if(!xmap.LimitToFloor || !small.LimitToFloor)throw new Exception("World map overwrote local floor preference");
            Console.WriteLine("Whole world after strict view, range, preview and resize OK");
            layer.PerformClick();
            if(xmap.ThisFloorOnly || small.ThisFloorOnly || !layer.Text.StartsWith("自动分层"))throw new Exception("Two-mode cycle failed");
            var lab=w.Locations["AI_Ossi_Save"].Point;
            var gate=w.Locations["Autumn_Teleporter"];
            var castle=w.Locations["Castle_Start_Save"].Point;
            xmap.Player=new Pose(0,0,0,0){Point=lab+new Vector3(0,0,.9f)};
            canvas.Recenter(lab,Canvas.HomeZoom,true);
            Mouse("OnMouseWheel",250,300,-3600);
            if(xmap.Scale>=1 || xmap.FloorZ!=lab.Z)throw new Exception("Zoom locked to local frame");
            canvas.Recenter(lab,Canvas.HomeZoom,true);
            Mouse("OnMouseDown",200,100);Mouse("OnMouseMove",340,190);Mouse("OnMouseUp",340,190);
            var pan=xmap.Center;
            canvas.TrackFloor(lab.Z+1);
            if(xmap.FloorZ!=lab.Z+1 || xmap.Center!=pan)throw new Exception("Pan froze the live height");
            canvas.TrackFloor(lab.Z);
            Click("本层全图");
            using(var pic=new Bitmap(canvas.Width,canvas.Height))using(var g=Graphics.FromImage(pic)){
                xmap.Draw(g,pic.Size);
                if(!canvas.Overview || !xmap.Hits.Any(h=>h.mark==gate))throw new Exception("Gate missing in lab overview");
                layer.PerformClick();xmap.Draw(g,pic.Size);
                if(xmap.Hits.Any(h=>h.mark==gate))throw new Exception("Shrine leaked into strict floor");
                layer.PerformClick();
            }
            xmap.Player.Point=castle+new Vector3(0,0,.9f);
            canvas.TrackFloor(castle.Z);
            if(!canvas.Overview || xmap.FloorZ!=castle.Z || Vector3.Distance(xmap.Center,castle)>220)
                throw new Exception("Stale overview after teleport");
            canvas.Recenter(lab,6,false);canvas.TrackFloor(castle.Z);
            if(xmap.FloorZ!=lab.Z)throw new Exception("Lost landmark preview");
            var depth=xmap.Depth;
            int rail=depth.Rail;
            void Drag(int x,int y,int end) {
                Mouse("OnMouseDown",x,y);Mouse("OnMouseMove",x,end);Mouse("OnMouseUp",x,end);
            }
            var at=new Vector3(castle.X,castle.Y,-348);
            xmap.Player.Point=at+new Vector3(0,0,.9f);
            xmap.Stack.Update(xmap.Player.Point);
            canvas.Recenter(at,1.41f,true);
            if(!depth.Automatic || depth.High!=-336 || depth.Top>=depth.Bottom || small.Depth!=null)throw new Exception("Unexpected range at startup");
            Drag(rail,depth.Top,depth.Y(-284));
            Drag(rail,depth.Bottom,depth.Y(-407));
            if(Math.Abs(depth.High+284)>2 || Math.Abs(depth.Low+407)>2 || xmap.Center!=at || xmap.Route.Goal.HasValue)
                throw new Exception("Dragging handles changed camera or selected a route");
            int low=depth.Low,high=depth.High;
            int middle=(depth.Y(high)+depth.Y(low))/2;
            Drag(rail,middle,middle+10);
            if(depth.Low>=low || depth.High-depth.Low!=high-low)throw new Exception("Depth span drag");
            low=depth.Low;high=depth.High;
            Mouse("OnMouseWheel",rail,depth.Y(high),120);
            if(depth.High!=high+1 || depth.Low!=low || xmap.Scale!=1.41f)throw new Exception("Depth fine adjustment zoomed the map");
            using(var image=new Bitmap(canvas.Width,canvas.Height)){
                canvas.DrawToBitmap(image,canvas.ClientRectangle);
                image.Save("test/depth.png");
            }
            Mouse("OnMouseWheel",150,150,-120);canvas.TrackFloor(-347);
            if(depth.Low!=low || depth.High!=high+1 || xmap.Scale>=1.41f)throw new Exception("Depth range lost on zoom or height change");
            Drag(rail,depth.Y(depth.High),depth.Bottom+90);
            if(depth.High!=depth.Low+1)throw new Exception("Depth handles crossed");
            Drag(rail+40,depth.Y(depth.Low)-13,depth.Y(depth.Low)-55);
            if(depth.High<=depth.Low+1)throw new Exception("Narrow range grip stuck");
            int header=depth.Bounds.Top+17;
            Drag(rail,header,header);
            if(!depth.Collapsed || !depth.Limited)throw new Exception("Collapsing reset the range");
            Drag(rail,header,header);
            int reset=depth.Bounds.Bottom-20;
            Drag(rail,reset,reset);
            if(!depth.Automatic || depth.High!=-335 || depth.Collapsed || xmap.Route.Goal.HasValue)throw new Exception("Reset did not follow the floor");
            Console.WriteLine("Depth handles, interval drag, fine adjustment, zoom, collapse and reset OK");
            xmap.Player=p;
            xmap.Stack.Update(p.Point);
            Call("Home");
            if(!canvas.Follow)throw new Exception("Home failed");
            var keep=(CheckBox)panel.Controls["KeepTrail"];
            if(keep.Checked || !keep.Visible)throw new Exception("Unexpected retention default");
            if(keep.Top<layer.Bottom || keep.Top-layer.Bottom>12 ||
               panel.Controls.OfType<Label>().Any(c=>c.Visible && c.Top>=layer.Bottom && c.Left<keep.Right && c.Top<keep.Bottom))
                throw new Exception("Trail control must directly follow the floor button without a material legend");
            keep.Checked=true;
            if(!xmap.Trail.Keep || !small.Trail.Keep)throw new Exception("Retention did not sync");
            keep.Checked=false;
            if(xmap.Trail.Keep || small.Trail.Keep)throw new Exception("Temporary mode did not sync");
            Directory.Delete(fixture);
            var toggle=(Button)panel.Controls["ToggleLoot"];
            var filters=panel.Controls["LootFilters"];
            var chips=filters.Controls.OfType<Button>().ToList();
            var chests=filters.Controls.OfType<CheckBox>().Single();
            void Off(){
                if(filters.Visible || chests.Checked || xmap.Loot || small.Loot || xmap.Items!=0 || small.Items!=0)
                    throw new Exception("Loot visible before both confirmations");
            }
            void Prompt(int confirmations){
                Exception failure=null;
                using(var driver=new Timer{Interval=60}){
                    int step=0;
                    driver.Tick+=(o,e)=>{
                        var dialog=Application.OpenForms.OfType<LootPrompt>().Single();
                        try {
                            Off();
                            var message=dialog.Controls.OfType<Label>().Single(l=>l.AccessibleName!=null);
                            var next=dialog.Controls.OfType<Button>().Single(b=>b!=dialog.CancelButton);
                            if(!next.Enabled)return;
                            if(step==0 && !message.AccessibleName.Contains("体验到尤里卡时刻"))throw new Exception("Missing warning");
                            if(step==1 && (!message.AccessibleName.Contains("二周目") || next.Text!="确认开启"))throw new Exception("Missing second warning");
                            if(confirmations==2)using(var b=new Bitmap(dialog.Width,dialog.Height)){
                                dialog.DrawToBitmap(b,dialog.ClientRectangle);b.Save($"test/warning-{step+1}.png");
                            }
                            if(step==confirmations){dialog.CancelButton.PerformClick();return;}
                            next.PerformClick();step++;
                            if(step==1 && next.Enabled)throw new Exception("Double-click could skip confirmation");
                        } catch(Exception ex){failure=ex;dialog.DialogResult=DialogResult.Cancel;}
                    };
                    driver.Start();toggle.PerformClick();
                }
                if(failure!=null)throw failure;
            }
            Off();
            using(var preview=new Bitmap(m.Width,m.Height)) {
                m.DrawToBitmap(preview,m.ClientRectangle);preview.Save("test/default.png");
            }
            Prompt(0);Off();Prompt(1);Off();
            if(new LootPreferences(fixture).Confirmed)throw new Exception("Cancel stored acceptance");
            Prompt(2);
            if(!filters.Visible || chips.Count!=7 || !chests.Checked || !xmap.Loot || !small.Loot)throw new Exception("Loot did not unlock");
            void Choose(string name)=>chips.Single(b=>b.AccessibleName==name).PerformClick();
            Choose("饰品");Choose("关键道具");
            if(xmap.Items!=(ItemGroup.Key|ItemGroup.Accessory) || small.Items!=xmap.Items)throw new Exception("Multiple groups failed");
            Choose("NPC");
            if(xmap.Items!=(ItemGroup.Key|ItemGroup.Accessory|ItemGroup.Npc) || small.Items!=xmap.Items)throw new Exception("NPC toggle changed item selection");
            Choose("饰品");Choose("关键道具");chests.Checked=false;
            if(xmap.Loot || small.Loot || small.Items!=ItemGroup.Npc)throw new Exception("Independent filters failed");
            toggle.PerformClick();Off();
            var saved=new LootPreferences(fixture);
            if(!saved.Confirmed || saved.Enabled || saved.Items!=ItemGroup.Npc || saved.Chests)throw new Exception("Saved filters lost");
            toggle.PerformClick();
            if(xmap.Items!=ItemGroup.Npc || small.Items!=ItemGroup.Npc || xmap.Loot || small.Loot)
                throw new Exception("Reopening did not restore filters");
            chests.Checked=true;Choose("关键道具");Choose("武器");Choose("消耗品");
            xmap.Scale=9;
        }
        Call("Message");
        var credit=m.Controls.Find("Credit",true).Single();
        var status=(Label)Field("status");
        int originalWidth=m.Width;
        foreach(int width in new[]{800,1920,originalWidth}){
            m.Width=width;
            if(credit.Text!="whenix制作\nby GPT-6.3 Astra" || credit.Left<status.Right ||
               credit.Right!=credit.Parent.ClientSize.Width || credit.Parent.Bottom!=m.ClientSize.Height ||
               credit.GetPreferredSize(Size.Empty).Height>credit.Height)
                throw new Exception("Map credit layout");
        }
        using(var b=new Bitmap(m.Width,m.Height)) {
            m.DrawToBitmap(b,new Rectangle(0,0,b.Width,b.Height));b.Save("test/full.png");
        }
        var a1=new MapArt(w,t,r,true){Live=true,Player=p,Center=p.Point,FloorZ=p.Point.Z-.9f,Scale=4};
        a1.Stack.Update(p.Point);
        void Circle(string name,int width,Pose pose){
           a1.Player=pose;a1.Center=pose.Point;a1.FloorZ=pose.Point.Z-.9f;a1.Scale=width/90f;
           using(var b=new Bitmap(width*2,width*2))
           using(var g=Graphics.FromImage(b))
           using(var view=new Bitmap(width,width))
           using(var gfx=Graphics.FromImage(view))
           using(var circle=new System.Drawing.Drawing2D.GraphicsPath()){
             g.ScaleTransform(2,2);
             a1.Draw(g,view.Size);
             circle.AddEllipse(1,1,width-2,width-2);gfx.SetClip(circle);
             gfx.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.Bilinear;
             gfx.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.Half;
             gfx.DrawImage(b,new Rectangle(0,0,width,width));view.Save("test/"+name+".png");
           }
        }
        Circle("round",316,p);
        Circle("camp",316,new Pose(4800,2450,360,223));
        Circle("lab",316,new Pose(-58700,6230,-32770,25));
        Circle("landing",316,new Pose(-52010,17175,-34200,172));
        Circle("compact",207,p);
        Call("Fold",false); if(m.Visible)throw new Exception("Fold failed");
        var ov=new Overlay(a1){Opacity=0};
        ov.UpdateView(area.Handle,true,true);
        Console.WriteLine("visible="+ov.Visible+" bounds "+ov.Bounds);
        Console.WriteLine("flags "+GetWindowLong(ov.Handle,-20).ToString("X"));
        if(!ov.Visible || (GetWindowLong(ov.Handle,-20)&0x08000020)!=0x08000020)throw new Exception("Mouse pickup");
        ov.UpdateView(area.Handle,false,true);Console.WriteLine("hidden="+!ov.Visible);ov.Close();m.Close();area.Dispose();
        if(File.Exists(Path.Combine(fixture,"loot-watch.bin")))throw new Exception("Loot watch still active");
        using(var fresh=new Explorer(w,new Trail(fixture))) {
            var art=(MapArt)typeof(Explorer).GetField("mini",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(fresh);
            if(!art.Loot || art.Items!=xmap.Items)throw new Exception("Restart did not restore loot preferences");
            fresh.Opacity=0;fresh.Show();
            ((Button)fresh.Controls.Find("ToggleLoot",true).Single()).PerformClick();
            if(art.Loot || art.Items!=ItemGroup.None)throw new Exception("Filters did not turn off");
            fresh.Close();
        }
        if(new LootPreferences(fixture).Enabled)throw new Exception("Disabled choice forgotten");
        File.Delete(Path.Combine(fixture,"loot.settings"));
        Directory.Delete(fixture);
        Console.WriteLine("Consent, restart and filter retention OK");
     } catch(Exception e) { Console.WriteLine(e.Message+" "+e.StackTrace);Environment.ExitCode=1; }
   }
   [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
}
