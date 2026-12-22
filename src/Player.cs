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
using System.Numerics;
using System.Runtime.InteropServices;

namespace QueensMap {
using V=Vector3;
class Pose {
    public V Point;
    public float Yaw;
    public byte Flags;
    // Legacy clients omit the extension and leave slot null.
    public const int UnknownSlot=-1, NoActiveSave=-2;
    public (uint generation,int? slot) Save;
    public LootSample Loot;
    public bool Menu=>(Flags&1)!=0;
    public bool Dekanima=>(Flags&8)!=0;
    public int Tick=Environment.TickCount;
    public Pose(float x,float y,float z,float angle) {Point=World.Project(x,y,z); Yaw=angle;}
    public bool Valid => World.Valid(Point) && Math.Abs(Yaw)<100000;
}

#if !QUEENS_NATIVE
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
    sealed class Session {
        public readonly int Pid;
        public volatile Pose Latest;
        public Session(int pid){Pid=pid;}
    }
    volatile Session session=new Session(0);
    public int GamePid {
        get=>session.Pid;
        set {if(value!=session.Pid)session=new Session(value);}
    }
    readonly string pipeName;
    public Receiver(string name="QueensMap_Position_v2"){pipeName=name;}
    public void Start() => new Thread(Serve){IsBackground=true, Name="QueensMap position"}.Start();
    public Pose Read() {
        var p=session.Latest;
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
                    var current=session;
                    if(!GetNamedPipeClientProcessId(pipe.SafePipeHandle,out uint pid) || pid==0 || pid!=current.Pid)continue;
                    // New clients close after a sample. Already running 1.0 clients keep writing on the same handle.
                    using(var reader=new BinaryReader(pipe,Encoding.UTF8,true))
                    while(current==session) {
                        var packet=reader.ReadBytes(17);
                        if(packet.Length!=17 || packet[16]>15)break;
                        var next=new Pose(BitConverter.ToSingle(packet,0),BitConverter.ToSingle(packet,4),
                            BitConverter.ToSingle(packet,8),BitConverter.ToSingle(packet,12)){Flags=packet[16]};
                        if(!next.Valid)break;
                        if((packet[16]&4)!=0) {
                            uint generation=reader.ReadUInt32();
                            int slot=reader.ReadInt32();
                            if(generation==0 || slot<Pose.NoActiveSave || slot>9999)break;
                            next.Save=(generation,slot);
                        }
                        if(next.Dekanima && (next.Save.slot==null || next.Save.slot==Pose.NoActiveSave))break;
                        if((packet[16]&2)!=0) {
                            int length=reader.ReadUInt16();
                            if(length<17 || length>LootFeed.MaxBytes)break;
                            var status=reader.ReadBytes(length);
                            if(status.Length!=length)break;
                            next.Loot=new LootSample(status,next.Tick);
                        } else {
                            var previous=current.Latest;
                            if(previous!=null && previous.Save==next.Save && previous.Loot!=null && previous.Loot.Fresh(next.Tick))
                                next.Loot=previous.Loot;
                        }
                        // Publish once, so the UI cannot combine a new position with another save's flags.
                        current.Latest=next;
                    }
                }
            } catch(IOException) {Thread.Sleep(100);}
              catch(UnauthorizedAccessException){Thread.Sleep(1000);}
        }
    }
}
#endif
}
