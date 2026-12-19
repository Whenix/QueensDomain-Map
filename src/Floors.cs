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

    public const float SameFloor=2.5f;
    public const float Headroom=12;
    // Focus controls labels, trails and framing. Out-of-focus terrain still supplies context.
    public static bool Visible(float dz,bool only)=>only?Math.Abs(dz)<=SameFloor:dz<=Headroom;
    public static int Layer(float dz,bool only)=>Math.Abs(dz)<=SameFloor?0:Visible(dz,only)?1:-1;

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
        var low=new Vector3(float.MaxValue);var high=new Vector3(float.MinValue);
        void Include(Vector3 v) {low=Vector3.Min(low,v);high=Vector3.Max(high,v);}
        foreach(var face in world.Ground)foreach(var v in face.Corners)Include(v);
        foreach(var face in world.MetalTops)foreach(var v in face.Corners)Include(v);
        foreach(var spot in world.Locations.Values)Include(spot.Point);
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
