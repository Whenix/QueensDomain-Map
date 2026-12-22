using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace QueensMap {
using V=Vector3;

enum SaveIssue { None, Ambiguous, Unavailable, Unsupported }
readonly struct SaveScan {
    public readonly Progress Next;
    public readonly string Legacy;
    public readonly SaveIssue Issue;
    public SaveScan(Progress next,string legacy){Next=next;Legacy=legacy;Issue=SaveIssue.None;}
    public SaveScan(SaveIssue issue){Next=null;Legacy=null;Issue=issue;}
}

// A scan returns a complete disk snapshot. It never updates the displayed state on its worker thread.
sealed class Progress {
    const float MatchRadius=12;
    static readonly Regex FileName=new Regex(@"^World([0-9]+)(?:_Suspend_[0-9]+)?\.sav$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex BackupName=new Regex(@"^World[0-9]+(?:_Suspend_[0-9]+)?_backup(?:_[0-9]+)?\.sav$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    public Pose Anchor;
    public string Slot,Filename;
    public DateTime Modified;
    public readonly HashSet<string> Unlocked=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    static IEnumerable<FileInfo> Files() {
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"QueensDomain\Saved\SaveGames");
        return Files(root);
    }
    internal static IEnumerable<FileInfo> Files(string root) {
        if(!Directory.Exists(root))return Enumerable.Empty<FileInfo>();
        return new DirectoryInfo(root).GetFiles("World*.sav",SearchOption.AllDirectories).OrderByDescending(f=>f.LastWriteTimeUtc);
    }
    public static string SlotOf(FileInfo file) {
        var match=FileName.Match(file.Name);
        if(!match.Success)throw new InvalidDataException();
        using(var hash=SHA256.Create()) {
            var profile=hash.ComputeHash(Encoding.UTF8.GetBytes(file.DirectoryName.ToUpperInvariant()));
            return BitConverter.ToString(profile,0,8).Replace("-","")+"-World"+match.Groups[1].Value;
        }
    }
    public static SaveScan Scan(V position,DateTime since,Progress current,Func<IEnumerable<FileInfo>> source=null,int? world=null) {
        try {
            var files=(source==null?Files():source()).ToList();
            Progress next=null;
            bool ambiguous=false;
            foreach(var file in files) {
                var name=FileName.Match(file.Name);
                if(!name.Success && BackupName.IsMatch(file.Name))continue;
                if(!name.Success || !int.TryParse(name.Groups[1].Value,out int number))return new SaveScan(SaveIssue.Unsupported);
                if(world.HasValue && number!=world.Value || file.LastWriteTimeUtc<since)continue;
                if(current!=null) {
                    if(SlotOf(file)!=current.Slot)continue;
                    if(file.FullName==current.Filename && file.LastWriteTimeUtc==current.Modified)return default;
                    next=Load(file);
                    break;
                }
                // An unreadable candidate is not evidence that the other slot is ours.
                var candidate=Load(file,position);
                if(candidate==null)continue;
                if(next!=null && next.Slot!=candidate.Slot)ambiguous=true;
                if(next==null || V.DistanceSquared(position,candidate.Anchor.Point)<V.DistanceSquared(position,next.Anchor.Point))
                    next=candidate;
            }
            if(ambiguous)return new SaveScan(SaveIssue.Ambiguous);
            if(next==null)return default;
            string profile=Path.GetDirectoryName(next.Filename);
            bool single=files.All(f=>string.Equals(f.DirectoryName,profile,StringComparison.OrdinalIgnoreCase));
            return new SaveScan(next,single?next.Slot.Split('-').Last():null);
        } catch(Exception e) when(e is InvalidDataException || e is ArgumentException || e is OverflowException) {
            return new SaveScan(SaveIssue.Unsupported);
        } catch(Exception e) when(e is IOException || e is UnauthorizedAccessException) {
            return new SaveScan(SaveIssue.Unavailable);
        }
    }
    public static Progress Match(V start,IEnumerable<FileInfo> files) => Scan(start,DateTime.MinValue,null,()=>files).Next;
    static int Find(string raw,string s,int from=0) {
        int n=raw.IndexOf(s+"\0",from,StringComparison.Ordinal);
        if(n<0)throw new InvalidDataException();return n;
    }
    static Pose ReadAnchor(byte[] b,string raw,int loc) {
        int vector=Find(raw,"Vector",Find(raw,"Translation",loc))+24,rot=Find(raw,"Quat",loc)+22;
        if(vector-loc>512 || rot>vector || vector>b.Length-12 || rot>b.Length-16)throw new InvalidDataException();
        float F(int p)=>GamePak.F(b,p);
        var anchor=new Pose(F(vector),F(vector+4),F(vector+8),(float)(Math.Atan2(F(rot+8),F(rot+12))*360/Math.PI));
        if(!anchor.Valid)throw new InvalidDataException();
        return anchor;
    }
    public static Progress Load(FileInfo file,V? near=null) {
        const int prefixSize=16384;
        byte[] b;var encoding=Encoding.GetEncoding(28591);
        var modified=file.LastWriteTimeUtc;
        using(var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var r=new BinaryReader(stream)) {
            long length=stream.Length;
            if(length>32<<20 || length<1024)throw new InvalidDataException();
            // Reject distant saves from the prefix only when the entire transform fits.
            if(near.HasValue && length>prefixSize) {
                var header=r.ReadBytes(prefixSize);
                if(header.Length!=prefixSize)throw new EndOfStreamException();
                string text=encoding.GetString(header);
                if(!text.StartsWith("GVAS",StringComparison.Ordinal))throw new InvalidDataException();
                int loc=text.IndexOf("SaveLocation\0",StringComparison.Ordinal);
                if(loc>=0 && loc+512+16<=header.Length &&
                   V.Distance(near.Value,ReadAnchor(header,text,loc).Point)>=MatchRadius) {
                    if(stream.Length!=length || File.GetLastWriteTimeUtc(file.FullName)!=modified)throw new IOException();
                    return null;
                }
                stream.Position=0;
            }
            b=r.ReadBytes((int)length);
            if(b.Length!=length || stream.Length!=length || File.GetLastWriteTimeUtc(file.FullName)!=modified)throw new EndOfStreamException();
        }
        string raw=encoding.GetString(b);
        if(!raw.StartsWith("GVAS",StringComparison.Ordinal))throw new InvalidDataException();
        var anchor=ReadAnchor(b,raw,Find(raw,"SaveLocation"));
        if(near.HasValue && V.Distance(near.Value,anchor.Point)>=MatchRadius)return null;
        var result=new Progress {Slot=SlotOf(file),Filename=file.FullName,Modified=modified,Anchor=anchor};
        result.ReadActorStates(b,raw);
        result.ReadNpcFlags(b,raw,"NPCsInJournal");
        result.ReadNpcFlags(b,raw,"NamedSaveData");
        foreach(string field in new[]{"UnlockedTeleporters","SavePointsVisited"}){
            int tag=raw.IndexOf(field+"\0",StringComparison.Ordinal); if(tag<0)continue;
            int type=Find(raw,"ObjectProperty",tag);
            if(type-tag>96)throw new InvalidDataException();
            int p=type+16;
            int entries=GamePak.I(b,p);p+=4;
            if(entries<0 || entries>1000)throw new InvalidDataException();
            for(int i=0;i<entries;i++)result.Unlocked.Add(GamePak.Str(b,ref p).Split('.').Last());
        }
        // The game can replace the path while we hold the old file open.
        if(File.GetLastWriteTimeUtc(file.FullName)!=result.Modified)throw new IOException();
        return result;
    }
    void ReadNpcFlags(byte[] b,string raw,string field) {
        bool journal=field=="NPCsInJournal";
        int tag=raw.IndexOf(field+"\0",StringComparison.Ordinal);
        if(tag<0)return;
        int p=tag+field.Length+1;
        try {
            if(GamePak.Str(b,ref p)!=(journal?"SetProperty":"MapProperty"))return;
            int size=GamePak.I(b,p);p+=8;
            if(GamePak.Str(b,ref p)!=(journal?"ObjectProperty":"NameProperty") ||
               (!journal && GamePak.Str(b,ref p)!="IntProperty") ||
               p>=b.Length || b[p++]!=0 || size<8 || size>b.Length-p)return;
            int end=p+size,count=GamePak.I(b,p+4);
            if(GamePak.I(b,p)!=0 || count<0 || count>10000)return;
            p+=8;
            var flags=new List<string>();
            for(int i=0;i<count;i++) {
                string key=GamePak.Str(b,ref p,end);
                if(journal)flags.Add("@"+key.Substring(key.LastIndexOf('.')+1));
                else {
                    if(p>end-4)return;
                    if(GamePak.I(b,p)>0)flags.Add("+"+key);
                    p+=4;
                }
            }
            if(p==end)Unlocked.UnionWith(flags);
        } catch(InvalidDataException) {
            // Unrecognized optional NPC data must not invalidate the save or its trail.
        }
    }
    void ReadActorStates(byte[] b,string raw) {
        // UE4 MapProperty<FGuid,int32>. Check the serialized types and payload length
        // before treating any bytes as an empty or complete collection.
        int p=Find(raw,"SavableActorStates")+19;
        if(GamePak.Str(b,ref p)!="MapProperty")throw new InvalidDataException();
        int size=GamePak.I(b,p);p+=8;
        if(GamePak.Str(b,ref p)!="StructProperty" || GamePak.Str(b,ref p)!="IntProperty" ||
           p>=b.Length || b[p++]!=0 || size<8 || size>b.Length-p)throw new InvalidDataException();
        int removed=GamePak.I(b,p),count=GamePak.I(b,p+4);p+=8;
        if(removed!=0 || count<0 || 8+20L*count!=size)throw new InvalidDataException();
        for(int i=0;i<count;i++,p+=20)
            if(GamePak.I(b,p+16)!=0)Unlocked.Add(BitConverter.ToString(b,p,16));
    }
}
}
