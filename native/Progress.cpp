// Copyright (c) 2026 whenix
#include "Progress.hpp"
#include "UE4SS.hpp"
#include <cstring>

namespace qm {
namespace {
using namespace RC::Unreal;

// Optional reflection failures must not detach the current slot or lose loot
// when a game version omits just the journal.
template<class F>
auto optionalRead(F read) noexcept -> decltype(read()) {
    try { return read(); } catch (...) { return {}; }
}

template<class T>
T* typed(FProperty* prop, int bytes) {
    if (!prop || prop->GetElementSize()!=bytes || !prop->IsA(T::StaticClass())) return nullptr;
    return static_cast<T*>(prop);
}

UObject* valid(UObject* object) {
    return object && !object->IsUnreachable() ? object : nullptr;
}

UObject* find(const wchar_t* path) {
    return UObjectGlobals::StaticFindObject_InternalSlow(nullptr,nullptr,path,false);
}

// Only invoke the zero-argument and single world-context object getters.
UObject* getObject(UObject* owner, const wchar_t* name, UObject* world=nullptr) {
    auto fn = owner ? owner->GetFunctionByNameInChain(name) : nullptr;
    const int offset = world ? 8 : 0;
    if (!fn || fn->GetNumParms()!=(world ? 2 : 1) || fn->GetParmsSize()!=offset+8 ||
        fn->GetReturnValueOffset()!=offset || !typed<FObjectProperty>(fn->GetReturnProperty(),8))
        return nullptr;
    if (world) {
        auto input = typed<FObjectProperty>(fn->GetFirstProperty(),8);
        if (!input || input->GetOffset_ForInternal()!=0) return nullptr;
    }
    UObject* args[] = {world,nullptr};
    owner->ProcessEvent(fn,args);
    return valid(args[world ? 1 : 0]);
}

UObject* activeSave(UObject* instance, UObject* pawn) {
    if (auto save = optionalRead([&]{
        static auto utils = find(L"/Script/QueensDomain.Default__FS_SaveGameUtils");
        return getObject(utils,L"GetActiveBaseSave",pawn);
    })) return save;
    if (!instance) return nullptr;
    if (auto p = typed<FObjectProperty>(instance->GetPropertyByNameInChain(L"BaseActiveSave"),8)) {
        auto value = instance->GetValuePtrByPropertyNameInChain(L"BaseActiveSave");
        if (value) if (auto save = valid(p->GetObjectPropertyValue(value))) return save;
    }
    return getObject(instance,L"GetActiveBaseSave");
}

int slotOf(UObject* instance) {
    auto fn = instance ? instance->GetFunctionByNameInChain(L"GetActiveSaveSlotIndex") : nullptr;
    if (!fn || fn->GetNumParms()!=1 || fn->GetParmsSize()!=4 || fn->GetReturnValueOffset()!=0 ||
        !typed<FIntProperty>(fn->GetReturnProperty(),4)) return -1;
    int slot = -1;
    instance->ProcessEvent(fn,&slot);
    return slot>=0 && slot<=9999 ? slot : -1;
}

// UE 4.27 FScriptMap and FScriptSet start with the same sparse array. Its bit
// allocator stores up to four words inline. Skip holes even when the count is unchanged.
struct Entries {
    unsigned char* data;
    int count, capacity;
    uint32_t local[4];
    const uint32_t* heap;
    int bits, maxBits, firstFree, freeCount;

    bool load(void* value, const FScriptSetLayout& layout, int payload, int alignment) {
        if (!value || layout.hashNext!=payload || layout.hashIndex!=payload+4 ||
            layout.size!=payload+8 || layout.sparseSize!=layout.size ||
            layout.sparseAlignment!=alignment) return false;
        std::memcpy(this,value,sizeof(*this));
        return count>=0 && count<=capacity && capacity<=262144 && bits==count &&
               bits<=maxBits && maxBits<=262144 && freeCount>=0 && freeCount<=count &&
               (!count || data) && (heap || bits<=128);
    }
    template<class F>
    bool each(int stride, F visit) const {
        const auto* words = heap ? heap : local;
        int used = 0;
        for (int i=0;i<count;++i) {
            if (!(words[i/32] & (1u<<(i%32)))) continue;
            ++used;
            visit(data+i*stride);
        }
        return used==count-freeCount;
    }
};
static_assert(sizeof(Entries)==56 && offsetof(Entries,heap)==32);
static_assert(sizeof(FScriptSetLayout)==20 && sizeof(FScriptMapLayout)==24);

bool mapEntries(UObject* save, bool named, Entries& entries) {
    const auto field = named ? L"NamedSaveData" : L"SavableActorStates";
    auto map = typed<FMapProperty>(save->GetPropertyByNameInChain(field),80);
    if (!map || !typed<FIntProperty>(map->GetValueProp(),4)) return false;
    if (named) {
        if (!typed<FNameProperty>(map->GetKeyProp(),8)) return false;
    } else {
        auto key = typed<FStructProperty>(map->GetKeyProp(),16);
        static auto guid = find(L"/Script/CoreUObject.Guid");
        if (!guid || !key || static_cast<void*>(key->GetStruct().ptr)!=guid) return false;
    }
    const auto& layout = map->GetMapLayout();
    return layout.valueOffset==(named ? 8 : 16) &&
        entries.load(save->GetValuePtrByPropertyNameInChain(field),layout.set,layout.valueOffset+4,4);
}

int valueAt(const unsigned char* data) {
    int value;
    std::memcpy(&value,data,sizeof(value));
    return value;
}

wchar_t lower(wchar_t c) { return c>=L'A' && c<=L'Z' ? c+32 : c; }
int digit(char c) {
    if (c>='0' && c<='9') return c-'0';
    const auto d = lower(c);
    return d>=L'a' && d<=L'f' ? d-L'a'+10 : -1;
}

}

void LiveProgress::clearFlags() noexcept {
    state.flags.clear();
    state.updated=nextFlags=0;
    prevCount=-1;
    skips=0;
}

bool LiveProgress::watch(std::span<const std::string> keys) {
    clearFlags();
    actors.clear();
    names.clear();
    if (keys.empty() || keys.size()>3056) return false;
    decltype(actors) ids;
    decltype(names) extra;
    size_t bytes=0;
    for (size_t i=0;i<keys.size();++i) {
        const auto& key=keys[i];
        if (key.size()>1 && (key[0]=='@' || key[0]=='+')) {
            if (key.size()>4095 || (bytes+=key.size()+1)>4096) return false;
            std::wstring name(1,key[0]);
            for (size_t j=1;j<key.size();++j) {
                const wchar_t c=lower(key[j]);
                if (!(c>=L'a' && c<=L'z') && !(c>=L'0' && c<=L'9') && c!=L'_') return false;
                name+=c;
            }
            if (!extra.emplace(name,i).second) return false;
        } else {
            // BitConverter order is the raw 16 FGuid bytes, not a GUID string.
            if (key.size()!=47) return false;
            Guid id;
            for (size_t j=0;j<id.size();++j) {
                const int hi=digit(key[j*3]), lo=digit(key[j*3+1]);
                if (hi<0 || lo<0 || (j && key[j*3-1]!='-')) return false;
                id[j]=static_cast<uint8_t>(hi*16+lo);
            }
            if (!ids.emplace(id,i).second) return false;
        }
    }
    if (ids.empty()) return false;
    actors.swap(ids);
    names.swap(extra);
    nextSample=0;
    return true;
}

void LiveProgress::reset() noexcept {
    clearFlags();
    state.slot=-2;
    state.dekanima=false;
    pawnKey=saveKey=nextTerrain=nextSample=0;
}

void LiveProgress::read(UObject* save, uint64_t now, bool consent) {
    std::vector<uint8_t> flags;
    if (consent && !actors.empty() && now>=nextFlags) {
        nextFlags=now+480;
        Entries entries;
        if (optionalRead([&]{return mapEntries(save,false,entries);})) {
            const int count=entries.count-entries.freeCount;
            if (count==prevCount && skips>0) --skips;
            else {
                flags.resize(actors.size()+names.size());
                if (entries.each(28,[&](const unsigned char* pair){
                    if (!valueAt(pair+16)) return;
                    Guid id;
                    std::memcpy(id.data(),pair,id.size());
                    if (auto it=actors.find(id);it!=actors.end()) flags[it->second]=1;
                })) {
                    prevCount=count;
                    skips=2;
                } else flags.clear();
            }
        }
    }
    auto mark = [&](wchar_t prefix, FName& key) {
        std::wstring name(1,prefix);
        for (auto c:key.ToString()) name+=lower(c);
        if (auto it=names.find(name);it!=names.end()) flags[it->second]=1;
    };
    auto unknown = [&](wchar_t prefix) {
        for (const auto& [key,i]:names) if (key[0]==prefix) flags[i]=2;
    };
    const bool quests = !flags.empty() && !names.empty() && names.begin()->first[0]==L'+';
    const bool journal = !flags.empty() && !names.empty() && names.rbegin()->first[0]==L'@';
    if (quests || now>=nextTerrain) {
        nextTerrain=now+960;
        bool active=false;
        if (optionalRead([&]{
            Entries entries;
            return mapEntries(save,true,entries) && entries.each(20,[&](unsigned char* pair){
                auto& name = *reinterpret_cast<FName*>(pair);
                const bool egg = name==L"DekanimaEventState";
                if ((!quests && !egg) || valueAt(pair+8)<=0) return;
                if (egg) active=true;
                if (quests) mark(L'+',name);
            });
        })) state.dekanima=active;
        else if (quests) unknown(L'+');
    }
    if (journal && !optionalRead([&]{
        auto set=typed<FSetProperty>(save->GetPropertyByNameInChain(L"NPCsInJournal"),80);
        auto entry=set ? typed<FObjectProperty>(set->GetElementProp(),8) : nullptr;
        Entries entries;
        return entry && entries.load(save->GetValuePtrByPropertyNameInChain(L"NPCsInJournal"),set->GetSetLayout(),8,8) &&
            entries.each(16,[&](const unsigned char* item){
                if (auto npc=valid(entry->GetObjectPropertyValue(item))) mark(L'@',npc->GetNamePrivate());
            });
    })) unknown(L'@');
    if (!flags.empty()) {
        state.flags.swap(flags);
        state.updated=now;
    }
}

const LiveSample& LiveProgress::sample(UObject* pawn, uint64_t now, bool consent) noexcept {
    if (!pawn) { reset(); return state; }
    if (!consent && !state.flags.empty()) clearFlags();
    if (!state.flags.empty() && now-state.updated>=2000) clearFlags();
    const auto identity=reinterpret_cast<uintptr_t>(pawn);
    if (!due(pawn,now)) return state;
    try {
        static auto statics=find(L"/Script/Engine.Default__GameplayStatics");
        auto instance=optionalRead([&]{return getObject(statics,L"GetGameInstance",pawn);});
        auto save=activeSave(instance,pawn);
        const auto key=reinterpret_cast<uintptr_t>(save);
        const int slot=save ? slotOf(instance) : -2;
        if (!pawnKey || key!=saveKey || slot!=state.slot) {
            // A provisional character may acquire a slot without a new save object.
            if (!(key && key==saveKey && state.slot==-1 && slot>=0)) {
                if (!++state.generation) ++state.generation;
            }
            saveKey=key;
            state.slot=slot;
            state.dekanima=false;
            nextTerrain=0;
            clearFlags();
        }
        pawnKey=identity;
        nextSample=now+80;
        if (save) read(save,now,consent);
    } catch (...) {
        reset();
    }
    return state;
}

}
