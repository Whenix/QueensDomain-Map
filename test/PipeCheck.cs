using System;
using System.Threading;
using QueensMap;
class PipeCheck {
    static int Main(string[] args) {
        var r=new Receiver(args[0]){GamePid=int.Parse(args[1])};r.Start();
        bool playing=false;
        for(int i=0;i<180;i++) {
            var p=r.Read();
            if(p!=null) {
                if(!playing && !p.Menu) {
                    playing=true;
                    r.GamePid=0;
                    if(r.Read()!=null)return 4;
                    r.GamePid=int.Parse(args[1]);
                    if(r.Read()!=null)return 5;
                }
                if (playing && p.Yaw==90 && Math.Abs(p.Point.Z-3)<.01 && p.Menu) {
                    var loot=r.Loot;
                    if(loot==null || loot.Length!=18 || loot[0]!=65 || loot[16]!=1 || loot[17]!=0)return 3;
                    Thread.Sleep(750);
                    if(r.Read()!=null) return 2;
                    r.GamePid=0;
                    if(r.Loot!=null)return 6;
                    Console.WriteLine("Timeout cleared");return 0;
                }
            }
            Thread.Sleep(50);
        }
        return 1;
    }
}
