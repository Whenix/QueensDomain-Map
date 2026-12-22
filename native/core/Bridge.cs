using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace QueensMap;

// Blittable wire layout shared with Core.hpp. All calls for a map run on its one worker thread.
[StructLayout(LayoutKind.Sequential)]
struct Sample {
    public float X,Y,Z,Yaw;
    public int Width,Height,Slot;
    public uint Generation;
    public int State,FlagCount,FlagAge,EventCount;
    public uint Subscription;
}
[StructLayout(LayoutKind.Sequential)]
struct InputEvent { public int Kind,X,Y,Key,Delta,Mods,Buttons; }
[StructLayout(LayoutKind.Sequential)]
unsafe struct Reply {
    public int Width,Height,Expanded,Visible,Shortcut,KeyBytes;
    public uint Subscription;
    public int Changed;
    public void* Pixels;
}

sealed unsafe class Bridge : IDisposable {
    readonly MapSession session;
    readonly MapScreen screen;
    readonly Mutex owner;
    Bitmap bitmap;
    void* pixels;
    int polled;
    uint subscription;
    object indices;
    bool redraw=true, resetPending;

    Bridge(string pak,string saves) {
        owner=new Mutex(true,@"Local\QueensMap.Explorer",out bool first);
        try {
            if(!first)throw new InvalidOperationException("Another QueensMap is running");
            var world=new World(pak);
            var trail=new Trail();
            session=new MapSession(trail,new LootFeed(world),()=>Progress.Files(saves));
            screen=new MapScreen(world,trail,new Route(world),session);
        } catch {
            if(first)owner.ReleaseMutex();
            owner.Dispose();
            throw;
        }
    }
    void FreeBuffer() {
        bitmap?.Dispose();
        bitmap=null;
        NativeMemory.Free(pixels);
        pixels=null;
    }
    public void Dispose() {
        try {session.End();}
        finally {
            screen.Dispose();
            session.Feed.Dispose();
            FreeBuffer();
            owner.ReleaseMutex();
            owner.Dispose();
        }
    }

    void Watch(Span<byte> keys,ref Reply reply) {
        var watch=session.Feed.Indices;
        if(!ReferenceEquals(indices,watch)) {
            if(watch!=null) {
                int offset=0;
                foreach(var item in watch.OrderBy(k=>k.Value)) {
                    offset+=Encoding.ASCII.GetBytes(item.Key,keys.Slice(offset));
                    keys[offset++]=0;
                }
                reply.KeyBytes=offset;
            }
            indices=watch;
            ++subscription;
        }
        reply.Subscription=subscription;
    }
    Size Target(Sample s) {
        var viewport=new Size(s.Width,s.Height);
        if(!screen.Expanded) {
            int side=Math.Clamp(MapScreen.MiniSide(viewport),160,360);
            return new Size(side,side);
        }
        // Keep the input coordinates and the presentation surface on the same scale.
        double ideal=Math.Max(1,Math.Max(960d/s.Width,520d/s.Height));
        double factor=Math.Min(ideal,Math.Min(1920d/s.Width,1080d/s.Height));
        return new Size(Math.Max(960,(int)Math.Round(s.Width*factor)),Math.Max(520,(int)Math.Round(s.Height*factor)));
    }
    Reply Frame(Sample s,ReadOnlySpan<InputEvent> events,ReadOnlySpan<byte> flags,Span<byte> keys) {
        var reply=new Reply();
        int now=Environment.TickCount;
        bool poll=unchecked((uint)(now-polled))>=1600;
        if(poll)polled=now;
        Pose pose=null;
        if((s.State&2)==0) {
            pose=new Pose(s.X,s.Y,s.Z,s.Yaw){Save=(s.Generation,s.Slot),Flags=(byte)s.State};
            if(!pose.Valid)pose=null;
        }
        if(pose!=null && s.Subscription==subscription && flags.Length>0 && s.FlagAge>=0 && s.FlagAge<LootSample.TimeoutMs)
            pose.Loot=session.Feed.Snapshot(flags,unchecked(now-s.FlagAge));
        bool active=pose!=null && !pose.Menu;
        redraw|=session.Update(pose,now,active && !screen.Expanded,screen.Expanded,poll);
        // A new save can arrive while the HUD is hidden. Reset on the first visible frame.
        resetPending|=session.Restarted;
        if(!active) {
            if(screen.Expanded)screen.Cancel();
            redraw=true;
        } else {
            if(resetPending) {
                screen.Cancel();
                events=default;
            }
            screen.Update(pose,resetPending);
            resetPending=false;
            foreach(var e in events) {
                if(e.Kind==7)screen.Cancel();
                else if(e.Kind==5)screen.KeyDown(e.Key);
                else if(e.Kind>=1 && e.Kind<=4 && screen.Expanded) {
                    var target=Target(s);
                    double scale=Math.Min((double)s.Width/target.Width,(double)s.Height/target.Height);
                    int x=(int)Math.Floor((e.X-s.Width*.5)/scale+target.Width*.5);
                    int y=(int)Math.Floor((e.Y-s.Height*.5)/scale+target.Height*.5);
                    screen.Pointer(x,y,
                        e.Buttons,e.Delta,(e.Mods&1)!=0,(e.Mods&2)!=0);
                }
            }
        }
        Watch(keys,ref reply);
        reply.Shortcut=screen.Shortcut;
        reply.Visible=active && screen.Visible?1:0;
        reply.Expanded=reply.Visible!=0 && screen.Expanded?1:0;
        if(reply.Visible==0) {redraw=true;return reply;}
        var size=Target(s);
        if(bitmap==null || bitmap.Size!=size) {
            FreeBuffer();
            pixels=NativeMemory.AllocZeroed((nuint)(size.Width*size.Height),4);
            bitmap=new Bitmap(size.Width,size.Height,4*size.Width,PixelFormat.Format32bppPArgb,(IntPtr)pixels);
            redraw=true;
        }
        if(redraw || screen.Dirty) {
            using var g=Graphics.FromImage(bitmap);
            screen.Draw(g,size);
            redraw=false;
            reply.Changed=1;
        }
        reply.Width=size.Width;
        reply.Height=size.Height;
        reply.Pixels=pixels;
        return reply;
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern void OutputDebugStringW(string value);
    static void Error(Exception ex) => OutputDebugStringW("[QueensMapNative] "+ex.GetType().Name+": "+ex.Message+"\n");

    [UnmanagedCallersOnly(EntryPoint="qm_open")]
    public static nint Open(char* pak,char* saves) {
        try {
            if(pak==null || saves==null || sizeof(Sample)!=52 || sizeof(InputEvent)!=28 || sizeof(Reply)!=40)return 0;
            return GCHandle.ToIntPtr(GCHandle.Alloc(new Bridge(new string(pak),new string(saves))));
        } catch(Exception e) {Error(e);return 0;}
    }
    [UnmanagedCallersOnly(EntryPoint="qm_frame")]
    public static int Render(nint handle,Sample* s,InputEvent* events,byte* flags,byte* keys,int capacity,Reply* reply) {
        try {
            if(handle==0 || s==null || reply==null || keys==null || capacity<0 ||
               s->Width<480 || s->Height<360 || s->Width>16384 || s->Height>16384 ||
               (uint)s->EventCount>512 || (s->EventCount!=0 && events==null) ||
               (uint)s->FlagCount>LootFeed.MaxBytes || (s->FlagCount!=0 && flags==null))return 0;
            var core=(Bridge)GCHandle.FromIntPtr(handle).Target;
            *reply=core.Frame(*s,new ReadOnlySpan<InputEvent>(events,s->EventCount),
                new ReadOnlySpan<byte>(flags,s->FlagCount),new Span<byte>(keys,capacity));
            return 1;
        } catch(Exception e) {Error(e);return 0;}
    }
    [UnmanagedCallersOnly(EntryPoint="qm_close")]
    public static void Close(nint handle) {
        try {
            if(handle==0)return;
            var h=GCHandle.FromIntPtr(handle);
            try { ((Bridge)h.Target).Dispose(); }
            finally { h.Free(); }
        } catch(Exception e) {Error(e);}
    }
}
