using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;

namespace QueensMap {

// All mutations happen on the UI thread. The worker receives immutable inputs and only returns data.
sealed class MapSession {
    readonly Func<IEnumerable<FileInfo>> files;
    readonly Trail trail;
    readonly LootFeed feed;
#if QUEENS_NATIVE
    public LootFeed Feed=>feed;
#endif
    public readonly PlayerProgress State=new PlayerProgress();
    (uint generation,int? slot) identity;
    DateTime started;
    Vector3 origin;
    bool initial,active;
    int missed;
    Task<SaveScan> scan;
    string warning;
#if !QUEENS_NATIVE
    string legacy;
#endif
    public SaveIssue Issue {get;private set;}
    public bool Restarted {get;private set;}
    public string Warning {
        get {
            if(warning!=null)return warning;
            if(!active)return null;
#if QUEENS_NATIVE
            if(identity.slot==Pose.NoActiveSave)return "暂时无法读取当前存档，地图进度可能不完整。";
#else
            if(identity.slot==Pose.NoActiveSave)return "暂时无法读取当前存档，足迹和标记单独保存。";
#endif
            if(Issue==SaveIssue.Unsupported)return "无法识别存档格式。请检查游戏和模组版本，地图会保留已有记录。";
            if(Issue==SaveIssue.Unavailable)return "存档暂时无法读取，稍后自动重试。";
            if(State.Disk==null && identity.slot==Pose.UnknownSlot)return "游戏未提供槽号，等待本次保存后再匹配。";
            return null;
        }
    }
    public MapSession(Trail trail,LootFeed feed,Func<IEnumerable<FileInfo>> files=null) {
        this.trail=trail;this.feed=feed;this.files=files;
    }
    void Start(Pose player,int now) {
        End();
        if(feed?.Indices!=null)State.WaitForLoot(now);
        active=Restarted=true;
        started=DateTime.UtcNow;
        origin=player.Point;identity=player.Save;
        initial=identity.slot!=Pose.UnknownSlot;
#if !QUEENS_NATIVE
        OpenPending();
#endif
    }
#if QUEENS_NATIVE
    public void Pin(Vector3 point) {
        if(active)warning=trail.Pin(point)?null:"无法添加标记，请检查位置或移除已有标记。";
    }
#else
    void OpenPending() {
        warning=trail.Load("Pending-"+Guid.NewGuid().ToString("N"))?null:"无法保存上个存档的足迹，已暂停记录并等待重试。";
    }
#endif
    public void End() {
        // Dropping the task handle prevents a late result from binding the next session.
        scan=null;active=false;missed=0;Issue=SaveIssue.None;
        State.Reset();
#if QUEENS_NATIVE
        warning=null;
        trail.Reset();
#else
        legacy=null;
        trail.Pause();
        Flush();
#endif
    }
#if !QUEENS_NATIVE
    // A save immediately before quitting can arrive between polls. Never run this
    // catch-up on a PID or save switch, where the files could belong to a new player.
    public void Finish(Pose last) {
        if(active && trail.Available && last!=null && last.Save==identity && identity.slot>=0 && State.Disk==null) {
            if(initial)Apply(Progress.Scan(origin,DateTime.MinValue,null,files,identity.slot));
            if(!initial && State.Disk==null)Apply(Progress.Scan(last.Point,started,null,files,identity.slot));
        }
        End();
    }
    void Flush() {
        warning=trail.Save()?null:"无法写入足迹或标记，记录暂时保留在内存中。";
    }
    public void Pin(Vector3 point) {
        if(!active || !trail.Available)return;
        warning=trail.Pin(point)?null:"标记未能保存，请检查标记数量或本地记录文件。";
    }
    void Bind() {
        var disk=State.Disk;
        if(disk!=null && trail.Slot!=disk.Slot)
            warning=trail.Bind(disk.Slot,legacy)?null:"足迹合并失败，暂存记录已保留，稍后自动重试。";
    }
#endif
    void Schedule(Vector3 position) {
        if(scan!=null || identity.slot==Pose.NoActiveSave)return;
        var disk=State.Disk;
        var since=initial?DateTime.MinValue:started;
        if(initial)position=origin;
        int? world=identity.slot>=0?identity.slot:null;
        scan=Task.Run(()=>Progress.Scan(position,since,disk,files,world));
    }
    void Apply(SaveScan result) {
        Issue=result.Issue;
        // If an initial candidate was unreadable, retry the full set at the original position.
        if(Issue==SaveIssue.Unavailable || Issue==SaveIssue.Unsupported)return;
        initial=false;
        if(result.Next==null)return;
        State.FromDisk(result.Next);
#if !QUEENS_NATIVE
        legacy=result.Legacy;
        Bind();
#endif
    }
    public bool Update(Pose player,int now,bool record,bool mapVisible,bool poll) {
        Restarted=false;
        if(player==null) {
            trail.Break();
            if(active && ++missed>45 && !mapVisible){End();return true;}
            return trail.Expire(now) | State.Update(feed,null,now);
        }
        missed=0;
        // Check identity before even looking at completed tasks, including on the same game PID.
        if(active && identity.slot==Pose.UnknownSlot && player.Save.slot>=0 &&
           identity.generation==player.Save.generation && State.Disk==null) {
            // Only the same save object can resolve an unknown slot without a new generation.
            scan=null;identity=player.Save;origin=player.Point;
            initial=true;poll=true;
        } else if(!active || identity!=player.Save)Start(player,now);
        bool redraw=Restarted;
        if(scan!=null && scan.IsCompleted) {
            var result=scan.GetAwaiter().GetResult();scan=null;
            redraw|=result.Next!=null || Issue!=result.Issue;
            Apply(result);
        }
        if(poll || Restarted) {
#if QUEENS_NATIVE
            Schedule(player.Point);
#else
            if(!trail.Available)OpenPending();
            if(trail.Available) {
                Flush();Bind();
                Schedule(player.Point);
            }
#endif
        }
        redraw|=State.Update(feed,player.Loot,now);
        redraw|=trail.Expire(now);
        if(record)trail.Add(player.Point,now);else trail.Break();
        return redraw;
    }
}
}
