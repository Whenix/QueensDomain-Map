using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace QueensMap {
using V=Vector3;

sealed class TrailData {
    const int MaxMeters=2000,MaxRecords=10000;
    public readonly List<V> Samples=new List<V>();
    public readonly List<Landmark> Pins=new List<Landmark>();
    public void AddPin(V point)=>Pins.Add(new Landmark {Point=point,Kind=Kind.Pin,Name="我的标记"});
    int measured;
    double meters;
    static double Segment(V a,V b)=>a==V.Zero || b==V.Zero?0:V.Distance(a,b);
    public bool Trim() {
        // Samples are append-only between trims. Count each new segment once, including after a merge.
        for(int i=Math.Max(1,measured);i<Samples.Count;i++)meters+=Segment(Samples[i-1],Samples[i]);
        int drop=0;
        // Teleport breaks and isolated points cost no distance, so also bound the record count.
        while(drop+1<Samples.Count && (meters>MaxMeters || Samples.Count-drop>MaxRecords)) {
            meters-=Segment(Samples[drop],Samples[drop+1]);
            drop++;
        }
        if(drop>0) {
            // A segment ending right before a break can leave an isolated endpoint at the front.
            while(drop+1<Samples.Count && (Samples[drop]==V.Zero || Samples[drop+1]==V.Zero))drop++;
            Samples.RemoveRange(0,drop);
        }
        measured=Samples.Count;
        return drop>0;
    }
}

#if !QUEENS_NATIVE
// Only this class knows the on-disk representation. Each record is a tag and three floats.
sealed class TrailStore {
    public readonly string DirectoryPath;
    string Preference=>Path.Combine(DirectoryPath,"keep-trail.enabled");
    string FilePath(string slot)=>Path.Combine(DirectoryPath,slot+".track");
    public TrailStore(string directory) {
        DirectoryPath=directory??throw new ArgumentNullException(nameof(directory));
    }
    public bool Keep=>File.Exists(Preference);
    public bool SetKeep(bool keep) {
        try {
            if(keep){Directory.CreateDirectory(DirectoryPath);File.WriteAllText(Preference,"");}
            else File.Delete(Preference);
            return true;
        } catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    public TrailData Read(string slot,string legacy=null) {
        var data=new TrailData();
        try {
            using(var r=new BinaryReader(File.OpenRead(FilePath(slot)))) {
                long length=r.BaseStream.Length;
                if(length>4*1024*1024 || length%13!=0)return null;
                for(long remaining=length;remaining>0;remaining-=13) {
                    byte tag=r.ReadByte();
                    V v=new V(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                    if(tag>1 || (!World.Valid(v) && v!=V.Zero))return null;
                    if(tag==1)data.AddPin(v);else data.Samples.Add(v);
                }
            }
            return data;
        } catch(FileNotFoundException){return legacy==null?data:Read(legacy);}
          catch(DirectoryNotFoundException){return data;}
          catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}
    }
    public bool Write(string slot,TrailData data) {
        string path=FilePath(slot),temp=path+".tmp";
        try {
            Directory.CreateDirectory(DirectoryPath);
            using(var writer=new BinaryWriter(File.Create(temp))) {
                void Write(bool pin,V v){writer.Write(pin);writer.Write(v.X);writer.Write(v.Y);writer.Write(v.Z);}
                foreach(var v in data.Samples)Write(false,v);
                foreach(var m in data.Pins)Write(true,m.Point);
            }
            if(File.Exists(path))File.Replace(temp,path,null);
            else File.Move(temp,path);
            return true;
        } catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    public void RemovePending(string slot) {
        if(!slot.StartsWith("Pending-",StringComparison.Ordinal))return;
        try {File.Delete(FilePath(slot));}catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
#endif
}
