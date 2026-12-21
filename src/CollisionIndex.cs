using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace QueensMap {
using V=Vector3;

// The world keeps offsets, not a second copy of the game's collision geometry.
sealed class CollisionIndex {
    sealed class Mesh {
        public V Low,High;
        public Matrix4x4 Transform;
        public int Vertices,Triangles,Width;
        public long Offset;
        public Surface[] Materials;
    }
    readonly List<Mesh> meshes=new List<Mesh>();
    public readonly List<Matrix4x4> Halls=new List<Matrix4x4>();
    public readonly List<Matrix4x4> Altars=new List<Matrix4x4>();
    string path;
    public static bool Terrain(string name) {
        // Skip invisible boundaries, sound occlusion and sky shells.
        return !name.Contains("AudioOcclusion") && !name.Contains("ShadowBox") && !name.Contains("EnemyWall") &&
            !name.Contains("Sky") && !name.Contains("NavArea") && !name.Contains("BossCollision") &&
            !name.Contains("BatCollision") && !name.Contains("_EW") && !name.Contains("NoWalk");
    }
    public void Add(string file,long offset,int nv,int nt,int width,Surface[] materials,V low,V high,Matrix4x4 transform) {
        if(nv>250000 || nt>250000)return;
        path=file;
        meshes.Add(new Mesh{Low=low,High=high,Transform=transform,Offset=offset,
            Vertices=nv,Triangles=nt,Width=width,Materials=materials});
    }

    // D3D can take the populated prefix directly. The worker only reuses an inactive buffer.
    public sealed class Geometry {
        public Triangle[] Data=Array.Empty<Triangle>();
        public int Count;
        public readonly HashSet<Face> Passages=new HashSet<Face>();
    }
    // One reader per 3D view. Only its background worker accesses the scratch buffers.
    public sealed class Reader {
        byte[] data;
        V[] points;
        int[] cells=Array.Empty<int>();
        readonly List<(int index,int next)> links=new List<(int,int)>();
        readonly HashSet<int> covered=new HashSet<int>();
        readonly Queue<int> entrances=new Queue<int>();
        // Only one worker owns these arrays. The UI resets this after joining it.
        public volatile bool Cancelled;
        public const int Padding=12;
        public (Geometry faces,int radius) Read(CollisionIndex index,V center,int radius,float low,float high,int limit,Dekanima eventArea,Geometry reuse,bool automatic=false) {
            float r=radius+Padding;
            float minZ=low-Padding,maxZ=high+Padding;
            // Keep the roof probe and its movement margin. Floors higher than
            // that cannot contribute to the automatic section.
            float ceiling=automatic?center.Z+Terrain3D.RoofReach+Padding:float.PositiveInfinity;
            bool Outside(V lo,V hi) {
                if(hi.Z<minZ || lo.Z>ceiling)return true;
                float x=center.X<lo.X?lo.X-center.X:center.X>hi.X?center.X-hi.X:0;
                float y=center.Y<lo.Y?lo.Y-center.Y:center.Y>hi.Y?center.Y-hi.Y:0;
                return x*x+y*y>r*r;
            }
            var faces=reuse??new Geometry();
            faces.Count=0;
            faces.Passages.Clear();
            bool inside=false;
            bool Distant(V a,V b,V c)=>Outside(V.Min(a,V.Min(b,c)),V.Max(a,V.Max(b,c)));
            void Add(V a,V b,V c,Surface type) {
                if(!inside && Distant(a,b,c))return;
                var n=V.Cross(b-a,c-a);
                if(n.LengthSquared()<1e-9f)return;
                // Dense levels may exceed the mesh budget. Trim the far ring
                // from both previously read and incoming faces, in any file order.
                while(faces.Count>=limit) {
                    if(radius<=Overlay.Radius)throw new InvalidDataException();
                    radius=Math.Max(Overlay.Radius,(radius-1)/16*16);
                    r=radius+Padding;
                    inside=false;
                    int kept=0;
                    for(int i=0;i<faces.Count;i++) {
                        ref var t=ref faces.Data[i];
                        if(!Distant(t.A,t.B,t.C))faces.Data[kept++]=t;
                    }
                    faces.Count=kept;
                    if(Distant(a,b,c))return;
                }
                if(faces.Count==faces.Data.Length)
                    Array.Resize(ref faces.Data,Math.Min(limit,Math.Max(8192,faces.Count*2)));
                faces.Data[faces.Count++]=new Triangle{A=a,B=b,C=c,Normal=V.Normalize(n),Material=type};
            }
            if(eventArea!=null && eventArea.Intersects(center,r,r))
                foreach(var t in eventArea.Collision)Add(t.a,t.b,t.c,Surface.Stone);
            if(index.path==null)return (faces,radius);
            using(var file=new FileStream(index.path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                foreach(var m in index.meshes) {
                    if(Cancelled)break;
                    if(Outside(m.Low,m.High) || m.Low.Z>maxZ)continue;
                    float dx=Math.Max(center.X-m.Low.X,m.High.X-center.X);
                    float dy=Math.Max(center.Y-m.Low.Y,m.High.Y-center.Y);
                    inside=m.Low.Z>=minZ && m.High.Z<=ceiling && dx*dx+dy*dy<=r*r;
                    int vertices=m.Vertices,step=m.Width;
                    int end=12*vertices+3*step*m.Triangles,length=end+2*m.Triangles;
                    if(m.Offset<0 || m.Offset>file.Length-length)throw new InvalidDataException();
                    if(data==null || data.Length<length)data=new byte[length];
                    if(points==null || points.Length<vertices)points=new V[vertices];
                    file.Position=m.Offset;
                    for(int n=0;n<length;) {
                        int read=file.Read(data,n,length-n);
                        if(read==0)throw new EndOfStreamException();
                        n+=read;
                    }
                    var transform=m.Transform;
                    bool rotate=transform.M11!=1 || transform.M12!=0;
                    var shift=transform.Translation;
                    for(int i=0;i<vertices;i++) {
                        int p=i*12;
                        V v=World.Project(GamePak.F(data,p),GamePak.F(data,p+4),GamePak.F(data,p+8));
                        if(!(v.LengthSquared()<16000000))throw new InvalidDataException();
                        points[i]=rotate?V.Transform(v,transform):v+shift;
                    }
                    int At(int p)=>step==2?BitConverter.ToUInt16(data,p):GamePak.I(data,p);
                    for(int i=0,p=12*vertices;i<m.Triangles;i++,p+=3*step) {
                        if((i&4095)==0 && Cancelled)break;
                        int k=BitConverter.ToUInt16(data,end+2*i);
                        if(m.Materials!=null && (k>=m.Materials.Length || m.Materials[k]==Surface.Water))continue;
                        int a=At(p),b=At(p+step),c=At(p+2*step);
                        if((uint)a>=vertices || (uint)b>=vertices || (uint)c>=vertices)continue;
                        Add(points[a],points[b],points[c],m.Materials==null?Surface.Stone:m.Materials[k]);
                    }
                }
            }
            return (faces,radius);
        }

        // A foreground wall can hide an open courtyard at a low camera angle.
        // Check for an actual ceiling over the road, independent of the camera.
        public void FindPassages(World world,Geometry mesh,V center,int radius) {
            if(Cancelled || mesh.Count==0)return;
            const float clearance=1.65f,ceiling=20; // The vault at the camp entrance rises to 18.3 m.
            const float reach=Floors.Headroom+Padding;
            var ground=world.Ground;
            covered.Clear();
            // Bin nearby road centres into two-metre cells once per mesh. The world's
            // ten-metre tiles include every storey and are costly to rescan for each triangle.
            int r=radius+Padding,size=r+1;
            int X(float x)=>(int)((x-center.X+r)*.5f);
            int Y(float y)=>(int)((y-center.Y+r)*.5f);
            if(cells.Length<size*size)cells=new int[size*size];
            else Array.Clear(cells,0,size*size);
            links.Clear();
            foreach(int k in world.Near(center.X,center.Y,r,r)) {
                var p=ground[k].Center;
                if(Math.Abs(p.Z-center.Z)>reach || Math.Abs(p.X-center.X)>r || Math.Abs(p.Y-center.Y)>r)continue;
                int cell=Y(p.Y)*size+X(p.X);
                links.Add((k,cells[cell]));cells[cell]=links.Count;
            }
            for(int i=0;i<mesh.Count;i++) {
                if(Cancelled)return;
                ref var t=ref mesh.Data[i];
                if(t.Normal.Z>-.2f)continue;
                var lo=V.Min(t.A,V.Min(t.B,t.C));var hi=V.Max(t.A,V.Max(t.B,t.C));
                if(hi.Z<center.Z-reach+clearance || lo.Z>center.Z+reach+ceiling)continue;
                int x0=Math.Max(0,X(lo.X)),x1=Math.Min(size-1,X(hi.X));
                int y0=Math.Max(0,Y(lo.Y)),y1=Math.Min(size-1,Y(hi.Y));
                for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)
                for(int n=cells[y*size+x];n!=0;) {
                    var (k,next)=links[n-1];n=next;
                    var p=ground[k].Center;
                    if(p.X<lo.X || p.X>hi.X || p.Y<lo.Y || p.Y>hi.Y || p.Z+clearance>hi.Z || p.Z+ceiling<lo.Z)continue;
                    float gap=WaterMap.Height(p,t.A,t.B,t.C)-p.Z;
                    if(gap>=clearance && gap<=ceiling)covered.Add(k);
                }
            }

            // An isolated ring of platforms can have a hole in its roof.
            // Start at approaches with two adjoining open faces, then follow the covered road.
            bool Entrance(Face face) {
                foreach(var edge in face.Next)if(!covered.Contains(edge.index))
                    foreach(var next in ground[edge.index].Next)if(!covered.Contains(next.index))return true;
                return false;
            }
            void Add(int k) {
                if(mesh.Passages.Add(ground[k]))entrances.Enqueue(k);
            }
            foreach(int k in covered)if(Entrance(ground[k]))Add(k);
            while(entrances.Count>0)
                foreach(var edge in ground[entrances.Dequeue()].Next)
                    if(covered.Contains(edge.index))Add(edge.index);
        }
    }
    public struct Triangle {
        public V A,B,C,Normal;
        public Surface Material;
    }
}
}
