using System;
using System.Collections.Generic;

namespace QueensMap {
sealed partial class WorldLoader {
    sealed partial class Level {
        string SaveName(int i,string key) {
            int p=Field(i,key,"NameProperty");
            if(p<0 || BodyInt(p+16)!=8)return null;
            int name=BodyInt(p+25);
            return (uint)name<names.Length && names[name]!="None"?"+"+names[name]:null;
        }
        // The manager saves the selected scene index under its GUID. Its named
        // quest flag can change before the level containing the manager loads.
        Dictionary<int,(string id,string flag,bool after)> NpcQuests() {
            var quests=new Dictionary<int,(string,string,bool)>();
            if(!ids.ContainsKey("LookAtPlayerArea") || !ids.ContainsKey("ActorQuestStateManager_C"))return quests;
            for(int i=1;i<=count;i++) {
                if(Name(I(header,Obj(i)))!="ActorQuestStateManager_C")continue;
                int p=Field(i,"States","ArrayProperty");
                if(p<0 || BodyInt(p+16)!=12 || BodyInt(p+33)!=2)continue;
                string id=GuidOf(i),flag=SaveName(i,"StateSaveDataname");
                if(id==null && flag==null)continue;
                for(int k=0;k<2;k++) {
                    int root=Ref(BodyInt(p+37+4*k),"RootComponent");
                    if(root>0)quests[root]=(id,flag,k==1);
                }
            }
            return quests;
        }
        // Talking adds one NPC to the journal. Moving on can dismiss a whole group.
        public void ReadSpirit(IGameAssets pak,int i,Npc npc) {
            int p=Field(i,"GUID","StructProperty");
            if(p>=0 && p<=bodySize-65 && BodyInt(p+16)==16)
                npc.Id=BitConverter.ToString(body,p+49,16);
            string entry=Name(Ref(i,"NPC Data"));
            var source=this;
            int type=I(header,Obj(i));
            // The sailors and knights inherit their mirror condition and shared reward.
            for(int depth=0;depth<2 && type<0;depth++) {
                string name=source.Name(type);
                if(name=="NPC_Ghost_Base_C")break;
                string path=source.Name(I(source.header,source.imports+(-type-1)*28+16));
                if(!path.StartsWith("/Game/NPCs/",StringComparison.Ordinal))break;
                var bp=new Level(pak,Content+path.Substring(6)+".uasset");
                int parent=0;
                for(int j=1;j<=bp.count;j++) {
                    string obj=bp.Name(j);
                    if(obj==name)parent=I(bp.header,bp.Obj(j)+4);
                    if(obj!="Default__"+name)continue;
                    if(entry=="")entry=bp.Name(bp.Ref(j,"NPC Data"));
                    npc.Requires??=bp.SaveName(j,"DataToCheck");
                    npc.Ends??=bp.SaveName(j,"RewardCountNamedData");
                }
                source=bp;type=parent;
            }
            if(entry!="")npc.Journal="@"+entry;
            // Ujji's condition is >= 0. A scene already checks its own quest flag.
            if(npc.Requires=="+UndeadKnightKilled" || npc.Requires==npc.Quest)npc.Requires=null;
        }
    }
}
}
