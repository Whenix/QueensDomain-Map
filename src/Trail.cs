using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace QueensMap {
using V=Vector3;

sealed class Trail {
    const int MaxSamples=60000;
    public const int LifetimeMs=10000;
    readonly TrailStore store;
    TrailData data=new TrailData();
    bool gap=true,dirty;
    public string DirectoryPath=>store.DirectoryPath;
    public bool Keep {get;private set;}
    public bool Available {get;private set;}=true;
    readonly List<(V point,int tick)> recent=new List<(V,int)>();
    public IReadOnlyList<(V point,int tick)> Recent=>recent;
    public IReadOnlyList<V> Samples {get;private set;}
    public IReadOnlyList<Landmark> Pins=>data.Pins;
    // Appends preserve the cached prefix. Replacement or eviction invalidates it.
    public int Revision {get;private set;}
    public string Slot {get;private set;}
    public Trail(string directory,bool? keep=null) {
        store=new TrailStore(directory);
        Keep=keep??store.Keep;
        Samples=data.Samples.AsReadOnly();
    }
    public bool SetKeep(bool value) {
        if(Keep==value)return true;
        Keep=value;gap=true;
        return store.SetKeep(value);
    }
    public void Break() => gap=true;
    public bool Expire(int now) {
        int count=0;
        while(count<Recent.Count && unchecked((uint)(now-Recent[count].tick))>=LifetimeMs)count++;
        if(count>0)recent.RemoveRange(0,count);
        return !Keep && (count>0 || (Recent.Count>1 && Alpha(now,Recent[0].tick)<255));
    }
    public static int Alpha(int now,int tick) {
        uint age=unchecked((uint)(now-tick));
        return age>=LifetimeMs?0:Math.Min(255,(LifetimeMs-(int)age)*255/3000);
    }
    public void Add(V pos)=>Add(pos,Environment.TickCount);
    public void Add(V pos,int now) {
        if(!Available)return;
        // Recent points are memory-only. The persistent track never receives them retroactively.
        float d=Recent.Count==0?0:V.Distance(Recent[Recent.Count-1].point,pos);
        if(!gap && Recent.Count>0 && d<.85f)return;
        if(Recent.Count>0 && (gap || d>10))recent.Add((V.Zero,now));
        recent.Add((pos,now));
        bool split=gap || d>10;
        gap=false;
        if(!Keep)return;
        if(data.Samples.Count>0) {
            float distance=V.Distance(data.Samples[data.Samples.Count-1],pos);
            if(!split && distance<.85f)return;
            if(split || distance>10)data.Samples.Add(V.Zero);
        }
        data.Samples.Add(pos);dirty=true;
        if(data.Samples.Count>MaxSamples){data.Samples.RemoveRange(0,5000);Revision++;}
    }
    public bool Pin(V pos) {
        if(!Available || Slot==null || (!World.Valid(pos) && pos!=V.Zero))return false;
        var near=data.Pins.FirstOrDefault(x=>V.DistanceSquared(x.Point,pos)<9);
        if(near!=null)data.Pins.Remove(near);
        else if(data.Pins.Count<512)data.AddPin(pos);
        else return false;
        dirty=true;
        return Save();
    }
    public void Pause() {
        recent.Clear();gap=true;Available=false;
    }
    public bool Load(string slot,string legacy=null) {
        Pause();
        if(slot==Slot)return Available=true;
        // Keep unsaved data for a retry, but never display or edit it in another session.
        if(!Save())return false;
        var incoming=store.Read(slot,legacy);
        if(incoming==null)return false;
        Adopt(slot,incoming);return true;
    }
    static void Trim(TrailData track) {
        if(track.Samples.Count>MaxSamples)track.Samples.RemoveRange(0,track.Samples.Count-MaxSamples);
    }
    void Adopt(string slot,TrailData incoming) {
        Trim(incoming);
        Slot=slot;data=incoming;Samples=data.Samples.AsReadOnly();Revision++;
        dirty=false;Available=true;
    }
    public bool Bind(string slot,string legacy=null) {
        if(Slot==slot)return Save();
        if(Slot==null || !Slot.StartsWith("Pending-",StringComparison.Ordinal))return Load(slot,legacy);
        if(!Save())return false;
        var merged=store.Read(slot,legacy);
        if(merged==null)return false;
        if(merged.Samples.Count>0 && Samples.Count>0)merged.Samples.Add(V.Zero);
        merged.Samples.AddRange(data.Samples);
        foreach(var pin in Pins)if(!merged.Pins.Any(m=>V.DistanceSquared(m.Point,pin.Point)<9))merged.Pins.Add(pin);
        Trim(merged);
        if((Samples.Count>0 || Pins.Count>0) && !store.Write(slot,merged))return false;
        string pending=Slot;
        Adopt(slot,merged);
        store.RemovePending(pending);
        return true;
    }
    public bool Save() {
        if(!dirty || Slot==null)return true;
        if(!store.Write(Slot,data))return false;
        dirty=false;return true;
    }
}
}
