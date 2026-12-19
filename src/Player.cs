using System;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Threading;
using System.Text;
using System.Text.RegularExpressions;
using System.Linq;
using System.Security.Principal;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace QueensMap {
using V=Vector3;
class Pose {
    public V Point;
    public float Yaw;
    public byte Flags;
    public bool Menu=>(Flags&1)!=0;
    public int Tick=Environment.TickCount;
    public Pose(float x,float y,float z,float angle) {Point=World.Project(x,y,z); Yaw=angle;}
    public bool Valid => World.Valid(Point) && Math.Abs(Yaw)<100000;
}

class Game {
    public const string ProcessName="QueensDomain-Win64-Shipping";
    public Process Process;
    public IntPtr Window;
    public static string FindPak(string custom) {
        const string pak=@"Content\Paks\QueensDomain-WindowsNoEditor.pak";
        if(custom!=null && File.Exists(custom) && Path.GetFileName(custom)==Path.GetFileName(pak))return custom;
        var p=System.Diagnostics.Process.GetProcessesByName(ProcessName).FirstOrDefault();
        if(p!=null) {
            try {
                string file=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(p.MainModule.FileName),@"..\..",pak));
                if(File.Exists(file))return file;
            } catch(System.ComponentModel.Win32Exception){} catch(InvalidOperationException){} finally{p.Dispose();}
        }
        for(var d=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);d!=null;d=d.Parent) {
            string file=Path.Combine(d.FullName,pak);
            if (File.Exists(file))return file;
        }
        string steam=Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath",null) as string;
        if(steam!=null) {
            var libraries=Path.Combine(steam,"steamapps","libraryfolders.vdf");
            if(File.Exists(libraries)) foreach(Match m in Regex.Matches(File.ReadAllText(libraries),"\"path\"\\s+\"([^\"]+)\"")) {
                string file=Path.Combine(m.Groups[1].Value.Replace(@"\\",@"\"),@"steamapps\common\QueensDomain\QueensDomain",pak);
                if(File.Exists(file))return file;
            }
        }
        return null;
    }
    public void Refresh() {
        if(Process!=null && Process.HasExited) {Process.Dispose();Process=null; Window=IntPtr.Zero;}
        if(Process==null) Process=System.Diagnostics.Process.GetProcessesByName(ProcessName).FirstOrDefault();
        if(Process!=null){Process.Refresh();Window=Process.MainWindowHandle;}
    }
}
class Receiver {
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe,out uint pid);
    public volatile int GamePid;
    readonly string pipeName;
    public Receiver(string name="QueensMap_Position_v2"){pipeName=name;}
    volatile Pose latest;
    public void Start() => new Thread(Serve){IsBackground=true, Name="QueensMap position"}.Start();
    public Pose Read() {
        var p=latest;
        return p!=null && unchecked((uint)(Environment.TickCount-p.Tick))<550 && p.Valid?p:null;
    }
    void Serve() {
        var access=new PipeSecurity();
        access.SetAccessRuleProtection(true,false);
        access.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
        while(true) {
            try {
                using(var pipe=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                      PipeOptions.None,4096,4096,access)) {
                    pipe.WaitForConnection();
                    if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out uint pid) || pid==0 || pid!=GamePid)continue;
                    // New clients close after a sample. Already running 1.0 clients keep writing on the same handle.
                    var packet=new byte[17];
                    int used=0;
                    while(GamePid==pid) {
                        int n=pipe.Read(packet,used,packet.Length-used);
                        if(n==0)break;
                        used+=n;
                        if(used!=packet.Length)continue;
                        var next=new Pose(BitConverter.ToSingle(packet,0),BitConverter.ToSingle(packet,4),
                            BitConverter.ToSingle(packet,8),BitConverter.ToSingle(packet,12)){Flags=packet[16]};
                        if(next.Valid && next.Flags<=1)latest=next;
                        used=0;
                    }
                }
            } catch(IOException) {Thread.Sleep(100);}
              catch(UnauthorizedAccessException){Thread.Sleep(1000);}
        }
    }
}

class Progress {
    public Pose Anchor;
    public string Slot, Filename;
    public DateTime Modified;
    public readonly HashSet<string> Unlocked=new HashSet<string>();
    public static IEnumerable<FileInfo> Files() {
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"QueensDomain\Saved\SaveGames");
        if(!Directory.Exists(root))return Enumerable.Empty<FileInfo>();
        return new DirectoryInfo(root).GetFiles("World*.sav",SearchOption.AllDirectories)
          .Where(x=>Regex.IsMatch(x.Name,@"^World\d+(_Suspend_\d+)?\.sav$")).OrderByDescending(f=>f.LastWriteTimeUtc);
    }
    public static string SlotOf(FileInfo file) {
        string world=Regex.Match(file.Name,@"^World\d+").Value;
        using(var hash=SHA256.Create()) {
            var profile=hash.ComputeHash(Encoding.UTF8.GetBytes(file.DirectoryName.ToUpperInvariant()));
            return BitConverter.ToString(profile,0,8).Replace("-","")+"-"+world;
        }
    }
    public static Progress Match(V start,IEnumerable<FileInfo> files=null) {
        Progress best=null;float distance=12;
        foreach(var file in files??Files()) {
            try {
                var candidate=Load(file);float d=V.Distance(start,candidate.Anchor.Point);
                if(d<12 && best!=null && best.Slot!=candidate.Slot)return null;
                if(d<distance){best=candidate;distance=d;}
            } catch(Exception e) when(e is InvalidDataException || e is IOException || e is ArgumentException || e is UnauthorizedAccessException) {}
        }
        return best;
    }
    public static Progress Load(FileInfo file) {
        byte[] b;
        using(var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var r=new BinaryReader(stream)) {
            if(stream.Length>32<<20 || stream.Length<1024)throw new InvalidDataException();
            b=r.ReadBytes((int)stream.Length);
        }
        string raw=Encoding.GetEncoding(28591).GetString(b);
        if(!raw.StartsWith("GVAS",StringComparison.Ordinal))throw new InvalidDataException();
        int Find(string s,int from=0) {
            int n=raw.IndexOf(s+"\0",from,StringComparison.Ordinal);
            if(n<0)throw new InvalidDataException(); return n;
        }
        int loc=Find("SaveLocation"), vector=Find("Vector",Find("Translation",loc))+24,rot=Find("Quat",loc)+22;
        if(vector-loc>512 || rot>vector)throw new InvalidDataException();
        float F(int p)=>GamePak.F(b,p);
        var result=new Progress { Slot=SlotOf(file), Filename=file.FullName,Modified=file.LastWriteTimeUtc,
            Anchor=new Pose(F(vector),F(vector+4),F(vector+8),(float)(Math.Atan2(F(rot+8),F(rot+12))*360/Math.PI)) };
        if(!result.Anchor.Valid)throw new InvalidDataException();
        int a=Find("SavableActorStates")+83;
        int count=GamePak.I(b,a);
        if(count<0 || count>(b.Length-a-4)/20)throw new InvalidDataException();
        for(int i=0,p=a+4;i<count;i++,p+=20)
            if(GamePak.I(b,p+16)!=0)result.Unlocked.Add(BitConverter.ToString(b,p,16));
        foreach(string field in new[]{"UnlockedTeleporters","SavePointsVisited"}){
            int tag=raw.IndexOf(field+"\0",StringComparison.Ordinal); if(tag<0)continue;
            int p=Find("ObjectProperty",tag)+16;
            int entries=GamePak.I(b,p);p+=4;
            if(entries<0 || entries>1000)throw new InvalidDataException();
            for(int i=0;i<entries;i++)result.Unlocked.Add(GamePak.Str(b,ref p).Split('.').Last());
        }
        return result;
    }
    public void Apply(World world) {
        foreach(var m in world.Marks) {
            m.Seen=m.Id!=null && Unlocked.Contains(m.Id);
            if(m.Contents!=null)foreach(var item in m.Contents)item.Seen=Unlocked.Contains(item.Id);
        }
    }
}

// Trails and pins are stored only in the user's local profile.
class Trail {
    const int MaxSamples=60000;
    public const int LifetimeMs=10000;
    readonly string directory;
    string Preference=>Path.Combine(directory,"keep-trail.enabled");
    public bool Keep {get;private set;}
    public readonly List<(V point,int tick)> Recent=new List<(V,int)>();
    public List<V> Samples {get;private set;}=new List<V>();
    public List<Landmark> Pins {get;private set;}=new List<Landmark>();
    public string Slot {get;private set;}
    public Trail(string directory=null,bool? keep=null) {
        this.directory=directory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"QueensMap");
        Keep=keep??File.Exists(Preference);
    }
    string FilePath => Path.Combine(directory,Slot+".track");
    bool gap=true,dirty;
    public bool SetKeep(bool value) {
        if(Keep==value)return true;
        Keep=value;gap=true;
        try {
            if(Keep){Directory.CreateDirectory(directory);File.WriteAllText(Preference,"");}
            else File.Delete(Preference);
            return true;
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    public void Break() => gap=true;
    public bool Expire(int now) {
        int count=0;
        while(count<Recent.Count && unchecked((uint)(now-Recent[count].tick))>=LifetimeMs)count++;
        if(count>0)Recent.RemoveRange(0,count);
        return !Keep && (count>0 || (Recent.Count>1 && Alpha(now,Recent[0].tick)<255));
    }
    public static int Alpha(int now,int tick) {
        uint age=unchecked((uint)(now-tick));
        return age>=LifetimeMs?0:Math.Min(255,(LifetimeMs-(int)age)*255/3000);
    }
    public void Add(V pos)=>Add(pos,Environment.TickCount);
    public void Add(V pos,int now) {
        // Recent points are memory-only. The persistent track never receives them retroactively.
        float d=Recent.Count==0?0:V.Distance(Recent[Recent.Count-1].point,pos);
        if(!gap && Recent.Count>0 && d<.85f)return;
        if(Recent.Count>0 && (gap || d>10))Recent.Add((V.Zero,now));
        Recent.Add((pos,now));
        bool split=gap || d>10;
        gap=false;
        if(!Keep)return;
        if(Samples.Count>0) {
            float distance=V.Distance(Samples[Samples.Count-1],pos);
            if(!split && distance<.85f)return;
            if(split || distance>10)Samples.Add(V.Zero);
        }
        Samples.Add(pos);dirty=true;
        if(Samples.Count>MaxSamples)Samples.RemoveRange(0,5000);
    }
    public void Pin(V pos) {
        var near=Pins.FirstOrDefault(x=>V.Distance(x.Point,pos)<3);
        if(near!=null)Pins.Remove(near);
        else if(Pins.Count<512)Pins.Add(new Landmark {Point=pos,Kind=Kind.Pin,Name="我的标记"});
        dirty=true;Save();
    }
    public bool Load(string slot,string legacy=null) {
        if(slot==Slot)return true;
        if(!Save())return false;
        var incoming=new Trail(directory){Slot=slot};
        string path=incoming.FilePath;
        if(!File.Exists(path) && legacy!=null)path=Path.Combine(directory,legacy+".track");
        try {
            if(File.Exists(path))using(var r=new BinaryReader(File.OpenRead(path))) {
                // Older releases could write two full histories into a single file.
                if(r.BaseStream.Length>4*1024*1024 || r.BaseStream.Length%13!=0)return false;
                while(r.BaseStream.Position<r.BaseStream.Length) {
                    bool pin=r.ReadBoolean();
                    V v=new V(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                    if(!World.Valid(v) && v!=V.Zero)continue;
                    if(pin)incoming.Pins.Add(new Landmark {Point=v,Kind=Kind.Pin,Name="我的标记"});else incoming.Samples.Add(v);
                }
            }
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
        Adopt(incoming);Recent.Clear();return true;
    }
    void Adopt(Trail incoming) {
        Slot=incoming.Slot;Pins=incoming.Pins;Samples=incoming.Samples;
        if(Samples.Count>MaxSamples)Samples.RemoveRange(0,Samples.Count-MaxSamples);
        dirty=false;gap=true;
    }
    public bool Bind(string slot,string legacy=null) {
        if(Slot==slot)return Save();
        if(Slot==null || !Slot.StartsWith("Pending-"))return Load(slot,legacy);
        var merged=new Trail(directory);
        if(!Save() || !merged.Load(slot,legacy))return false;
        if(merged.Samples.Count>0 && Samples.Count>0)merged.Samples.Add(V.Zero);
        merged.Samples.AddRange(Samples);
        foreach(var pin in Pins)if(!merged.Pins.Any(m=>V.DistanceSquared(m.Point,pin.Point)<9))merged.Pins.Add(pin);
        merged.dirty=true;
        if(!merged.Save())return false;
        string pending=FilePath;
        Adopt(merged);
        try { File.Delete(pending); }catch(IOException){}catch(UnauthorizedAccessException){}
        return true;
    }
    public bool Save() {
        if(!dirty || Slot==null)return true;
        if(Samples.Count>MaxSamples)Samples.RemoveRange(0,Samples.Count-MaxSamples);
        try {
            Directory.CreateDirectory(directory);
            using(var w=new BinaryWriter(File.Create(FilePath+".tmp"))) {
                void Write(bool pin,V v){w.Write(pin);w.Write(v.X);w.Write(v.Y);w.Write(v.Z);}
                foreach(var v in Samples)Write(false,v);
                foreach(var m in Pins)Write(true,m.Point);
            }
            if(File.Exists(FilePath)) File.Replace(FilePath+".tmp",FilePath,null);
            else File.Move(FilePath+".tmp",FilePath);
            dirty=false;return true;
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
}
}
