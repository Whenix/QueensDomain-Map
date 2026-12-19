local loaded, UEHelpers = pcall(require, "UEHelpers")
if not loaded then
    print("[QueensMap] Cannot load UEHelpers. Check UE4SS Mods/shared/UEHelpers.\n")
    return
end
local retry = 0

local function startViewer()
    local source = debug and debug.getinfo(1, "S").source or ""
    local folder = source:match("^@(.+)[/\\][Ss]cripts[/\\]main%.lua$")
    if not folder and IterateGameDirectories then
        folder = IterateGameDirectories().Game.Binaries.Win64.__absolute_path .. "\\ue4ss\\Mods\\QueensMap"
    end
    if not folder or folder:find('[%%!"\r\n]') then return false end
    local viewer = folder .. "\\QueensMap.exe"
    local file = io.open(viewer, "rb")
    if not file then return false end
    file:close()
    return os.execute('start "" /b "' .. viewer .. '" --mod')
end

local ok, started = pcall(startViewer)
if not ok or not started then
    print("[QueensMap] Start QueensMap.exe in the mod folder to display the map.\n")
end

local connected, menuError = false, false

local function menuOpen(pc, pawn)
    local statics = UEHelpers.GetGameplayStatics()
    if statics:IsGamePaused(pc) or statics:GetGlobalTimeDilation(pc) < 0.02 then return true end
    local current = pawn.CurrentGameMenu
    return current and current:IsValid() and current.IsOpen == true
end

-- The viewer publishes only the GUIDs of map loot after the two confirmations.
-- Return a bounded, complete set of flags so loading an older save can restore markers.
local folder = os.getenv("LOCALAPPDATA")
local watchPath = folder and (folder .. [[\QueensMap\loot-watch.bin]])
local watch, session, length, previousCount, lastPayload, lastMatched
local cooldown, refresh, warned = 0, 0, false
-- The game's ActiveSaveGetter blueprint calls the save utility with its current world.
-- The first GameInstance can belong to a secondary render world.
local function activeSave(pawn)
    local utils = StaticFindObject("/Script/QueensDomain.Default__FS_SaveGameUtils")
    if utils and utils:IsValid() then
        local ok, save = pcall(function() return utils:GetActiveBaseSave(pawn) end)
        if ok and save and save:IsValid() then return save end
    end
    local instance = UEHelpers.GetGameplayStatics():GetGameInstance(pawn)
    if instance and instance:IsValid() then
        local save = instance.BaseActiveSave
        if save and save:IsValid() then return save end
        local ok, current = pcall(function() return instance:GetActiveBaseSave() end)
        if ok and current and current:IsValid() then return current end
    end
    error("No save for current player world")
end

local function lootStatus(pawn)
    local f = io.open(watchPath, "rb")
    if not f then
        session, watch, lastPayload = nil, nil, nil
        return
    end
    local tag = f:read(16)
    if tag ~= session and tag and #tag == 16 then
        local data = f:read(3056 * 16 + 1)
        if data and #data % 16 == 0 then
            session, watch, length = tag, {}, #data // 16
            for i = 1, length do watch[data:sub(16*i-15,16*i)] = i end
            previousCount, lastPayload, lastMatched, warned = nil, nil, nil, false
        end
    end
    f:close()
    if not session or tag ~= session then return end
    local save = activeSave(pawn)
    local states = save.SavableActorStates
    local count = #states
    if count == previousCount and refresh > 0 then
        refresh = refresh - 1
        return lastPayload
    end
    local flags, matched = {}, 0
    for i = 1, length do flags[i] = "\0" end
    states:ForEach(function(key, value)
        local id = key:get()
        local index = watch[string.pack("<I4I4I4I4", id.A & 0xffffffff, id.B & 0xffffffff,
            id.C & 0xffffffff, id.D & 0xffffffff)]
        if index and value:get() ~= 0 then
            flags[index] = "\1"
            matched = matched + 1
        end
    end)
    if lastMatched ~= matched then
        print(string.format("[QueensMap] Live loot ready (%d collected).\n", matched))
        lastMatched = matched
    end
    previousCount, refresh = count, 3
    lastPayload = session .. table.concat(flags)
    return lastPayload
end

local function sample()
    if os.time() < retry then return end
    local pc = UEHelpers:GetPlayerController()
    if not pc or not pc:IsValid() then return end
    local pawn = pc.Pawn
    if not pawn or not pawn:IsValid() then return end
    local p = pawn:K2_GetActorLocation()
    local r = pc:GetControlRotation()
    if p.X == 0 and p.Y == 0 and p.Z == 0 then return end
    local valid, shown = pcall(menuOpen, pc, pawn)
    if not valid and not menuError then
        print("[QueensMap] Menu check: " .. tostring(shown) .. "\n")
        menuError = true
    end
    local loot
    if watchPath and cooldown <= 0 then
        cooldown = 5
        local ok, result = pcall(lootStatus, pawn)
        if ok then loot = result
        elseif not warned then
            print("[QueensMap] Live loot unavailable: " .. tostring(result) .. "\n")
            warned = true
        end
    else
        cooldown = cooldown - 1
    end
    local flags = (valid and shown and 1 or 0) + (loot and 2 or 0)
    local packet = string.pack("<ffffB", p.X, p.Y, p.Z, r.Yaw, flags)
    if loot then packet = packet .. string.pack("<s2", loot) end
    -- One sample per connection, always smaller than the viewer's pipe buffer.
    local channel = io.open([[\\.\pipe\QueensMap_Position_v2]], "r+b")
    if not channel then
        if not connected then retry = os.time() + 1 end
        connected = false
        return
    end
    local sent = channel:write(packet)
    if not channel:close() or not sent then
        connected = false
    elseif not connected then
        print("[QueensMap] Player and map connected.\n")
        connected = true
    end
end

local reported = false
local function tick()
    local ok, err = pcall(sample)
    if not ok and not reported then
        print("[QueensMap] " .. tostring(err) .. "\n")
        reported = true
    end
end

if LoopInGameThreadWithDelay then
    LoopInGameThreadWithDelay(80, tick)
else
    local busy = false
    LoopAsync(80, function()
        if not busy then
            busy = true
            ExecuteInGameThread(function()
                busy = false
                tick()
            end)
        end
        return false
    end)
end
print("[QueensMap] 1.3.0 ready. M opens the world map.\n")
