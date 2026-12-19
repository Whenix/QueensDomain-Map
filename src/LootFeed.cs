using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace QueensMap {
sealed class LootPreferences {
    readonly string path;
    public bool Confirmed,Enabled,Chests=true;
    public ItemGroup Items;
    public LootPreferences(string directory) {
        path=Path.Combine(directory,"loot.settings");
        try {
            if(!File.Exists(path))return;
            var lines=File.ReadAllLines(path);
            if(lines.Length!=4 || lines[0]!="confirmed-v1" || !bool.TryParse(lines[1],out bool enabled) ||
                !bool.TryParse(lines[2],out bool chests) || !byte.TryParse(lines[3],out byte items) || items>127)return;
            Confirmed=true;Enabled=enabled;Chests=chests;Items=(ItemGroup)items;
        } catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){}
    }
    public bool Save() {
        if(!Confirmed)return false;
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path,new[]{"confirmed-v1",Enabled.ToString(),Chests.ToString(),((int)Items).ToString()});
            return true;
        } catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){return false;}
    }
}

// A per-session allowlist lets Lua ignore all non-loot state. No player progress is written here.
sealed class LootFeed : IDisposable {
    readonly string path;
    readonly World world;
    public IReadOnlyDictionary<string,int> Indices {get;private set;}
    byte[] session;
    public const int MaxBytes=3072;
    public LootFeed(World world,string directory) {
        this.world=world;
        path=Path.Combine(directory,"loot-watch.bin");
    }
    public bool Enable() {
        var ids=world.Marks.Where(m=>m.IsLoot).SelectMany(m=>m.Contents==null?
            new[]{m}.AsEnumerable():m.Contents.Concat(new[]{m})).Where(m=>m.Id!=null).Select(m=>m.Id).Distinct().ToArray();
        if(ids.Length==0 || ids.Length+16>MaxBytes)return false;
        var nonce=Guid.NewGuid().ToByteArray();
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using(var output=new BinaryWriter(new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None))) {
                output.Write(nonce);
                // Id is the raw 16 bytes from the package in BitConverter order.
                foreach(var id in ids)foreach(var hex in id.Split('-'))output.Write(Convert.ToByte(hex,16));
            }
            var indices=new Dictionary<string,int>(ids.Length);
            for(int i=0;i<ids.Length;i++)indices.Add(ids[i],16+i);
            Indices=indices;session=nonce;
            return true;
        } catch(Exception e) when(e is IOException || e is UnauthorizedAccessException){return false;}
    }
    public bool Valid(byte[] packet) {
        if(session==null || packet==null || packet.Length!=16+Indices.Count)return false;
        for(int i=0;i<16;i++)if(session[i]!=packet[i])return false;
        for(int i=16;i<packet.Length;i++)if(packet[i]>1)return false;
        return true;
    }
    public void Dispose() {
        session=null;Indices=null;
        try {File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
}
