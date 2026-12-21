-- Copyright (c) 2026 whenix
-- Script ID be46708a92ba5a3fbf3726655302cc32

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

-- The viewer requests only the map hints' state after the two confirmations.
-- Return a bounded, complete set of flags so loading an older save can restore markers.
local folder = os.getenv("LOCALAPPDATA")
local watchPath = folder and (folder .. [[\QueensMap\loot-watch.bin]])
local watch, names, session, length, previousCount, lastMatched
local cooldown, refresh, warned = 0, 0, false
local generation, lastKey, lastSlot = 0, nil, nil
local utils
local terrainTicks, dekanima, terrainWarned = 0, false, false

-- Resolve the player's world, not the first GameInstance (which may be a render world).
local function gameInstance(pawn)
    local instance = UEHelpers.GetGameplayStatics():GetGameInstance(pawn)
    if instance and instance:IsValid() then return instance end
end

local function fromUtility(pawn)
    if not utils or not utils:IsValid() then
        utils = StaticFindObject and StaticFindObject("/Script/QueensDomain.Default__FS_SaveGameUtils")
    end
    if utils and utils:IsValid() then return utils:GetActiveBaseSave(pawn) end
end

local function activeSave(pawn, instance)
    local found, current = pcall(fromUtility, pawn)
    if found and current and current:IsValid() then return current end
    if instance then
        local ok, save = pcall(function() return instance.BaseActiveSave end)
        if ok and save and save:IsValid() then return save end
        local found, current = pcall(function() return instance:GetActiveBaseSave() end)
        if found and current and current:IsValid() then return current end
    end
end

-- FS_GameInstance uses this index when generating a save filename. Only the index and
-- a local generation counter go over the pipe. Never transmit an object address.
local function slotIndex(instance)
    local slot = instance:GetActiveSaveSlotIndex()
    if type(slot) == "number" and slot >= 0 and slot <= 9999 then return math.tointeger(slot) end
end

local function identity(pawn)
    local ok, instance = pcall(gameInstance, pawn)
    if not ok then instance = nil end
    local found, save = pcall(activeSave, pawn, instance)
    if not found then save = nil end
    local key, slot = nil, -2
    if save then
        local known, index = pcall(slotIndex, instance)
        slot = known and index or -1
        local valid, address = pcall(function() return save:GetAddress() end)
        if valid and type(address) == "number" and address ~= 0 then
            key = address
        else
            local named, name = pcall(function() return save:GetFullName() end)
            if named and type(name) == "string" then key = name end
        end
    end
    if slot ~= lastSlot or key ~= lastKey then
        -- A new character can receive its slot later. Keep the provisional session
        -- only when the same valid save object is still active.
        local resolved = lastSlot == -1 and slot >= 0 and type(key) == "number" and key == lastKey
        if not resolved then generation = generation % 0xffffffff + 1 end
        lastKey, lastSlot = key, slot
        previousCount, lastMatched, refresh, cooldown = nil, nil, 0, 0
        terrainTicks, dekanima = 0, false
    end
    return save, slot
end

-- The egg loads the extra level. The dragon's death is a separate event.
local function terrainActive(pawn)
    return utils:GetNamedSaveData(pawn, FName("DekanimaEventState"), {}) > 0
end

local function readWatch(data)
    local n, pos = #data // 16, 1
    if data:sub(1, 4) == "QMN1" then
        n, pos = string.unpack("<I2", data, 5)
    elseif #data % 16 ~= 0 then
        return
    end
    if n < 1 or n > 3056 or #data < pos - 1 + 16*n or #data > pos - 1 + 16*n + 4096 then return end
    local ids, keys = {}, {}
    for i = 1, n do
        ids[data:sub(pos, pos + 15)] = i
        pos = pos + 16
    end
    if pos <= #data and data:byte(-1) ~= 0 then return end
    while pos <= #data do
        local key
        key, pos = string.unpack("z", data, pos)
        if n == 3056 or not key:match("^[@+][%w_]+$") then return end
        n = n + 1
        keys[key:lower()] = n
    end
    return ids, keys, n
end

local function questFlags(save, flags)
    save.NamedSaveData:ForEach(function(key, value)
        local index = names["+" .. key:get():ToString():lower()]
        if index and value:get() > 0 then flags[index] = "\1" end
    end)
end

local function journalFlags(save, flags)
    save.NPCsInJournal:ForEach(function(entry)
        local npc = entry:get()
        if npc and npc:IsValid() then
            local index = names["@" .. npc:GetFName():ToString():lower()]
            if index then flags[index] = "\1" end
        end
    end)
end

local function lootStatus(save)
    local f = io.open(watchPath, "rb")
    if not f then
        session, watch, names, cooldown = nil, nil, nil, 23
        return
    end
    local tag = f:read(16)
    local data = tag ~= session and tag and #tag == 16 and f:read(6 + 3056 * 16 + 4096 + 1)
    f:close()
    if data then
        local ids, keys, size = readWatch(data)
        if not ids then return end
        session, watch, names, length = tag, ids, keys, size
        previousCount, lastMatched, warned = nil, nil, false
    end
    if not session or tag ~= session then return end
    local states = save.SavableActorStates
    local count = #states
    if lastKey and count == previousCount and refresh > 0 then
        refresh = refresh - 1
        return
    end
    local flags, matched = {}, 0
    for i = 1, length do flags[i] = "\0" end
    states:ForEach(function(key, value)
        local id = key:get()
        local index = watch[string.pack("<I4I4I4I4", id.A & 0xffffffff, id.B & 0xffffffff,
            id.C & 0xffffffff, id.D & 0xffffffff)]
        if index then
            local status = value:get()
            if type(status) ~= "number" then error("Unknown actor state format") end
            if status ~= 0 then
                flags[index] = "\1"
                matched = matched + 1
            end
        end
    end)
    if next(names) then
        local quests = pcall(questFlags, save, flags)
        local journal = pcall(journalFlags, save, flags)
        if not quests or not journal then
            -- Unknown keys fall back to the matching save without dropping live loot.
            for key, index in pairs(names) do
                if (key:sub(1, 1) == "@" and not journal) or (key:sub(1, 1) == "+" and not quests) then
                    flags[index] = "\2"
                end
            end
        end
    end
    if lastMatched ~= matched then
        print(string.format("[QueensMap] Live loot ready (%d collected).\n", matched))
        lastMatched = matched
    end
    previousCount, refresh = count, 2
    return session .. table.concat(flags)
end

local function menuOpen(pc, pawn)
    local statics = UEHelpers.GetGameplayStatics()
    if statics:IsGamePaused(pc) then return true end
    -- Item pickups slow the world while the player inspects the item.
    if statics:GetGlobalTimeDilation(pc) < 0.02 and pawn.DoingQuickInteraction ~= true then return true end
    local current = pawn.CurrentGameMenu
    return current and current:IsValid() and current.IsOpen == true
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
    local save, slot = identity(pawn)
    if save and terrainTicks <= 0 then
        local ok, active = pcall(terrainActive, pawn)
        if ok then
            dekanima = active
        elseif not terrainWarned then
            print("[QueensMap] Terrain state unavailable: " .. tostring(active) .. "\n")
            terrainWarned = true
        end
        terrainTicks = 11
    else
        terrainTicks = terrainTicks - 1
    end
    local loot
    if save and watchPath and cooldown <= 0 then
        cooldown = 5
        local ok, result = pcall(lootStatus, save)
        if ok then loot = result
        elseif not warned then
            print("[QueensMap] Live loot unavailable: " .. tostring(result) .. "\n")
            warned = true
        end
    else
        cooldown = cooldown - 1
    end
    local flags = 4 + (valid and shown and 1 or 0) + (loot and 2 or 0) + (dekanima and 8 or 0)
    local packet = string.pack("<ffffBI4i4", p.X, p.Y, p.Z, r.Yaw, flags, generation, slot)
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
print("[QueensMap] 1.5.0 ready. M opens the world map.\n")
