using System;
using System.Numerics;
using System.Runtime.InteropServices;
using P=System.IntPtr;
using Triangle=QueensMap.CollisionIndex.Triangle;

namespace QueensMap {
// Hardware-only offscreen D3D11. The viewer owns this device and never touches
// the game's graphics context. Windows supplies both the runtime and compiler.
sealed class GpuTerrain:IDisposable {
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("d3d11.dll",ExactSpelling=true)]
    static extern int D3D11CreateDevice(P adapter,int driver,P module,int flags,int[] levels,int count,int sdk,
        out P device,out int level,out P context);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("d3dcompiler_47.dll",ExactSpelling=true,CharSet=CharSet.Ansi)]
    static extern int D3DCompile(string source,P length,P name,P defines,P includes,string entry,string profile,
        int flags,int flags2,out P code,out P errors);

    // Slots from ID3D11Device and ID3D11DeviceContext in the Windows SDK.
    static T Call<T>(P obj,int slot) where T:Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*P.Size));
    [StructLayout(LayoutKind.Sequential)]
    struct Data {public P Ptr;public int Pitch,Slice;}
    delegate P Blob(P self);
    delegate int CreateShader(P self,P ptr,P size,P linkage,out P shader);
    delegate int CreateBuffer(P self,int[] desc,ref Data initial,out P buffer);
    delegate int CreateTexture(P self,int[] desc,P initial,out P texture);
    delegate int CreateView(P self,P resource,int[] desc,out P view);
    delegate void BindShader(P self,P shader,P classes,int count);
    delegate void BindBuffers(P self,int start,int count,P[] buffers);
    delegate void Targets(P self,int count,P[] targets,P depth);
    delegate void Topology(P self,int type);
    delegate void Viewports(P self,int count,float[] viewport);
    delegate void Clear(P self,P target,float[] color);
    delegate void ClearDepth(P self,P target,int flags,float z,byte stencil);
    delegate void Update(P self,P buffer,int sub,P box,float[] data,int pitch,int slice);
    delegate void Dispatch(P self,int count,int first);
    delegate void Copy(P self,P dest,P src);
    delegate int Map(P self,P resource,int sub,int mode,int flags,out Data mapped);
    delegate void Unmap(P self,P resource,int sub);
    delegate void Reset(P self);
    static void Check(int hr) {if(hr<0)throw new COMException("Direct3D 11",hr);}
    static void Free(ref P p) {if(p!=P.Zero){Marshal.Release(p);p=P.Zero;}}
    P device,context,vs,ps,mesh,palette,constants;
    sealed class Frame {
        public readonly P[] Texture=new P[3],Target=new P[3],Read=new P[2];
        public int Width,Height;
        public void Release() {
            for(int i=0;i<Target.Length;i++){Free(ref Target[i]);Free(ref Texture[i]);}
            for(int i=0;i<Read.Length;i++)Free(ref Read[i]);
            Width=Height=0;
        }
    }
    Frame frame=new Frame(),spare=new Frame();
    readonly float[] clear=new float[4];
    readonly float[] view=new float[20];
    ViewCut section;
    P heights;
    Update update;
    Clear clearColor;
    ClearDepth clearDepth;
    Dispatch draw;
    Copy copy;
    Map map;
    Unmap unmap;
    CollisionIndex.Geometry resident;
    public void InvalidateMesh()=>resident=null;
    public static GpuTerrain Create() {
        var gpu=new GpuTerrain();
        try {gpu.Init();return gpu;}
        catch {gpu.Dispose();throw;}
    }
    void Init() {
        Check(D3D11CreateDevice(P.Zero,1,P.Zero,0,new[]{0xb000},1,7,out device,out _,out context));
        if(Marshal.SizeOf<Triangle>()!=52)throw new NotSupportedException("Triangle layout");
        vs=Compile("Vertex","vs_5_0",12);ps=Compile("Pixel","ps_5_0",15);
        Call<BindShader>(context,11)(context,vs,P.Zero,0);
        Call<BindShader>(context,9)(context,ps,P.Zero,0);
        Call<Topology>(context,24)(context,4); // TRIANGLELIST
        var colors=new int[10*128];
        for(int i=0;i<colors.Length;i++)colors[i]=TerrainInk.Fill((Surface)(i/128),i%128).ToArgb();
        palette=Buffer(colors,colors.Length,4);
        constants=Buffer(view,view.Length,0);
        Call<BindBuffers>(context,7)(context,0,1,new[]{constants});
        Call<BindBuffers>(context,16)(context,0,1,new[]{constants});
        update=Call<Update>(context,48);clearColor=Call<Clear>(context,50);
        clearDepth=Call<ClearDepth>(context,53);draw=Call<Dispatch>(context,13);
        copy=Call<Copy>(context,47);map=Call<Map>(context,14);unmap=Call<Unmap>(context,15);
    }
    P Compile(string entry,string profile,int slot) {
        int hr=D3DCompile(Source,(P)Source.Length,P.Zero,P.Zero,P.Zero,entry,profile,0,0,out P code,out P error);
        try {
            if(hr<0)throw new COMException(error==P.Zero?entry:Marshal.PtrToStringAnsi(Call<Blob>(error,3)(error)),hr);
            Check(Call<CreateShader>(device,slot)(device,Call<Blob>(code,3)(code),Call<Blob>(code,4)(code),P.Zero,out P shader));
            return shader;
        } finally {Free(ref error);Free(ref code);}
    }
    // A zero stride selects the small per-view constant buffer. Mesh and
    // palette buffers are immutable and bound through shader resource views.
    P Buffer(Array src,int count,int stride) {
        bool structured=stride!=0;
        int bytes=checked(count*(structured?stride:4));
        var handle=GCHandle.Alloc(src,GCHandleType.Pinned);
        P resource=P.Zero;
        try {
            var data=new Data{Ptr=handle.AddrOfPinnedObject()};
            int[] desc={bytes,structured?1:0,structured?8:4,0,structured?64:0,stride};
            Check(Call<CreateBuffer>(device,3)(device,desc,ref data,out resource));
            if(!structured)return resource;
            Check(Call<CreateView>(device,7)(device,resource,new[]{0,1,0,count,0,0},out P view));
            return view;
        } finally {if(structured)Free(ref resource);handle.Free();}
    }
    void Allocate(int w,int h) {
        frame.Release();
        var texture=frame.Texture;var target=frame.Target;var read=frame.Read;
        // R32_UINT packed color, R32_FLOAT world height and a hardware D32_FLOAT depth test.
        int[] formats={42,41,40};
        var create=Call<CreateTexture>(device,5);
        for(int i=0;i<3;i++) {
            int[] desc={w,h,1,1,formats[i],1,0,0,i==2?64:32,0,0};
            Check(create(device,desc,P.Zero,out texture[i]));
            Check(Call<CreateView>(device,i==2?10:9)(device,texture[i],null,out target[i]));
            if(i==2)break;
            desc[7]=3;desc[8]=0;desc[9]=0x20000;
            Check(create(device,desc,P.Zero,out read[i]));
        }
        frame.Width=w;frame.Height=h;
    }
    void Resize(int w,int h,bool mini) {
        // Drag frames and resting frames alternate. Keep at most one large set.
        Call<Targets>(context,33)(context,0,null,P.Zero);
        (frame,spare)=(spare,frame);
        if(mini || (w*h>530000 && spare.Width*spare.Height>530000))spare.Release();
        if(w!=frame.Width || h!=frame.Height)Allocate(w,h);
        Call<Targets>(context,33)(context,2,frame.Target,frame.Target[2]);
        Call<Viewports>(context,44)(context,1,new float[]{0,0,w,h,0,1});
    }
    public void Draw(CollisionIndex.Geometry faces,int w,int h,Vector3 center,Vector3 right,Vector3 down,
        float scale,int radius,float low,float high,float bias,int[] pixels,float[] depth,bool mini,ViewCut cut) {
        if(w!=frame.Width || h!=frame.Height)Resize(w,h,mini);
        if(mini && spare.Width!=0)spare.Release();
        if(faces!=resident) {
            Free(ref mesh);
            mesh=Buffer(faces.Data,faces.Count,52);
            Call<BindBuffers>(context,25)(context,0,2,new[]{mesh,palette});
            resident=faces;
        }
        if(section!=cut) {
            Free(ref heights);
            if(cut!=null)heights=Buffer(cut.Heights,cut.Heights.Length,4);
            Call<BindBuffers>(context,8)(context,2,1,new[]{heights});
            section=cut;
        }
        view[0]=center.X;view[1]=center.Y;view[2]=center.Z;view[3]=radius*radius;
        view[4]=right.X;view[5]=right.Y;view[6]=right.Z;view[7]=scale;
        view[8]=down.X;view[9]=down.Y;view[10]=down.Z;view[11]=bias;
        view[12]=low;view[13]=high;view[14]=1f/w;view[15]=1f/h;
        if(cut!=null) {
            view[16]=Vector3.Dot(center-cut.Player,right)-cut.Left;
            view[17]=Vector3.Dot(center-cut.Player,down)-cut.Top;
        }
        view[18]=cut?.Size??0;
        update(context,constants,0,P.Zero,view,0,0);
        for(int i=0;i<2;i++)clearColor(context,frame.Target[i],clear);
        clearDepth(context,frame.Target[2],1,1,0);
        draw(context,faces.Count*3,0);
        for(int i=0;i<2;i++)copy(context,frame.Read[i],frame.Texture[i]);
        for(int i=0;i<2;i++) {
            Check(map(context,frame.Read[i],0,1,0,out var mapped));
            try {
                if(mapped.Ptr==P.Zero || mapped.Pitch<w*4)throw new InvalidOperationException("D3D11 row pitch");
                int rows=mapped.Pitch==w*4?h:1;
                for(int y=0;y<h;y+=rows) {
                    var row=mapped.Ptr+y*mapped.Pitch;
                    if(i==0)Marshal.Copy(row,pixels,y*w,w*rows);
                    else Marshal.Copy(row,depth,y*w,w*rows);
                }
            } finally {unmap(context,frame.Read[i],0);}
        }
    }
    public void Dispose() {
        if(context!=P.Zero)Call<Reset>(context,110)(context);
        frame.Release();spare.Release();
        Free(ref mesh);Free(ref heights);Free(ref palette);Free(ref constants);Free(ref vs);Free(ref ps);
        Free(ref context);Free(ref device);
        resident=null;
    }
    const string Source=@"
struct Face {float3 a,b,c,n; uint material;};
StructuredBuffer<Face> faces : register(t0);
StructuredBuffer<uint> colors : register(t1);
StructuredBuffer<float> heights : register(t2);
cbuffer Camera : register(b0) {float4 center,across,down,limits,section;};
struct Varying {float4 screen:SV_Position;float3 local:TEXCOORD0;nointerpolation uint color:TEXCOORD1;};
uint Tint(uint rgb,uint shade) {
    uint3 c=uint3(rgb>>16,rgb>>8,rgb)&255;
    c=(c*shade)>>8;
    return 0xff000000|(c.r<<16)|(c.g<<8)|c.b;
}
Varying Vertex(uint id:SV_VertexID) {
    Face f=faces[id/3];
    float3 p=(id%3==0?f.a:id%3==1?f.b:f.c)-center.xyz;
    float z=(f.a.z+f.b.z+f.c.z)/3-center.z;
    float d=abs(z)+(z>3?min(14.0,(z-3)*1.5):0);
    uint band=min(127u,(uint)((d<=12?d*4:d+36)+.5));
    uint shade=(uint)(126+50*max(0.0,f.n.z)+112*max(0.0,dot(f.n,normalize(float3(-.55,-.36,1)))));
    uint color=Tint(colors[(f.material&255)*128+band],shade);
    if(f.n.z<.55)color=0xff000000|(((color&0xfefefe)+(Tint(0x47616e,shade)&0xfefefe))>>1);
    Varying o;
    o.local=p;o.color=color;
    float2 xy=float2(dot(p,across.xyz),dot(p,down.xyz))*across.w;
    o.screen=float4((2*xy+1)*limits.zw*float2(1,-1),.5-p.z/8192,1);
    return o;
}
struct Outputs {uint color:SV_Target0;float height:SV_Target1;};
Outputs Pixel(Varying v) {
    float3 p=v.local;
    if(p.z<limits.x || p.z>limits.y || dot(p.xy,p.xy)>center.w)discard;
    if(section.z>0) {
        float2 sampleAt=float2(dot(p,across.xyz),dot(p,down.xyz))+section.xy-.5;
        sampleAt=clamp(sampleAt,0,section.z-1.001);
        uint2 cell=uint2(sampleAt);
        uint size=(uint)section.z,i=cell.y*size+cell.x;
        float2 f=frac(sampleAt);
        float a=lerp(heights[i],heights[i+1],f.x);
        float b=lerp(heights[i+size],heights[i+size+1],f.x);
        if(p.z+center.z>lerp(a,b,f.y))discard;
    }
    Outputs result;result.color=v.color;result.height=p.z+down.w;
    return result;
}";
}
}
