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
                if(!p.Menu)playing=true;
                if (playing && p.Yaw==90 && Math.Abs(p.Point.Z-3)<.01 && p.Menu) {
                    Thread.Sleep(750);
                    if(r.Read()!=null) return 2;
                    Console.WriteLine("Timeout cleared");return 0;
                }
            }
            Thread.Sleep(50);
        }
        return 1;
    }
}
