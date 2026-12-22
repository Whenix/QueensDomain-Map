using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace QueensMap {
sealed class LootPreferences {
    public bool Confirmed,Enabled;
    public ItemGroup Items=ItemGroup.Containers;
#if !QUEENS_NATIVE
    readonly string path,miniPreference;
    public bool MiniNoSpoilers=>File.Exists(miniPreference);
    public LootPreferences(string directory) {
        path=Path.Combine(directory,"loot.settings");
        miniPreference=Path.Combine(directory,"mini-no-spoilers.enabled");
        try {
            if(!File.Exists(path))return;
            var lines=File.ReadAllLines(path);
            if(lines.Length<3 || !bool.TryParse(lines[1],out bool enabled))return;
            if(lines.Length==4 && lines[0]=="confirmed-v1" && bool.TryParse(lines[2],out bool chests) &&
               byte.TryParse(lines[3],out byte old) && old<=127)
                Items=(ItemGroup)old | (chests?ItemGroup.Containers:ItemGroup.None);
            else if(lines.Length==3 && lines[0]=="confirmed-v2" && int.TryParse(lines[2],out int mask) &&
                    ((ItemGroup)mask & ~ItemGroup.All)==0)
                Items=(ItemGroup)mask;
            else return;
            Confirmed=true;Enabled=enabled;
        } catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){}
    }
    // This choice can be made before the player has opted into item hints.
    public bool SetMiniNoSpoilers(bool hide) {
        try {
            if(hide) {
                Directory.CreateDirectory(Path.GetDirectoryName(miniPreference));
                File.WriteAllText(miniPreference,"");
            } else File.Delete(miniPreference);
            return true;
        } catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){return false;}
    }
    public bool Save() {
        if(!Confirmed)return false;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path,new[]{"confirmed-v2",Enabled.ToString(),((int)Items).ToString()});
            return true;
        } catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){return false;}
    }
#endif
}

// Only the identifiers used by map hints are written here, never player progress.
sealed class LootFeed : IDisposable {
    readonly World world;
    public IReadOnlyDictionary<string,int> Indices {get;private set;}
    byte[] session;
    int namedStart;
    public const int MaxBytes=3072;
#if QUEENS_NATIVE
    public LootFeed(World world) {this.world=world;}
#else
    readonly string path;
    public LootFeed(World world,string directory) {
        this.world=world;
        path=Path.Combine(directory,"loot-watch.bin");
    }
#endif
    public bool Enable() {
        var npcs=world.Marks.OfType<Npc>().ToArray();
        var ids=world.Marks.Where(m=>m.IsLoot).SelectMany(m=>m.Contents==null?
            new[]{m}.AsEnumerable():m.Contents.Concat(new[]{m})).Where(m=>m.Id!=null).Select(m=>m.Id)
            .Concat(npcs.Select(n=>n.Id).Concat(world.Marks.Select(m=>m.QuestId)).Where(id=>id!=null))
            .Concat(world.Marks.Where(m=>m.Activators!=null).SelectMany(m=>m.Activators)).Distinct().ToArray();
        var names=npcs.SelectMany(n=>new[]{n.Journal,n.IsSpirit?Npc.MirrorReward:null})
            .Concat(world.Marks.Where(m=>m.Quest!=null || m.Requires!=null || m.Ends!=null)
                .SelectMany(m=>new[]{m.Quest,m.Requires,m.Alternative,m.Ends}))
            .Where(n=>n!=null && Regex.IsMatch(n,@"^[@+][A-Za-z0-9_]+\z")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(ids.Length==0 || ids.Length+16>MaxBytes)return false;
        if(ids.Length+names.Length+16>MaxBytes || names.Sum(n=>n.Length+1)>4096)names=Array.Empty<string>();
        var nonce=Guid.NewGuid().ToByteArray();
        try {
#if !QUEENS_NATIVE
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var output=new BinaryWriter(new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None))) {
                output.Write(nonce);
                // QMN1 adds null-terminated quest (+) and journal (@) keys after the GUIDs.
                output.Write(Encoding.ASCII.GetBytes("QMN1"));
                output.Write((ushort)ids.Length);
                // Id is the raw 16 bytes from the package in BitConverter order.
                foreach(var id in ids)foreach(var hex in id.Split('-'))output.Write(Convert.ToByte(hex,16));
                foreach(var name in names)output.Write(Encoding.ASCII.GetBytes(name+"\0"));
            }
#endif
            var indices=new Dictionary<string,int>(ids.Length+names.Length,StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<ids.Length;i++)indices.Add(ids[i],16+i);
            namedStart=16+ids.Length;
            for(int i=0;i<names.Length;i++)indices.Add(names[i],namedStart+i);
            Indices=indices;session=nonce;
            return true;
        } catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){return false;}
    }
    public bool Valid(byte[] packet) {
        if(session==null || packet==null || packet.Length!=16+Indices.Count)return false;
        for(int i=0;i<16;i++)if(session[i]!=packet[i])return false;
        // Older UE4SS builds may not expose the journal. Only optional keys allow unknown (2).
        for(int i=16;i<packet.Length;i++)if(packet[i]>(i<namedStart?1:2))return false;
        return true;
    }
    public void Dispose() {
        session=null;Indices=null;
#if !QUEENS_NATIVE
        try {File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
#endif
    }
#if QUEENS_NATIVE
    public LootSample Snapshot(ReadOnlySpan<byte> flags,int tick) {
        if(session==null || flags.Length!=Indices.Count)return null;
        var bytes=new byte[16+flags.Length];
        session.CopyTo(bytes,0);
        flags.CopyTo(bytes.AsSpan(16));
        return Valid(bytes)?new LootSample(bytes,tick):null;
    }
#endif
}
}
