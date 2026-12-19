import subprocess
import os
from pathlib import Path
import time
from lupa.lua54 import LuaRuntime

pipe = f"QueensMap_Test_{os.getpid()}"
lua = LuaRuntime()
lua.execute(r"""
local pawn = {
   IsValid = function() return true end,
   K2_GetActorLocation = function() return {X=100,Y=200,Z=300} end
}
local controller = {
   Pawn = pawn,
   IsValid = function() return true end,
   GetControlRotation = function() return {Yaw=90} end
}
local oldopen = io.open
local realenv = os.getenv
os.getenv = function(name) if name=="LOCALAPPDATA" then return "Fixture" end return realenv(name) end
io.open = function(path,mode)
    if path == [[Fixture\QueensMap\loot-watch.bin]] then
        if not enabled then return nil end
        return {
            read=function(self,n)
                if n==16 then return string.rep("A",16) end
                return string.pack("<I4I4I4I4",4294967295,2,3,4)..string.rep("Z",16)
            end,
            close=function() end
        }
    end
    return oldopen(path,mode)
end
local states = {
    ForEach = function(self,fn)
        fn({get=function()return {A=7,B=2,C=3,D=4} end},{get=function()error("Read unrelated state")end})
        fn({get=function()return {A=-1,B=2,C=3,D=4} end},{get=function()return 1 end})
    end
}
local current = {IsValid=function()return true end, SavableActorStates=states}
local utils = {IsValid=function()return true end,GetActiveBaseSave=function(self,world)
    assert(world==pawn)
    usedPlayerWorld=true
    return current
end}
function StaticFindObject(path)
    assert(path=="/Script/QueensDomain.Default__FS_SaveGameUtils")
    if not useFallback then return utils end
end
package.preload["UEHelpers"] = function()
   return {GetPlayerController=function() return controller end,
           GetGameplayStatics=function() return { IsGamePaused=function()return paused end,GetGlobalTimeDilation=function()return 1 end,
              GetGameInstance=function(self,world)
                  assert(world==pawn)
                  usedFallback=true
                  return {IsValid=function()return true end,BaseActiveSave=current}
              end } end}
end
function LoopInGameThreadWithDelay(ms,fn) tick=fn end
""")
source = Path("Mods/QueensMap/scripts/main.lua").read_text(encoding="utf8")
assert source.count("QueensMap_Position_v2") == 1
lua.execute(source.replace("QueensMap_Position_v2", pipe))
with subprocess.Popen(["test/PipeCheck.exe", pipe, str(os.getpid())]) as server:
    time.sleep(.5)
    for i in range(14):
        if i==2:
            lua.globals().enabled=True
        if i==10:
            lua.globals().useFallback=True
        lua.globals().tick()
        time.sleep(.08)
    assert lua.globals().usedPlayerWorld and lua.globals().usedFallback
    lua.globals().paused=True
    lua.globals().tick()
    assert server.wait(timeout=12)==0
