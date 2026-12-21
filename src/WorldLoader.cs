using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using static QueensMap.World;

namespace QueensMap {
using V=Vector3;
sealed partial class WorldLoader {
    public readonly List<Face> Ground = new List<Face>();
    public readonly List<Landmark> Marks = new List<Landmark>();
    public readonly Dictionary<(int,int),List<int>> Blocks = new Dictionary<(int,int),List<int>>();
    public readonly Dictionary<string,Landmark> Locations = new Dictionary<string,Landmark>();
    public readonly Dictionary<(int,int),List<(V point,string area)>> Areas=new Dictionary<(int,int),List<(V,string)>>();
    const string Content="QueensDomain/Content/", Maps=Content+"RuinsLevel/Maps/";
    const string DekanimaLevel="760_Dekanima";
    static int I(byte[] a,int p)=>GamePak.I(a,p);
    static float F(byte[] a,int p)=>GamePak.F(a,p);
    public MapLimit Limits {get;private set;}

    public static WorldLoader Open(string path) {
        using(var pak=new GamePak(path))return new WorldLoader(pak);
    }
    static bool ResourceError(Exception e)=>e is InvalidDataException || e is IOException || e is ArgumentException ||
        e is IndexOutOfRangeException || e is OverflowException;

    public WorldLoader(IGameAssets pak) {
        // Reuse the navigation buffer for each zone, then for collision meshes.
        // Nested item and location reads need independent storage.
        byte[] scratch;
        try {
            scratch=pak.Get(Maps+"Ruins_Level_00.uexp");
            Mesh(scratch);
            if(Ground.Count==0)throw new InvalidDataException("找不到支持的寻路网格。");
        } catch(Exception e) when(ResourceError(e)) {
            throw new InvalidDataException("游戏导航数据不可用，请检查游戏和模组版本。"+e.Message,e);
        }
        var names=new Dictionary<string,string>();
        try {names=Translations(pak.Get(Content+"Localization/Game/zh-Hans/Game.locres"));}
        catch(Exception e) when(ResourceError(e)) {Limits|=MapLimit.Translation;}
        if(names.Count==0)Limits|=MapLimit.Translation;
        var placements=ReadZones(pak,names,scratch);
        ReadSurfaces(pak,placements,scratch);
        if(Ground.All(f=>f.Material==Surface.Unknown))Limits|=MapLimit.Materials;
        TerrainInk.BlendCorners(Ground);
        if(Locations.Count==0)Limits|=MapLimit.Landmarks;
        if(!Marks.Any(m=>m.Kind==Kind.Item))Limits|=MapLimit.Items;
        Marks=Marks.OrderBy(m=>m.Kind).ToList();
    }
    Dictionary<string,V> ReadZones(IGameAssets pak,Dictionary<string,string> names,byte[] scratch) {
        var pickups=new Dictionary<string,(string title,ItemGroup group,string defaultId)>();
        (string title,ItemGroup group,string defaultId) Pickup(Level zone,int index,string type) {
            string path=zone.PickupPath(index);
            if(path==null)return default;
            int change=zone.GrantField(index);
            if(change<0 && pickups.TryGetValue(path,out var known))return known;
            try {
                var grants=new Level(pak,path).Grants(type,out string defaultId);
                if(change>=0)zone.ApplyGrants(change,grants);
                var (title,group)=Describe(grants);
                if(change<0)pickups[path]=(title,group,defaultId);
                return (title,group,defaultId);
            } catch(Exception e) when(ResourceError(e)) {Limits|=MapLimit.Items;return default;}
        }
        (string title,ItemGroup group) Describe(List<string> grants) {
            var titles=new List<string>();
            var group=ItemGroup.None;
            foreach(string value in grants) {
                if(!value.StartsWith("/Game/",StringComparison.Ordinal) || value=="/Game/Items/Treasure/Coins/Coin.Coin")continue;
                string info=Content+value.Substring(6).Split('.')[0]+".uasset";
                if(!pak.Has(info))continue;
                var item=new Level(pak,info);
                var category=item.Category();
                string title=item.Text("Name",names);
                if(category==ItemGroup.None || string.IsNullOrWhiteSpace(title))continue;
                titles.Add(title);group|=category;
            }
            return (titles.Count==0?null:string.Join("、",titles),group);
        }
        var areas=pak.Paths.Where(k=>k.StartsWith(Content+"Blueprints/Areas/",StringComparison.Ordinal) && k.EndsWith(".uasset",StringComparison.Ordinal))
            .ToLookup(k=>Path.GetFileNameWithoutExtension(k));
        // Water and landmarks share a level only while its header and body are in use.
        var placements=new Dictionary<string,V>(StringComparer.OrdinalIgnoreCase);
        foreach(string path in pak.Paths) {
            if(!path.StartsWith(Maps,StringComparison.Ordinal) || !path.EndsWith(".umap",StringComparison.Ordinal) || path.Contains("Cutscene"))continue;
            string id=Path.GetFileNameWithoutExtension(path);
            if(id.Length<4 || id[3]!='_' || !int.TryParse(id.Substring(0,3),out int number) || number<50)continue;
            bool water=number<900;
            Level zone;
            try {zone=new Level(pak,path,scratch:scratch);}
            catch(Exception e) when(ResourceError(e)) {
                if(water)Limits|=MapLimit.Materials;
                Limits|=MapLimit.Landmarks;
                continue;
            }
            if(water) {
                var streamed=id==DekanimaLevel?eventMeshes:null;
                try {zone.Placements(placements,streamed,terrainOffsets,Collision.Altars);}
                catch(Exception e) when(ResourceError(e)) {streamed?.Clear();Limits|=MapLimit.Materials;}
            }
            try {ReadLandmarks(zone,id);}
            catch(Exception e) when(ResourceError(e)) {Limits|=MapLimit.Landmarks;}
        }
        foreach(var passage in Marks.OfType<Passage>()) {
            var exit=passage.To;
            if(exit.Name==null) {
                var near=Locations.Values.Where(m=>m.Kind==Kind.Crystal && m.Name!="晶石碑")
                    .OrderBy(m=>V.DistanceSquared(m.Point,exit.Point)).FirstOrDefault();
                if(near==null)exit.Name=$"回廊 ({exit.Point.X:F0}, {exit.Point.Y:F0})";
                else {
                    var d=exit.Point-near.Point;
                    int octant=(int)Math.Round(Math.Atan2(d.Y,d.X)*4/Math.PI);
                    exit.Name=near.Name+new[]{"东侧","东南","南侧","西南","西侧","西北","北侧","东北"}[octant&7];
                }
            }
            passage.Name="往"+exit.Name;
        }
        return placements;
        void ReadLandmarks(Level zone,string id) {
            string areaKey=id.Substring(0,3) switch {
                "140"=>"shop","510"=>"au_droptunnel","740"=>"prison","760" when id.Contains("AUT")=>"ros",
                "770"=>"swamp","775"=>"pt","780"=>"frs","790"=>"sg",
                _=>id[0] switch {'1'=>"gr",'2'=>"aqr",'3'=>"lib",'4'=>"maus",'5'=>"au",'6'=>"cs",'7'=>"sz",_=>null}
            };
            if(areaKey!=null && names.TryGetValue(areaKey+"_areaname",out string zoneName)) {
                if(areaKey=="au_droptunnel" && names.TryGetValue("au_droptunnel_save",out string label))zoneName=label;
                foreach(var p in zone.Anchors()) {
                    var cell=(AreaCell(p.X),AreaCell(p.Y));
                    if(!Areas.TryGetValue(cell,out var bucket))Areas[cell]=bucket=new List<(V,string)>();
                    bucket.Add((p,zoneName));
                }
            }
            void ReadSpirit(int index,Npc npc) {
                try {zone.ReadSpirit(pak,index,npc);}
                catch(Exception e) when(ResourceError(e)) {Limits|=MapLimit.Landmarks;}
            }
            foreach(var point in zone.Points(Pickup,names,ReadSpirit)) {
                point.RequiresDekanima=point.IsLoot && id==DekanimaLevel;
                if(point.Kind==Kind.Gate || point.Kind==Kind.Crystal) {
                    Locations[point.Id]=point;
                    var pathName=areas[point.Id].FirstOrDefault();
                    if (pathName!=null)try {
                        var info=new Level(pak,pathName);
                        point.Area=info.Text("Name",names);
                        if(point.Kind==Kind.Crystal)point.Name=info.Text("AreaName",names)??point.Name;
                    } catch(Exception e) when(ResourceError(e)) {Limits|=MapLimit.Areas;}
                }
                Marks.Add(point);
            }
            Marks.AddRange(zone.Passages(pak,Collision.Halls));
        }
    }
    static Dictionary<string,string> Translations(byte[] b) {
        var result=new Dictionary<string,string>();
        int start=I(b,17), p=start+4;
        var words=new List<string>();
        for(int i=I(b,start);i>0;i--) { words.Add(GamePak.Str(b,ref p)); p+=4; }
        p=37; GamePak.Str(b,ref p); int count=I(b,p); p+=4;
        for(int i=0;i<count;i++) {
            p+=4;string key=GamePak.Str(b,ref p); int id=I(b,p+4);p+=8;
            if(id>=0 && id<words.Count) result[key]=words[id];
        }
        return result;
    }
    // Each map stores the actual landmark transform on the actor's root component.
    sealed partial class Level {
        readonly byte[] header,body;
        readonly int bodySize;
        int BodyInt(int p) {
            if(p<0 || p>bodySize-4)throw new InvalidDataException("关卡字段不完整。");
            return BitConverter.ToInt32(body,p);
        }
        float BodyFloat(int p) {
            if(p<0 || p>bodySize-4)throw new InvalidDataException("关卡坐标不完整。");
            return BitConverter.ToSingle(body,p);
        }
        public readonly string[] names;
        readonly int imports,exports,count;
        readonly Dictionary<string,int> ids=new Dictionary<string,int>();
        public Level(IGameAssets pak,string path,bool headerOnly=false,byte[] scratch=null) {
            header=pak.Get(path);
            if(!headerOnly) {
                string file=Path.ChangeExtension(path,"uexp");
                bodySize=pak.Length(file);
                body=pak.Get(file,0,bodySize,scratch);
                if(bodySize<0 || bodySize>body.Length)throw new InvalidDataException("关卡数据不完整。");
            }
            if(header.Length<77)throw new InvalidDataException("关卡头部不完整。");
            int p=I(header,45),nameCount=I(header,41);
            if(p<0 || p>header.Length || nameCount<0 || nameCount>(header.Length-p)/8)
                throw new InvalidDataException("关卡名称表无效。");
            names=new string[nameCount];
            for(int i=0;i<names.Length;i++){ names[i]=GamePak.Str(header,ref p); ids[names[i]]=i;p+=4; }
            count=I(header,57);exports=I(header,61);imports=I(header,69);
            int importCount=I(header,65);
            if(count<0 || exports<0 || imports<0 || importCount<0 || imports+28L*importCount>header.Length ||
               exports+104L*count!=I(header,73) || exports+104L*count>header.Length)
                throw new InvalidDataException("关卡格式已变化。");
        }
        int Obj(int i) => exports+(i-1)*104;
        string Name(int i) {
            if(i==0)return "";
            if(i>count || i< -I(header,65))throw new InvalidDataException("关卡对象索引越界。");
            int index=I(header,i<0?imports+(-1-i)*28+20:Obj(i)+16);
            if((uint)index>=names.Length)throw new InvalidDataException("关卡名称索引越界。");
            return names[index];
        }
        int Field(int index,string key,string type) {
            if(index<=0 || index>count || !ids.TryGetValue(key,out int prop) || !ids.TryGetValue(type,out int kind)) return -1;
            int obj=Obj(index), from=I(header,obj+36)-header.Length, size=I(header,obj+28);
            if(from<0 || size<0 || from>bodySize-size)throw new InvalidDataException("关卡对象范围无效。");
            int stop=from+size;
            for(int p=from;p+25<=stop;p++)
                if(body[p]==(byte)prop && BodyInt(p)==prop && BodyInt(p+4)==0 && BodyInt(p+8)==kind && BodyInt(p+12)==0) return p;
            return -1;
        }
        int Ref(int i,string prop) {
            int p=Field(i,prop,"ObjectProperty"); return p<0?0:BodyInt(p+25);
        }
        V Vector(int index,string key,V fallback=default) {
            int p=Field(index,key,"StructProperty");
            if(p<0 || BodyInt(p+16)!=12)return fallback;
            p+=49;
            return new V(BodyFloat(p),BodyFloat(p+4),BodyFloat(p+8));
        }
        public IEnumerable<Passage> Passages(IGameAssets pak,List<Matrix4x4> instances) {
            const string type="OW_TP_Building_00_BP_C";
            if(!ids.ContainsKey(type))yield break;
            var blueprint=new Level(pak,Content+"OtherWorld/OW_TP/OW_TP_Building_00_BP.uasset");
            V Offset(string box) {
                for(int i=1;i<=blueprint.count;i++) {
                    if(blueprint.Name(i)!=box+"_GEN_VARIABLE")continue;
                    var v=blueprint.Vector(i,"RelativeLocation");
                    // The volume centre is above the corridor. Keep the floor height.
                    if(v.X!=0 || v.Y!=0)return Project(v.X,v.Y,0);
                }
                throw new InvalidDataException("找不到传送回廊的入口或落点。");
            }
            var left=Offset("LeftHallDoorBox");
            var right=Offset("RightHallDoorBox");
            var crossing=Offset("TeleportBox");
            var halls=new Dictionary<int,(Landmark crossing,V left,V right)>();
            for(int i=1;i<=count;i++) {
                if(Name(I(header,Obj(i)))!=type || Name(I(header,Obj(i)+12))!="PersistentLevel")continue;
                int root=Ref(i,"RootComponent");
                var pos=Vector(root,"RelativeLocation");
                var origin=Project(pos.X,pos.Y,pos.Z);
                var rotation=Vector(root,"RelativeRotation");
                if(!Valid(origin) || Ref(root,"AttachParent")!=0 || rotation.X!=0 || rotation.Z!=0 ||
                    Vector(root,"RelativeScale3D",V.One)!=V.One)continue;
                var yaw=Matrix4x4.CreateRotationZ(rotation.Y*(float)(Math.PI/180));
                V Place(V offset)=>origin+V.Transform(offset,yaw);
                halls.Add(i,(new Landmark{Kind=Kind.Passage,Point=Place(crossing)},Place(left),Place(right)));
                var transform=yaw;transform.Translation=origin;
                instances.Add(transform);
            }
            foreach(var hall in halls) {
                var h=hall.Value;
                if(halls.TryGetValue(Ref(hall.Key,"LeftDestination"),out var a))
                    yield return new Passage{Kind=Kind.Passage,Point=h.left,From=h.crossing,To=a.crossing};
                if(halls.TryGetValue(Ref(hall.Key,"RightDestination"),out var b))
                    yield return new Passage{Kind=Kind.Passage,Point=h.right,From=h.crossing,To=b.crossing};
            }
        }
        public string Text(string key,Dictionary<string,string> table,int index=1) {
            int p=Field(index,key,"TextProperty");
            if(p<0 || p>bodySize-30 || body[p+29]!=11) return null;
            p+=38;
            return table.TryGetValue(GamePak.Str(body,ref p,bodySize),out string value)?value:null;
        }
        public IEnumerable<V> Anchors() {
            if(!ids.ContainsKey("RelativeLocation"))yield break;
            var cells=new HashSet<(int,int,int)>();
            for(int i=1;i<=count;i++) {
                if(Name(I(header,Obj(i)+12))!="PersistentLevel")continue;
                int root=Ref(i,"RootComponent");
                int p=Field(root,"RelativeLocation","StructProperty");
                if(p<0 || BodyInt(p+16)!=12 || Ref(root,"AttachParent")!=0)continue;
                p+=49;
                V v=Project(BodyFloat(p),BodyFloat(p+4),BodyFloat(p+8));
                if(Valid(v) && cells.Add(((int)(v.X/4),(int)(v.Y/4),(int)(v.Z/3))))yield return v;
            }
        }
        string GuidOf(int index,string defaultId=null) {
            int p=Field(index,"GUIDs","ArrayProperty");
            // An omitted array inherits the blueprint GUID. An explicitly empty one does not.
            if(p<0)return defaultId;
            return p<=bodySize-102 && BodyInt(p+16)>=69?BitConverter.ToString(body,p+86,16):null;
        }
        // Pickups can also live under Artifacts or NPCs. Follow the class import to its package.
        public string PickupPath(int index) {
            if(Ref(index,"ItemPickupAnimationComp")<=0)return null;
            int type=I(header,Obj(index));
            if(type>=0)return null;
            string path=Name(I(header,imports+(-type-1)*28+16));
            return path.StartsWith("/Game/",StringComparison.Ordinal)?Content+path.Substring(6)+".uasset":null;
        }
        public int GrantField(int index)=>Field(index,"ItemsToGrant","MapProperty");
        public List<string> Grants(string type,out string defaultId) {
            defaultId=null;
            var result=new List<string>();
            string target="Default__"+type;
            for(int i=1;i<=count;i++) {
                if(!string.Equals(Name(i),target,StringComparison.OrdinalIgnoreCase))continue;
                defaultId=GuidOf(i);
                int p=GrantField(i);
                if(p>=0)ApplyGrants(p,result);
                break;
            }
            return result;
        }
        // An instance can remove and replace individual entries in the blueprint's item map.
        public void ApplyGrants(int p,List<string> grants) {
            int size=BodyInt(p+16);p+=41;
            if(size<8 || p+(long)size>bodySize)throw new InvalidDataException("物品数据不完整。");
            int end=p+size,removed=BodyInt(p);p+=4;
            if(removed<0 || removed>(size-8)/12)throw new InvalidDataException("物品移除记录不完整。");
            string PathAt(int offset) {
                int key=BodyInt(offset);
                if((uint)key>=names.Length || BodyInt(offset+8)!=0)throw new InvalidDataException("物品路径无效。");
                return names[key];
            }
            for(int j=0;j<removed;j++,p+=12)grants.Remove(PathAt(p));
            int entries=BodyInt(p);p+=4;
            if(entries<0 || entries>(end-p)/16)throw new InvalidDataException("物品发放记录不完整。");
            for(int j=0;j<entries;j++,p+=16) {
                string path=PathAt(p);
                if(BodyInt(p+12)<=0)grants.Remove(path);
                else if(!grants.Contains(path))grants.Add(path);
            }
        }
        public ItemGroup Category() {
            int p=Field(1,"Category","ByteProperty");
            if(p<0 || BodyInt(p+16)!=8)return ItemGroup.None;
            return names[BodyInt(p+33)] switch {
                "ItemCategory::NewEnumerator0"=>ItemGroup.Consumable,
                "ItemCategory::NewEnumerator1"=>ItemGroup.Accessory,
                "ItemCategory::NewEnumerator2"=>ItemGroup.Weapon,
                "ItemCategory::NewEnumerator3"=>ItemGroup.Thrown,
                "ItemCategory::NewEnumerator5"=>ItemGroup.Key,
                "ItemCategory::NewEnumerator7"=>ItemGroup.Treasure,
                _=>ItemGroup.None
            };
        }
        bool Flag(int i,string key) {
            int p=Field(i,key,"BoolProperty");
            return p>=0 && body[p+24]!=0;
        }
        bool CrouchingHand(int root,int parent) {
            int pose=Ref(parent,"AnimToPlay");
            if(pose>=0 || Name(pose)!="Boner_PlacedPose_Terrified_Crouching" ||
               I(header,imports+(-pose-1)*28+24)!=1)return false;
            int p=Field(root,"AttachSocketName","NameProperty");
            return p>=0 && BodyInt(p+16)==8 && ids.TryGetValue("Hand_L",out int hand) && BodyInt(p+25)==hand;
        }
        // Some doors persist the switches instead of the wall. Export order varies by level.
        Dictionary<int,List<string>> WallActivators() {
            var links=new Dictionary<int,List<string>>();
            if(!ids.ContainsKey("ActivatableMode"))return links;
            for(int i=1;i<=count;i++) {
                string field=Name(I(header,Obj(i))) switch {
                    "ActivationTrigger_C" when Flag(i,"OnlyOnce") && Flag(i,"OnlyOnceActivatesOnLoad")=>"ActivationTargets",
                    "DaggerButton_DamageTarget_C" or "DamageTarget_BP_C"=>"ActivationTargets",
                    "AquaLever_00_C" or "MausoLever_00_C" or "SecretWall_C" or
                    "Jigeki_Rune_BP_C" or "Puwema_Rune_BP_C" or "SipehaRune_BP_C" or "Wodaso_Rune_BP_C"=>"ActivatableTargets",
                    "Gargoyle_Switch_C"=>"ThingsToActivate",
                    "LIB_BookRecepticle_BP_C"=>"ActivationTarget",
                    _=>null
                };
                if(field==null)continue;
                string id=GuidOf(i);
                if(id==null)continue;
                int q=Field(i,field,"ArrayProperty");
                if(q<0)continue;
                int n=BodyInt(q+33);
                if(n<1 || n>(BodyInt(q+16)-4)/4)continue;
                for(int k=0;k<n;k++) {
                    int target=BodyInt(q+37+4*k);
                    if(target<=0 || target>count || target==i || Name(I(header,Obj(target)))!="SecretWall_C")continue;
                    if(!links.TryGetValue(target,out var list))links[target]=list=new List<string>();
                    if(!list.Contains(id))list.Add(id);
                }
            }
            return links;
        }
        public IEnumerable<Landmark> Points(Func<Level,int,string,(string title,ItemGroup group,string defaultId)> pickup,Dictionary<string,string> translations,Action<int,Npc> readSpirit) {
            var activators=WallActivators();
            var quests=QuestScenes();
            var loose=new Dictionary<int,Landmark>();
            const string delivery="+ChefCrowDropoffEventComplete",kitchen="+PlayerReachedKitchen";
            int spectralSword=0,secretSword=0,foodPedestal=0;
            var inside=new HashSet<int>();
            var triggered=new HashSet<int>();
            var targets=new HashSet<int>();
            for(int i=1;i<=count;i++) {
                string type=Name(I(header,Obj(i)));
                if(!type.EndsWith("_C",StringComparison.Ordinal))continue;
                // The altars hide their linked pickups and disable collision until forging.
                if(type=="SpectralSwordAltar_C")spectralSword=Ref(i,"SpectralSword");
                if(type=="SecretSword_Altar_BP_C")secretSword=Ref(i,"SecretSwordPickup");
                if(type=="ChefCrowEvent_NPC_C")foodPedestal=Ref(i,"FoodPedestal");
                bool chest=type.Contains("Chest"),secret=type.EndsWith("SecretWall_C",StringComparison.Ordinal);
                // Activation links are independent of export order and the container's position.
                string field=chest?"ActorsToActivateOnOpen":secret?"ActivatableTargets":"ActorsToActivateOnBreak";
                targets.Clear();
                int q=Field(i,field,"ArrayProperty");
                if(q>=0) {
                    int size=BodyInt(q+16),num=BodyInt(q+33);
                    if(size<4 || size>bodySize-q-33 || num<0 || num>(size-4)/4)
                        throw new InvalidDataException("物品触发记录不完整。");
                    for(int k=0;k<num;k++) {
                        int linked=BodyInt(q+37+4*k);
                        if(linked>0 && linked<=count)targets.Add(linked);
                    }
                    triggered.UnionWith(targets);
                }
                var point=new Landmark();
                if(type=="Checkpoint_C") {point.Kind=Kind.Crystal;point.Name="晶石碑";}
                else if(type=="Teleporter_C") {point.Kind=Kind.Gate;point.Name="飞翼祭坛";}
                else if(chest) {point.Kind=Kind.Chest;point.Name="宝箱";}
                else if(secret) {point.Kind=Kind.Secret;point.Name="暗墙";}
                else if((type.Contains("Lift") || type.Contains("Elevator")) &&
                    !type.Contains("Lever") && !type.Contains("Switch") && !type.Contains("Broken")) {point.Kind=Kind.Lift;point.Name="升降机";}
                else if(Name(I(header,Obj(i)+12))=="PersistentLevel") {
                    if(Ref(i,"LookAtPlayerArea")>0 && Ref(i,"InteractBox")>0) {
                        // The kicked scientist is a prop. Its GetInteractInfo always returns false.
                        if(type=="Scientist_Kicked_NPC_C")continue;
                        point=new Npc{Kind=Kind.Npc,Name=Text("name",translations,i)??Text("Name",translations,i)};
                    } else {
                        point.Kind=Kind.Item;
                        var (title,group,defaultId)=pickup(this,i,type);
                        if(title==null)continue;
                        point.Name=title;point.Group=group;point.Id=GuidOf(i,defaultId);
                    }
                    if(point.Name==null)continue;
                } else continue;
                int root=Ref(i,"RootComponent");
                int p=Field(root,"RelativeLocation","StructProperty");
                if(p<0 || BodyInt(p+16)!=12)continue;
                p+=49;
                point.Point=Project(BodyFloat(p),BodyFloat(p+4),BodyFloat(p+8));
                int parent=Ref(root,"AttachParent");
                if(parent!=0) {
                    // A quest scene moves its NPCs, drops and chests together.
                    if(quests.TryGetValue(parent,out var quest) && (point.IsLoot || point is Npc))
                        (point.QuestId,point.Quest,point.AfterQuest)=quest;
                    else if(point.Kind==Kind.Item && CrouchingHand(root,parent)) {
                        // Hand_L in the fixed crouching_0 pose, in cm before the decoy's 1.3 scale.
                        var hand=new V(-7.63537f,65.81439f,105.81339f);
                        var rotation=new Quaternion(.32170557f,.36320377f,-.87426255f,-.01592312f);
                        var local=new V(BodyFloat(p),BodyFloat(p+4),BodyFloat(p+8));
                        var key=(hand+V.Transform(local,rotation))*1.3f;
                        point.Point=Project(key.X,key.Y,key.Z);
                    }
                    else if(point is not Npc)continue;
                    if(Ref(parent,"AttachParent")!=0 ||
                       Field(parent,"RelativeRotation","StructProperty")>=0 || Field(parent,"RelativeScale3D","StructProperty")>=0)continue;
                    int offset=Field(parent,"RelativeLocation","StructProperty");
                    if(offset<0 || BodyInt(offset+16)!=12)continue;
                    offset+=49;
                    point.Point+=Project(BodyFloat(offset),BodyFloat(offset+4),BodyFloat(offset+8));
                }
                if(!Valid(point.Point)) continue;
                if(point is Npc npc) {
                    if(type=="ChefCrowEvent_NPC_C") {
                        npc.Quest=delivery;
                        npc.Ends=kitchen;
                    }
                    npc.IsSpirit=type.Contains("Ghost");
                    if(npc.IsSpirit)readSpirit(i,npc);
                    yield return npc;continue;
                }
                if(point.Kind==Kind.Item) {
                    if(type=="Knight_RustySwordPickup_C")point.Ends="+RustySwordKnightGaveSword";
                    if(point.Id!=null)loose[i]=point;
                    continue;
                }
                if(point.Kind==Kind.Crystal || point.Kind==Kind.Gate) {
                    point.Id=Name(Ref(i,"LocationData")); if (point.Id=="") continue;
                } else {
                    point.Id=GuidOf(i);
                }
                if(point.IsLoot) {
                    if(point.Kind==Kind.Secret && activators.TryGetValue(i,out var switches)) {
                        int required=Field(i,"ActivationCountRequirement","IntProperty");
                        if(Flag(i,"ActivatableMode") && switches.Count==(required<0?1:BodyInt(required+25)))
                            point.Activators=switches;
                    }
                    foreach(int linked in targets) {
                        var (title,group,defaultId)=pickup(this,linked,Name(I(header,Obj(linked))));
                        string id=GuidOf(linked,defaultId);
                        if(title==null || id==null)continue;
                        if(point.Contents==null)point.Contents=new List<Landmark>();
                        point.Contents.Add(new Landmark{Kind=Kind.Item,Name=title,Group=group,Id=id});
                        inside.Add(linked);
                    }
                }
                yield return point;
            }
            foreach(var entry in loose) {
                if(inside.Contains(entry.Key))continue;
                if(!triggered.Contains(entry.Key) && Flag(entry.Key,"RequireActivation"))continue;
                if(entry.Key==spectralSword) {
                    entry.Value.Requires="+SpectralSwordForged";
                    entry.Value.Ends="+SpectralSwordAcquired";
                } else if(entry.Key==secretSword)entry.Value.Requires="+SecretSwordForged";
                else if(entry.Key==foodPedestal) {
                    // Reaching the kitchen first skips the delivery and reveals the same pedestal.
                    entry.Value.Requires=delivery;
                    entry.Value.Alternative=kitchen;
                }
                yield return entry.Value;
            }
        }
    }

}
}
