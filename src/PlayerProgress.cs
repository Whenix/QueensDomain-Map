using System;
using System.Collections.Generic;
using System.Linq;

namespace QueensMap {

sealed class LootSample {
    public const int TimeoutMs=2000;
    public readonly byte[] Bytes;
    public readonly int Tick;
    public LootSample(byte[] bytes,int tick){Bytes=bytes;Tick=tick;}
    public bool Fresh(int now)=>unchecked((uint)(now-Tick))<TimeoutMs;
}

// UI-thread owner of player state. A valid live snapshot overrides both true and false
// for its own keys only. Checkpoints and all other IDs still come from disk.
sealed class PlayerProgress {
    public Progress Disk {get;private set;}
    LootSample live;
    int? waitingSince;
    IReadOnlyDictionary<string,int> indices;
    public bool Connected=>live!=null;
    public void FromDisk(Progress disk)=>Disk=disk;
    public void Reset(){Disk=null;ClearLive();}
    public void ClearLive(){live=null;indices=null;waitingSince=null;}
    public void WaitForLoot(int now)=>waitingSince=now;
    public bool Update(LootFeed feed,LootSample sample,int now) {
        if(sample!=null && sample!=live && sample.Fresh(now) && feed.Valid(sample.Bytes)) {
            bool changed=live==null || indices!=feed.Indices;
            if(!changed)for(int i=16;i<sample.Bytes.Length;i++)
                if(sample.Bytes[i]!=live.Bytes[i]){changed=true;break;}
            indices=feed.Indices;live=sample;waitingSince=null;
            return changed;
        }
        // Give a new subscription time to answer before using a possibly older save.
        if(waitingSince.HasValue && unchecked((uint)(now-waitingSince.Value))>=LootSample.TimeoutMs) {
            waitingSince=null;
            return Disk!=null;
        }
        if(live==null || (live.Fresh(now) && indices==feed.Indices))return false;
        ClearLive();return true;
    }
    bool Unlocked(string id) {
        if(id==null)return false;
        if(live!=null && indices.TryGetValue(id,out int i) && live.Bytes[i]!=2)return live.Bytes[i]!=0;
        return Disk!=null && Disk.Unlocked.Contains(id);
    }
    public bool Seen(Landmark mark) {
        if(Unlocked(mark.Id))return true;
        if(mark is Npc npc)return Unlocked(npc.Journal) || Unlocked(npc.Ends);
        if(mark.Activators==null || mark.Activators.Count==0)return false;
        foreach(var id in mark.Activators)if(!Unlocked(id))return false;
        return true;
    }
    public bool Remaining(Landmark mark) {
        if(live==null && (waitingSince.HasValue || Disk==null))return false;
        if(mark is Npc npc) {
            if(npc.IsSpirit && !Unlocked(Npc.MirrorReward))return false;
            if(Seen(npc))return false;
            if(npc.Requires!=null && !Unlocked(npc.Requires))return false;
            // Completing the quest can precede the scene change. While the manager
            // still has scene 0 loaded, the living NPCs are the ones in the room.
            return npc.AfterQuest==Unlocked(npc.QuestId??npc.Quest);
        }
        if(mark.Contents==null || mark.Contents.Count==0)return !Seen(mark);
        foreach(var child in mark.Contents)if(!Seen(child))return true;
        return false;
    }
    public string Title(Landmark mark) {
        if(mark.Contents==null)return mark.Title;
        var names=mark.Contents.Where(x=>!Seen(x)).Select(x=>x.Name).Distinct().ToArray();
        if(names.Length==0)return mark.Name;
        return (Seen(mark)?"可拾取":mark.Kind==Kind.Secret?"暗格":mark.Name)+" · "+string.Join("、",names);
    }
}
}
