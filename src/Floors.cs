using System;
using System.Collections.Generic;
using System.Drawing;
using System.Numerics;

namespace QueensMap {
sealed class Floors {
    public float Height {get;private set;}
    Vector3 last;
    int direction,frames;
    bool initialized,following;
    public void Reset()=>initialized=false;

    public const float SameFloor=2.5f;
    public const float Headroom=12;
    // Focus controls labels, trails and framing. Out-of-focus terrain still supplies context.
    public static bool Visible(float dz,bool only)=>!only || Math.Abs(dz)<=SameFloor;
    public static int Layer(float dz,bool only)=>Math.Abs(dz)<=SameFloor?0:only?-1:1;

    public static bool IsUnderground(float height)=>height< -13;

    // The lower rings and the side halls of the Tower of Knowledge share
    // the same footprint every 12 m. Their floors are not tunnel outlines.
    public static bool TowerStorey(Vector3 p)=>
        p.X>=-55 && p.X<59 && p.Y>=-324 && p.Y< -213 && p.Z>=23 && p.Z<74;

    // The flat map on the small northern platform looks over the flooded
    // floor. Its outlet and the hidden wall are both above the water.
    const int CavernVault=-94;
    public static bool NorthPlatform(Vector3 p)=>
        p.X>=-283 && p.X< -271 && p.Y>=181 && p.Y<197 && p.Z>=-173 && p.Z< -168;

    // From the shore the tower, both arches and the cliff above the tunnel
    // are landmarks. Inside the gallery only the lower wall courses remain.
    public static (Rectangle area,int top) CavernView(Vector3 p) {
        if(p.Z>=-176 && p.Z< -166 && p.X>=-318 && p.X< -192 && p.Y>=120 && p.Y<356) {
            // Stop at the doors into the temple, the tower and the central galleries.
            bool entrance=p.X< -282 && p.Y>=251 && p.Y<314;
            bool shore=p.X>=-286 && (p.Y>=312 || (p.X< -262 && p.Y>=300));
            bool east=p.X>=-222 && (p.Y<225 || p.Y>=241);
            bool north=p.Y<165 || (p.X< -296 && p.Y<234);
            if(entrance || shore || east || north)return (Rectangle.FromLTRB(-380,105,-158,365),CavernVault);
            if(p.X>=-277 && p.X< -222 && p.Y>=231 && p.Y<312)
                return (Rectangle.FromLTRB(-277,231,-209,315),-166);
        }
        // The high bridge overlooks the skull plateau. Keep the secret room
        // at -137 m and the tablet beneath the bridge open when inside.
        var ridge=Rectangle.FromLTRB(-286,226,-200,320);
        if(p.Z>=-152 && p.Z<=-116 &&
           ((p.X>=-302 && p.X<=-263 && p.Y>=206 && p.Y<=258) ||
            (p.Z>=-134 && ridge.Contains((int)Math.Floor(p.X),(int)Math.Floor(p.Y)))))
            return (ridge,-123);
        return default;
    }

    // World coordinates in metres. Keep each dungeon together across lifts and disconnected paths.
    public static (int low,int high)? UndergroundRange(Vector3 p) {
        if(!IsUnderground(p.Z))return null;
        // The eastern shaft has a landing at -238 m, above the ancient domain and castle.
        int deep=p.X>=170?-250:-220;
        if(p.Z<deep)return (-530,deep);
        // The library basement is directly above the prison.
        if(p.Y< -105 && p.X>=-65 && p.X<=160) {
            if(p.Z>=-40)return (-40,-2);
            return p.Z>=-100?(-100,-40):(deep,-100);
        }
        // The summit hall and its -120 m landing sit directly over two
        // matching galleries at -156 and -194 m in the Record of Sins.
        if(p.X>=55 && p.X<125 && p.Y>=-70 && p.Y<=110) {
            if(p.Z>=-66)return (-66,-2);
            return p.Z>=-130?(-130,-66):(deep,-130);
        }
        // The mausoleum reaches -106 in the east. In the west the swamp starts at -101.
        int split=p.X>=125?-110:CavernVault;
        return p.Z>=split?(split,-2):(deep,split);
    }

    // Fit just the connected neighbourhood. A long descent should not shrink the local view.
    public static (Vector3 center,float zoom) Frame(Route route,Vector3 anchor,bool only,Size viewport) {
        var faces=route.World.Ground;
        var low=anchor;var high=anchor;
        int start=route.Nearest(anchor);
        bool Local(int i)=>Math.Abs(faces[i].Center.Z-anchor.Z)<=(only?SameFloor:Headroom);
        if(start>=0 && Local(start)) {
            var seen=new HashSet<int>{start};
            var queue=new Queue<int>();
            queue.Enqueue(start);
            while(queue.Count>0) {
                var face=faces[queue.Dequeue()];
                foreach(var v in face.Corners) {
                    low=Vector3.Min(low,v);high=Vector3.Max(high,v);
                }
                foreach(var edge in face.Next)
                    if(seen.Add(edge.index) && Local(edge.index))
                        queue.Enqueue(edge.index);
            }
        }
        // Leave space for labels and keep a useful radius on lifts or tiny platforms.
        var center=(low+high)*.5f;center.Z=anchor.Z;
        float width=Math.Max(80,high.X-low.X+24),height=Math.Max(80,high.Y-low.Y+24);
        float fit=Math.Min(Math.Max(1,viewport.Width-48)/width,Math.Max(1,viewport.Height-48)/height);
        return (center,Math.Max(.19f,Math.Min(10,fit)));
    }

    public static (Vector3 center,float zoom) WorldFrame(World world,float z,Size viewport) {
        var (low,high)=world.Bounds;
        var center=(low+high)*.5f;center.Z=z;
        float zoom=Math.Min(Math.Max(1,viewport.Width-56)/Math.Max(1,high.X-low.X),
                            Math.Max(1,viewport.Height-56)/Math.Max(1,high.Y-low.Y));
        return (center,zoom);
    }

    public bool Update(Vector3 player) {
        float feet=player.Z-.9f, delta=feet-Height;
        bool warp=!initialized || Math.Abs(delta)>8 || Vector3.DistanceSquared(player,last)>900;
        last=player;
        if(warp){
            initialized=true;following=false;frames=0;Height=feet;return true;
        }
        // Wait out head bob, short jumps and small changes of grade.
        int d=delta>1.45f?1:delta< -1.45f?-1:0;
        frames=d!=0 && d==direction?frames+1:1;direction=d;
        if(!following && (d==0 || frames<(Math.Abs(delta)>3?3:5)))return false;
        following=Math.Abs(delta)>.12f;
        Height+=following?Math.Max(-.4f,Math.Min(.4f,delta*.28f)):delta;
        return true;
    }
}
}
