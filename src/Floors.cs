using System;
using System.Numerics;

namespace QueensMap {
sealed class Floors {
    public float Height {get;private set;}
    Vector3 last;
    int direction,frames;
    bool initialized,following;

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
