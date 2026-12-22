#pragma once

#include <Mod/CppUserModBase.hpp>
#include <UE4SSRuntime.hpp>
#include <string_view>

// Import only the public entry points used here. The experimental loader ships
// without an import library. CMake pins the MSVC ABI to fc089fb5.
static_assert(sizeof(RC::CppUserModBase) == 192);
namespace RC::Output {
RC_UE4SS_API void send(std::wstring_view);
}
namespace RC::Unreal {
class UClass;
class UFunction;
class FProperty;
class FName {
public:
    RC_UE4SS_API bool Equals(const FName&) const;
    RC_UE4SS_API bool operator==(const wchar_t*);
    RC_UE4SS_API std::wstring ToString();
};
class UObjectBase {
public:
    RC_UE4SS_API FName& GetNamePrivate();
    RC_UE4SS_API bool IsA(UClass*) const;
};
class UObject : public UObjectBase {
public:
    RC_UE4SS_API bool IsUnreachable();
    RC_UE4SS_API UFunction* GetFunctionByNameInChain(const wchar_t*);
    RC_UE4SS_API FProperty* GetPropertyByNameInChain(const wchar_t*);
    RC_UE4SS_API void* GetValuePtrByPropertyNameInChain(const wchar_t*);
    RC_UE4SS_API void ProcessEvent(UFunction*,void*);
};
struct FWeakObjectPtr {
    int32_t index, serial;
    RC_UE4SS_API explicit FWeakObjectPtr(const UObject*);
    RC_UE4SS_API UObject* Get() const;
};
static_assert(sizeof(FWeakObjectPtr)==8);
class UStruct : public UObject {
public:
    RC_UE4SS_API int GetStructureSize() const;
    RC_UE4SS_API FProperty* GetFirstProperty();
};
class UClass : public UStruct {};
class UFunction : public UStruct {
public:
    RC_UE4SS_API unsigned short& GetParmsSize();
    RC_UE4SS_API unsigned char& GetNumParms();
    RC_UE4SS_API unsigned short& GetReturnValueOffset();
    RC_UE4SS_API FProperty* GetReturnProperty();
};
class FFieldClassVariant {
    void* container;
    bool isObject;
};
static_assert(sizeof(FFieldClassVariant)==16);
class FField {
public:
    RC_UE4SS_API bool IsA(const FFieldClassVariant&);
};
class FProperty : public FField {
public:
    RC_UE4SS_API int& GetElementSize();
    RC_UE4SS_API int GetOffset_ForInternal() const;
};
class FObjectPropertyBase : public FProperty {
public:
    RC_UE4SS_API UObject* GetObjectPropertyValue(const void*) const;
};
class FObjectProperty : public FObjectPropertyBase {
public:
    RC_UE4SS_API static FFieldClassVariant StaticClass();
};
class FBoolProperty : public FProperty {
public:
    RC_UE4SS_API static FFieldClassVariant StaticClass();
    RC_UE4SS_API bool GetPropertyValueInContainer(const void*,int);
};
class FIntProperty : public FProperty {
public:
    RC_UE4SS_API static FFieldClassVariant StaticClass();
};
class FNameProperty : public FProperty {
public:
    RC_UE4SS_API static FFieldClassVariant StaticClass();
};
class UScriptStruct;
template<class T> class TObjectPtr { public: T* ptr; };
class FStructProperty : public FProperty {
public:
    RC_UE4SS_API static FFieldClassVariant StaticClass();
    RC_UE4SS_API TObjectPtr<UScriptStruct>& GetStruct();
};
struct FScriptSetLayout {
    int hashNext, hashIndex, size, sparseAlignment, sparseSize;
};
struct FScriptMapLayout {
    int valueOffset;
    FScriptSetLayout set;
};
class FMapProperty : public FProperty {
public:
    RC_UE4SS_API static FFieldClassVariant StaticClass();
    RC_UE4SS_API FProperty*& GetKeyProp();
    RC_UE4SS_API FProperty*& GetValueProp();
    RC_UE4SS_API FScriptMapLayout& GetMapLayout();
};
class FSetProperty : public FProperty {
public:
    RC_UE4SS_API static FFieldClassVariant StaticClass();
    RC_UE4SS_API FProperty*& GetElementProp();
    RC_UE4SS_API FScriptSetLayout& GetSetLayout();
};
class Version {
public:
    RC_UE4SS_API static bool IsEqual(int,int);
};
class FMemory {
public:
    RC_UE4SS_API static void* Malloc(size_t,unsigned);
    RC_UE4SS_API static void Free(void*);
};
RC_UE4SS_API bool IsInGameThread();
namespace UObjectGlobals {
RC_UE4SS_API UObject* StaticFindObject_InternalSlow(UClass*,UObject*,const wchar_t*,bool);
}
namespace Hook {
constexpr uint64_t ERROR_ID = 0;
template<class T> class TCallbackIterationData;
using Event = std::function<void(TCallbackIterationData<void>&,UObject*,UFunction*,void*)>;
struct FCallbackOptions {
    bool bOnce, bReadonly;
    std::wstring OwnerModName, HookName;
};
static_assert(sizeof(FCallbackOptions)==72);
RC_UE4SS_API uint64_t RegisterProcessEventPostCallback(Event,FCallbackOptions);
RC_UE4SS_API bool UnregisterCallback(uint64_t);
}
}
