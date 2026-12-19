using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Numerics;
using System.Collections.Generic;

namespace QueensMap {
using V=Vector3;
enum Surface : byte { Unknown, Stone, Tile, Earth, Sand, Timber, Metal, Carpet, Water, DeepWater }

sealed partial class World {
    // Broad metal tops (pipes, jump platforms) may have collision but no navigation polygon.
    // Keep these out of the routing graph and index them by centre for the detailed views.
    readonly Dictionary<(int,int),List<Face>> Metal=new Dictionary<(int,int),List<Face>>();
    const int MetalCell=10;
    public readonly WaterMap Water=new WaterMap();

    // Match the centre of each walkable polygon to the surface directly beneath it.
    void ReadSurfaces(GamePak pak) {
        var cache=new Dictionary<string,Surface>();
        var placements=new Dictionary<string,V>(StringComparer.OrdinalIgnoreCase);
        foreach(var path in pak.Paths) {
            if(!path.StartsWith(Maps) || !path.EndsWith(".umap") || path.Contains("Cutscene"))continue;
            var name=Path.GetFileNameWithoutExtension(path);
            if(name.Length<4 || name[3]!='_' || !int.TryParse(name.Substring(0,3),out int zone) || zone<50 || zone>=900)continue;
            try {new Level(pak,path).WaterPlacements(placements);}
            catch(InvalidDataException) { /* Optional level. Skip unverified water transforms. */ }
        }
        V waterOffset=V.Zero;
        bool placed=false,ocean=false;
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
                    Water.Add(a+waterOffset,b+waterOffset,c+waterOffset,ocean);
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
        foreach(var file in pak.Paths) {
            if(!file.EndsWith(".uexp") ||
               !(file.StartsWith(Content+"RuinsLevel/") || file.StartsWith(Content+"OtherWorld/")))continue;
            string id=Path.GetFileNameWithoutExtension(file);
            placed=placements.TryGetValue(id,out waterOffset);
            int length=pak.Length(file);
            if(length<28 || (!placed && length<22000))continue;
            ocean=id=="RuinsLevel_00_Part_00_water";
            string header=Path.ChangeExtension(file,"uasset");
            if(!pak.Has(header) || file.Contains("/Intro/") || file.Contains("PPC") || file.Contains("_Sky_"))continue;
            try {
                var mesh=new Level(pak,header,true);
                mesh.ReadSurfaceMesh(pak,file,cache,Match);
            } catch(InvalidDataException) { /* Optional material data. Retain the navigation surface. */ }
        }
        Water.Finish();
    }

    sealed partial class Level {
        public void WaterPlacements(Dictionary<string,V> offsets) {
            for(int i=1;i<=count;i++) {
                if(Name(I(header,Obj(i)+12))!="PersistentLevel")continue;
                int root=Ref(i,"RootComponent");
                if(root<=0)continue;
                var mesh=Name(Ref(root,"StaticMesh"));
                if(mesh.IndexOf("water",StringComparison.OrdinalIgnoreCase)<0 &&
                   mesh.IndexOf("swamp",StringComparison.OrdinalIgnoreCase)<0)continue;
                if(Ref(root,"AttachParent")!=0 || Name(i).IndexOf("shadow",StringComparison.OrdinalIgnoreCase)>=0)continue;
                V Read(string key,V fallback) {
                    int p=Field(root,key,"StructProperty");
                    if(p<0 || I(body,p+16)!=12)return fallback;
                    p+=49;
                    return new V(F(body,p),F(body,p+4),F(body,p+8));
                }
                if(Read("RelativeScale3D",V.One)!=V.One || Read("RelativeRotation",V.Zero)!=V.Zero)continue;
                V pos=Read("RelativeLocation",V.Zero);
                var v=Project(pos.X,pos.Y,pos.Z);
                if(!(v.LengthSquared()<16000000))continue;
                // Some levels place a second copy 13–40 metres below the rendered water.
                if(!offsets.TryGetValue(mesh,out var old) || v.Z>old.Z)offsets[mesh]=v;
            }
        }

        static Surface Material(GamePak pak,string path) {
            if(!path.StartsWith("/Game/"))return Surface.Unknown;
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

        public void ReadSurfaceMesh(GamePak pak,string file,Dictionary<string,Surface> cache,Action<V,V,V,Surface> match) {
            if(!ids.TryGetValue("MaterialInterface",out int field) || !ids.TryGetValue("ObjectProperty",out int kind) ||
               !ids.ContainsKey("StaticMaterials") || !ids.ContainsKey("BodySetup"))return;
            int setup=0,mesh=0;
            for(int i=1;i<=count;i++) {
                string type=Name(I(header,Obj(i)));
                if(type=="BodySetup")setup=Obj(i);
                if(type=="StaticMesh")mesh=Obj(i);
            }
            if(setup==0 || mesh==0)return;
            var data=pak.Get(file,I(header,setup+36)-header.Length,I(header,setup+28));
            // UE 4.27 cooked PhysX triangle mesh, with per-triangle material indices.
            int p=0;
            while(p+28<=data.Length && (data[p]!=78 || I(data,p)!=0x0153584e || I(data,p+4)!=0x4853454d))p++;
            if(p+28>data.Length || I(data,p+8)!=14 || I(data,p+12)!=0)return;
            int flags=I(data,p+16),nv=I(data,p+20),nt=I(data,p+24);
            if((flags!=11 && flags!=3) || nv<3 || nt<1)return;
            p+=28;
            int width=flags==11?2:4;
            if(p+12L*nv+(3L*width+2)*nt>data.Length)return;
            V[] vertices=new V[nv];float radius=0;
            for(int i=0;i<nv;i++,p+=12) {
                var v=Project(F(data,p),F(data,p+4),F(data,p+8));
                if(!(v.LengthSquared()<16000000))return;
                vertices[i]=v;radius=Math.Max(radius,v.LengthSquared());
            }
            // Small props are in local coordinates, unlike the environment sections.
            if(radius<625)return;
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
            int end=p+3*nt*width;
            int Index(int offset)=>width==2?BitConverter.ToUInt16(data,offset):I(data,offset);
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
