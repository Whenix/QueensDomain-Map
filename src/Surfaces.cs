using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Numerics;
using System.Collections.Generic;
using static QueensMap.World;

namespace QueensMap {
using V=Vector3;
enum Surface : byte { Unknown, Stone, Tile, Earth, Sand, Timber, Metal, Carpet, Water, DeepWater }

sealed partial class WorldLoader {
    // Broad metal tops (pipes, jump platforms) may have collision but no navigation polygon.
    // Keep these out of the routing graph and index them by centre for the detailed views.
    public readonly Dictionary<(int,int),List<Face>> Metal=new Dictionary<(int,int),List<Face>>();
    public const int MetalCell=10;
    public readonly WaterMap Water=new WaterMap();
    readonly HashSet<string> eventMeshes=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,V> terrainOffsets=new Dictionary<string,V>(StringComparer.OrdinalIgnoreCase);
    public readonly CollisionIndex Collision=new CollisionIndex();
    const string AltarMesh=Content+"RuinsLevel/Models/Teleporter_Preview_SM.uexp";
    public readonly List<(V a,V b,V c)> DekanimaCollision=new List<(V,V,V)>();

    // Match the centre of each walkable polygon to the surface directly beneath it.
    void ReadSurfaces(IGameAssets pak,Dictionary<string,V> placements,byte[] collision) {
        var cache=new Dictionary<string,Surface>();
        V waterOffset=V.Zero;
        bool placed=false,ocean=false,forest=false;
        var cells=new Dictionary<(int,int),List<int>>();
        var gap=Enumerable.Repeat(.68f,Ground.Count).ToArray();
        int Cell(float v)=>(int)Math.Floor(v/2.5f);
        for(int i=0;i<Ground.Count;i++) {
            V v=Ground[i].Center;
            var cell=(Cell(v.X),Cell(v.Y));
            if(!cells.TryGetValue(cell,out var list))cells[cell]=list=new List<int>();
            list.Add(i);
        }
        void Match(V a,V b,V c,Surface material){
            V u=b-a,v=c-a,n=V.Cross(u,v);
            if(Math.Abs(n.Z)<.0001f || n.Z*n.Z<.25f*n.LengthSquared())return;
            // Water is a separate layer. Never bake its colour into the floor or adjacent vertices.
            if(material==Surface.Water) {
                if(placed && n.Z>0 && n.Z*n.Z>=.95f*n.LengthSquared())
                    Water.Add(a+waterOffset,b+waterOffset,c+waterOffset,ocean,forest);
                return;
            }
            int left=Cell(Math.Min(a.X,Math.Min(b.X,c.X))),right=Cell(Math.Max(a.X,Math.Max(b.X,c.X)));
            int top=Cell(Math.Min(a.Y,Math.Min(b.Y,c.Y))),bottom=Cell(Math.Max(a.Y,Math.Max(b.Y,c.Y)));
            if(right-left>80 || bottom-top>80)return;
            if(material==Surface.Metal && n.Z>=.12f && n.Z*n.Z>=.45f*n.LengthSquared() &&
               right-left<=4 && bottom-top<=4) {
                var center=(a+b+c)/3;
                var cell=((int)Math.Floor(center.X/MetalCell),(int)Math.Floor(center.Y/MetalCell));
                if(!Metal.TryGetValue(cell,out var faces))Metal[cell]=faces=new List<Face>();
                faces.Add(new Face{Center=center,Corners=new[]{a,b,c},Material=material});
            }
            for(int x=left;x<=right;x++)for(int y=top;y<=bottom;y++) {
                if(!cells.TryGetValue((x,y),out var list))continue;
                foreach(int index in list) {
                    var f=Ground[index];V p=f.Center-a;
                    float s=(p.X*v.Y-p.Y*v.X)/n.Z,t=(u.X*p.Y-u.Y*p.X)/n.Z;
                    if(s<-.0001f || t<-.0001f || s+t>1.0001f)continue;
                    float dz=Math.Abs(p.Z-s*u.Z-t*v.Z);
                    if(dz>=gap[index])continue;
                    gap[index]=dz;f.Material=material;
                }
            }
        }
        V[] vertices=null;
        foreach(var file in pak.Paths) {
            if(!file.EndsWith(".uexp",StringComparison.Ordinal) ||
               !(file.StartsWith(Content+"RuinsLevel/",StringComparison.Ordinal) || file.StartsWith(Content+"OtherWorld/",StringComparison.Ordinal)))continue;
            string id=Path.GetFileNameWithoutExtension(file);
            placed=placements.TryGetValue(id,out waterOffset);
            int length=pak.Length(file);
            bool streamed=eventMeshes.Contains(id);
            if(length<28 || (!placed && !streamed && length<22000))continue;
            ocean=id=="RuinsLevel_00_Part_00_water";
            forest=id=="SZ_Part_S1_00_Water_01_SM" || id=="SZ_Part_S1_00_Water_02river_SM";
            string header=Path.ChangeExtension(file,"uasset");
            if(!pak.Has(header) || file.Contains("/Intro/") || file.Contains("PPC") || file.Contains("_Sky_"))continue;
            try {
                var mesh=new Level(pak,header,true);
                int before=DekanimaCollision.Count;
                bool terrain=terrainOffsets.TryGetValue(id,out var shift) && !streamed && CollisionIndex.Terrain(id);
                if(id.StartsWith("OW_TP_Chamber_",StringComparison.Ordinal) || file==AltarMesh)terrain=true;
                mesh.ReadSurfaceMesh(pak,file,cache,Match,ref collision,ref vertices,streamed?DekanimaCollision:null,
                    terrain?Collision:null,shift);
                if(streamed && DekanimaCollision.Count>before)eventMeshes.Remove(id);
            } catch(Exception e) when(ResourceError(e)) {Limits|=MapLimit.Materials;}
        }
        // A changed coordinate scale can turn a single triangle into millions of grid cells.
        // Discard the whole patch if a mesh is missing or the footprint is implausible.
        if(eventMeshes.Count>0 || !Dekanima.FitsGrid(DekanimaCollision)) {
            DekanimaCollision.Clear();Limits|=MapLimit.Materials;
        }
        Water.Finish(Ground);
    }

    sealed partial class Level {
        public void Placements(Dictionary<string,V> offsets,HashSet<string> streamed,Dictionary<string,V> terrain,List<Matrix4x4> altars) {
            for(int i=1;i<=count;i++) {
                if(Name(I(header,Obj(i)+12))!="PersistentLevel")continue;
                int root=Ref(i,"RootComponent");
                if(root<=0)continue;
                // The altar's stone base is a component of the Teleporter
                // blueprint. Its local origin and orientation match the root.
                if(Name(I(header,Obj(i)))=="Teleporter_C" && Ref(i,"LocationData")!=0) {
                    try {
                        var location=Vector(root,"RelativeLocation");
                        var origin=Project(location.X,location.Y,location.Z);
                        var rot=Vector(root,"RelativeRotation");
                        if(Valid(origin) && Ref(root,"AttachParent")==0 && Vector(root,"RelativeScale3D",V.One)==V.One &&
                           rot.X==0 && rot.Z==0 && Math.Abs(rot.Y)<36000) {
                            var transform=Matrix4x4.CreateRotationZ(rot.Y*(float)Math.PI/180);
                            transform.Translation=origin;altars.Add(transform);
                        }
                    } catch(Exception e) when(ResourceError(e)) {}
                    continue;
                }
                var mesh=Name(Ref(root,"StaticMesh"));
                if(streamed!=null && mesh.StartsWith("ROS_Dek_",StringComparison.OrdinalIgnoreCase)) {
                    if(Ref(root,"AttachParent")!=0 || Vector(root,"RelativeLocation")!=V.Zero ||
                       Vector(root,"RelativeScale3D",V.One)!=V.One || Vector(root,"RelativeRotation")!=V.Zero)
                        throw new InvalidDataException("罪恶辑录的地形坐标已变化。");
                    streamed.Add(mesh);
                }
                if(mesh.Length==0)continue;
                bool water=mesh.IndexOf("water",StringComparison.OrdinalIgnoreCase)>=0;
                if(!water && mesh.IndexOf("swamp",StringComparison.OrdinalIgnoreCase)<0) {
                    // A prop with missing transform data must not interrupt water or event loading.
                    try {
                        if(Vector(root,"RelativeScale3D",V.One)!=V.One || Vector(root,"RelativeRotation")!=V.Zero)continue;
                        var location=Vector(root,"RelativeLocation");
                        int parent=Ref(root,"AttachParent");
                        if(parent!=0) {
                            // Both kitchen scenes attach the same world-space room to a
                            // translated root. Their offsets cancel, including the ceiling.
                            if(parent<1 || parent>count || Ref(parent,"AttachParent")!=0 ||
                               Vector(parent,"RelativeScale3D",V.One)!=V.One || Vector(parent,"RelativeRotation")!=V.Zero)continue;
                            location+=Vector(parent,"RelativeLocation");
                            if(location!=V.Zero)continue;
                        }
                        var offset=Project(location.X,location.Y,location.Z);
                        if(offset.LengthSquared()<16000000 && (offset==V.Zero || !terrain.ContainsKey(mesh)))terrain[mesh]=offset;
                    } catch(Exception e) when(ResourceError(e)) {}
                    continue;
                }
                if(Ref(root,"AttachParent")!=0 || Name(i).IndexOf("shadow",StringComparison.OrdinalIgnoreCase)>=0)continue;
                if(Vector(root,"RelativeScale3D",V.One)!=V.One || Vector(root,"RelativeRotation")!=V.Zero)continue;
                V pos=Vector(root,"RelativeLocation");
                var v=Project(pos.X,pos.Y,pos.Z);
                if(!(v.LengthSquared()<16000000))continue;
                if(!water)terrain[mesh]=v;
                // Some levels place a second copy 13–40 metres below the rendered water.
                if(!offsets.TryGetValue(mesh,out var old) || v.Z>old.Z)offsets[mesh]=v;
            }
        }

        static Surface Material(IGameAssets pak,string path) {
            if(!path.StartsWith("/Game/",StringComparison.Ordinal))return Surface.Unknown;
            string key=Content+path.Substring(6)+".uasset";
            if(!pak.Has(key))return Surface.Unknown;
            string headerText=Encoding.ASCII.GetString(pak.Get(key,0,32768));
            const string prefix="/Game/PhysMats/FS_";
            int start=headerText.IndexOf(prefix,StringComparison.Ordinal);
            string tag=start<0?"":headerText.Substring(start+prefix.Length).Split('\0')[0];
            string id=Path.GetFileName(path).ToLowerInvariant();
            switch(tag) {
                case "Terrain":case "Gravel":return Surface.Earth;
                case "Sand":return Surface.Sand;
                case "Wood":case "DarkWood":return Surface.Timber;
                case "Metal":case "DenseMetal":return Surface.Metal;
                case "Carpet":return Surface.Carpet;
                case "Water":case "Water_Gray":case "Water_Red":return Surface.Water;
            }
            if(id.Contains("wood"))return Surface.Timber;
            if(id.Contains("metal") || id.Contains("grate"))return Surface.Metal;
            if(id.Contains("dirt") || id.Contains("terrain"))return Surface.Earth;
            if(id.Contains("tile") || id.Contains("brick") || id.Contains("stair") || id.Contains("floor"))return Surface.Tile;
            return tag=="Stone" || id.Contains("stone") || id.Contains("rock")?Surface.Stone:Surface.Unknown;
        }

        public void ReadSurfaceMesh(IGameAssets pak,string file,Dictionary<string,Surface> cache,Action<V,V,V,Surface> match,ref byte[] collision,ref V[] vertices,List<(V,V,V)> streamed,CollisionIndex index,V shift) {
            if(!ids.TryGetValue("MaterialInterface",out int field) || !ids.TryGetValue("ObjectProperty",out int kind) ||
               !ids.ContainsKey("StaticMaterials") || !ids.ContainsKey("BodySetup"))return;
            int setup=0,mesh=0;
            for(int i=1;i<=count;i++) {
                string type=Name(I(header,Obj(i)));
                if(type=="BodySetup")setup=Obj(i);
                if(type=="StaticMesh")mesh=Obj(i);
            }
            if(setup==0 || mesh==0)return;
            int size=I(header,setup+28);
            int start=I(header,setup+36)-header.Length;
            var data=collision=pak.Get(file,start,size,collision);
            if(size<0 || size>data.Length)throw new InvalidDataException("碰撞数据不完整。");
            // UE 4.27 cooked PhysX triangle mesh, with per-triangle material indices.
            int p=0;
            while(p+28<=size && (data[p]!=78 || I(data,p)!=0x0153584e || I(data,p+4)!=0x4853454d))p++;
            if(p+28>size || I(data,p+8)!=14 || I(data,p+12)!=0)return;
            int flags=I(data,p+16),nv=I(data,p+20),nt=I(data,p+24);
            if((flags!=11 && flags!=3) || nv<3 || nt<1)return;
            p+=28;
            int positions=start+p;
            int width=flags==11?2:4;
            if(p+12L*nv+(3L*width+2)*nt>size)return;
            if(vertices==null || vertices.Length<nv)vertices=new V[nv];
            float radius=0;
            var min=new V(float.MaxValue);var max=new V(float.MinValue);
            for(int i=0;i<nv;i++,p+=12) {
                var v=Project(F(data,p),F(data,p+4),F(data,p+8));
                if(!(v.LengthSquared()<16000000))return;
                if(index!=null){min=V.Min(min,v);max=V.Max(max,v);}
                vertices[i]=v;radius=Math.Max(radius,v.LengthSquared());
            }
            // Instanced meshes use local coordinates even when their footprint is small.
            if(index!=null && (file==AltarMesh || file.Contains("/OW_TP/OW_TP_Chamber_")) && pak is GamePak rooms) {
                var source=rooms.Location(file);
                var extent=new V(V.Distance(min,max)*.5f);
                foreach(var transform in file==AltarMesh?index.Altars:index.Halls) {
                    var origin=V.Transform((min+max)*.5f,transform);
                    index.Add(source.path,source.offset+positions,nv,nt,width,null,origin-extent,origin+extent,transform);
                }
                if(file==AltarMesh)return;
            }
            // Small props are in local coordinates, unlike the environment sections.
            if(radius<625)return;
            int Index(int offset)=>width==2?BitConverter.ToUInt16(data,offset):I(data,offset);
            if(streamed!=null) {
                // Include vertical walls and undersides, even when the material is unknown.
                if(nt>65536-streamed.Count)throw new InvalidDataException();
                for(int j=0;j<nt;j++,p+=3*width) {
                    int a=Index(p),b=Index(p+width),c=Index(p+2*width);
                    if((uint)a>=nv || (uint)b>=nv || (uint)c>=nv)throw new InvalidDataException();
                    streamed.Add((vertices[a],vertices[b],vertices[c]));
                }
                return;
            }
            var raw=pak.Get(file,I(header,mesh+36)-header.Length,Math.Min(65536,I(header,mesh+28)));
            if(raw.Length<37 || I(raw,0)!=ids["StaticMaterials"])return;
            int slots=I(raw,33),length=I(raw,16);
            if(slots<1 || slots>128 || length<4 || length>raw.Length-33)return;
            var materials=new Surface[slots];int slot=0;
            for(int i=37;i+29<=33+length && slot<slots;i++) {
                if(raw[i]!=(byte)field || I(raw,i)!=field || I(raw,i+4)!=0 || I(raw,i+8)!=kind || I(raw,i+16)!=4)continue;
                int id=I(raw,i+25);
                if(id>=0 || -(long)id>I(header,65))return;
                int outer=I(header,imports+(-id-1)*28+16);
                if(outer>=0 || -(long)outer>I(header,65))return;
                string path=Name(outer);
                if(!cache.TryGetValue(path,out var material))cache[path]=material=Material(pak,path);
                materials[slot++]=material;
            }
            if(slot!=slots)return;
            if(index!=null && pak is GamePak game) {
                var source=game.Location(file);
                index.Add(source.path,source.offset+positions,nv,nt,width,materials,
                    min+shift,max+shift,Matrix4x4.CreateTranslation(shift));
            }
            int end=p+3*nt*width;
            for(int j=0;j<nt;j++,p+=3*width) {
                int k=BitConverter.ToUInt16(data,end+2*j);
                if(k>=slots || materials[k]==Surface.Unknown)continue;
                int a=Index(p),b=Index(p+width),c=Index(p+2*width);
                if((uint)a>=nv || (uint)b>=nv || (uint)c>=nv)continue;
                match(vertices[a],vertices[b],vertices[c],materials[k]);
            }
        }
    }
}
}
