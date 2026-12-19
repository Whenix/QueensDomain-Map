import subprocess
import os
from pathlib import Path
import time
from lupa.lua54 import LuaRuntime

pipe = f"QueensMap_Test_{os.getpid()}"
lua = LuaRuntime()
lua.execute("""
local pawn = {
   IsValid = function() return true end,
   K2_GetActorLocation = function() return {X=100,Y=200,Z=300} end
}
local controller = {
   Pawn = pawn,
   IsValid = function() return true end,
   GetControlRotation = function() return {Yaw=90} end
}
package.preload["UEHelpers"] = function()
   return {GetPlayerController=function() return controller end,
           GetGameplayStatics=function() return { IsGamePaused=function()return paused end,GetGlobalTimeDilation=function()return 1 end } end}
end
function LoopInGameThreadWithDelay(ms,fn) tick=fn end
""")
source = Path("Mods/QueensMap/scripts/main.lua").read_text(encoding="utf8")
assert source.count("QueensMap_Position_v2") == 1
lua.execute(source.replace("QueensMap_Position_v2", pipe))
with subprocess.Popen(["test/PipeCheck.exe", pipe, str(os.getpid())]) as server:
    time.sleep(.5)
    for i in range(5):
        lua.globals().tick()
        time.sleep(.08)
    lua.globals().paused=True
    lua.globals().tick()
    assert server.wait(timeout=12)==0
