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

    // Fit the walkable patch under the player, not distant rooms at the same altitude.
    public static (Vector3 center,float zoom) Frame(Route route,Vector3 anchor,float band,Size viewport) {
        var faces=route.World.Ground;
        var low=anchor;var high=anchor;
        int start=route.Nearest(anchor);
        if(start>=0 && Math.Abs(faces[start].Center.Z-anchor.Z)<=band) {
            var seen=new HashSet<int>{start};
            var queue=new Queue<int>();
            queue.Enqueue(start);
            while(queue.Count>0) {
                var face=faces[queue.Dequeue()];
                foreach(var v in face.Corners) {
                    low=Vector3.Min(low,v);high=Vector3.Max(high,v);
                }
                foreach(var edge in face.Next)
                    if(seen.Add(edge.index) && Math.Abs(faces[edge.index].Center.Z-anchor.Z)<=band)
                        queue.Enqueue(edge.index);
            }
        }
        // Leave space for labels and keep a useful radius on lifts or tiny platforms.
        var center=(low+high)*.5f;center.Z=anchor.Z;
        float width=Math.Max(80,high.X-low.X+24),height=Math.Max(80,high.Y-low.Y+24);
        float fit=Math.Min(Math.Max(1,viewport.Width-48)/width,Math.Max(1,viewport.Height-48)/height);
        return (center,Math.Max(.19f,Math.Min(10,fit)));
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
