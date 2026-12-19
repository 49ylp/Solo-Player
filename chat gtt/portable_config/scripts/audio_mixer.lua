-- ==============================================================================
-- Solo Player — audio_mixer.lua
-- Multi-track real-time audio mixer using FFmpeg lavfi-complex (amix + volume)
-- Syncs track metadata & levels with uosc's native AudioMixer popover element
-- ==============================================================================

local mp = require("mp")
local msg = require("mp.msg")
local utils = require("mp.utils")

local BUTTON_NAME = "audio_mixer"
local DEBOUNCE_SEC = 0.08
local PROFILE_SAVE_DEBOUNCE_SEC = 0.25
local MAX_SAVED_PROFILES = 200
local GLOBAL_PROFILE_KEY = "__global_mix__"
local VOL_MIN = 0.00
local VOL_MAX = 1.00
local PROFILES_FILE = mp.command_native({ "expand-path", "~~/script-opts/audio_mixer_profiles.json" })

local GENERIC_HANDLERS = {
    soundhandler = true,
    ["core media audio"] = true,
    ["gpac iso audio handler"] = true,
    ["bento4 sound handler"] = true,
    ["iso media file produced by google inc."] = true,
}

local state = {
    tracks = {},
    track_cfg = {},       -- [id] = { enabled = bool, volume = number (0..1) }
    known_ids = {},
    initialized = false,
    mixer_active = false,
    panel_open = false,
    applying_aid = false,
    apply_timer = nil,
    profile_save_timer = nil,
    profiles = {},
    current_path = nil,
    last_path = nil,
    last_playlist_set = {},
    last_snapshot = nil,
    pending_restore = nil,
}

local function clamp(val, min_v, max_v)
    if val < min_v then return min_v end
    if val > max_v then return max_v end
    return val
end

local function round2(val)
    return math.floor(val * 100 + 0.5) / 100
end

local function normalize_path(path)
    if type(path) ~= "string" or path == "" then return nil end
    if path:match("^[%a][%w+.-]*://") then
        return path
    end
    local cwd = mp.get_property("working-directory") or ""
    local joined = path
    if not path:match("^[/\\]") and not path:match("^%a:[/\\]") and cwd ~= "" then
        joined = utils.join_path(cwd, path)
    end
    return joined:gsub("/", "\\"):lower()
end

local function build_playlist_set(playlist)
    local set = {}
    if type(playlist) ~= "table" then return set end
    for _, entry in ipairs(playlist) do
        local key = normalize_path(entry.filename)
        if key then set[key] = true end
    end
    return set
end

local function load_profiles()
    state.profiles = {}
    if not PROFILES_FILE then return end
    local f = io.open(PROFILES_FILE, "r")
    if not f then return end
    local raw = f:read("*a")
    f:close()
    local parsed = raw and raw ~= "" and utils.parse_json(raw) or nil
    if type(parsed) == "table" then
        state.profiles = parsed
    end
end

local function prune_profiles()
    local keys = {}
    for k, v in pairs(state.profiles) do
        if k ~= GLOBAL_PROFILE_KEY then
            keys[#keys + 1] = { key = k, ts = type(v) == "table" and (tonumber(v.updated_at) or 0) or 0 }
        end
    end
    if #keys <= MAX_SAVED_PROFILES then return end
    table.sort(keys, function(a, b) return a.ts > b.ts end)
    for i = MAX_SAVED_PROFILES + 1, #keys do
        state.profiles[keys[i].key] = nil
    end
end

local function write_profiles_now()
    if state.profile_save_timer then
        state.profile_save_timer:kill()
        state.profile_save_timer = nil
    end
    if not PROFILES_FILE then return end
    prune_profiles()
    local f, err = io.open(PROFILES_FILE, "w")
    if not f then
        msg.warn("Failed to save audio mixer profiles: " .. tostring(err))
        return
    end
    local payload = next(state.profiles) ~= nil and utils.format_json(state.profiles) or "{}"
    f:write(payload or "{}")
    f:close()
end

local function schedule_profiles_write(immediate)
    if state.profile_save_timer then
        state.profile_save_timer:kill()
        state.profile_save_timer = nil
    end
    if immediate then
        write_profiles_now()
    else
        state.profile_save_timer = mp.add_timeout(PROFILE_SAVE_DEBOUNCE_SEC, write_profiles_now)
    end
end

local function get_track_display_name(t)
    if type(t.title) == "string" and t.title ~= "" then
        return t.title
    end

    if type(t.metadata) == "table" then
        for _, key in ipairs({ "title", "TITLE", "Title", "name", "NAME", "Name", "handler_name", "HANDLER_NAME" }) do
            local val = t.metadata[key]
            if type(val) == "string" and val ~= "" then
                local is_handler = (key == "handler_name" or key == "HANDLER_NAME")
                if not (is_handler and GENERIC_HANDLERS[val:lower()]) then
                    return val
                end
            end
        end
    end

    if type(t["external-filename"]) == "string" and t["external-filename"] ~= "" then
        local fname = t["external-filename"]:match("([^/\\]+)$") or t["external-filename"]
        return fname:gsub("%.[^%.]+$", "")
    end

    if type(t.lang) == "string" and t.lang ~= "" then
        return string.upper(t.lang)
    end

    return "Audio Track"
end

local function get_active_tracks()
    local active = {}
    for _, t in ipairs(state.tracks) do
        local cfg = state.track_cfg[t.id]
        if cfg and cfg.enabled then
            active[#active + 1] = {
                id = t.id,
                volume = cfg.volume,
            }
        end
    end
    return active
end

local function publish_tracks_ui()
    local list = {}
    for _, t in ipairs(state.tracks) do
        local cfg = state.track_cfg[t.id] or { enabled = false, volume = 1.0 }
        list[#list + 1] = {
            id = t.id,
            name = get_track_display_name(t),
            enabled = cfg.enabled == true,
            volume = cfg.volume,
            external = t.external == true,
        }
    end
    mp.set_property_native("user-data/audio_mixer/tracks", list)
end

local function update_uosc_button()
    local active = get_active_tracks()
    local badge = nil
    if #active > 1 then
        badge = tostring(#active)
    elseif #active == 0 and #state.tracks > 0 then
        badge = "0"
    end

    local icon = "volume_up"
    if #active == 0 and #state.tracks > 0 then
        icon = "volume_off"
    elseif #active > 1 then
        icon = "graphic_eq"
    end

    local payload = {
        icon = icon,
        active = state.panel_open or state.mixer_active or (#active > 1),
        badge = badge,
        command = "script-binding audio_mixer/toggle-menu",
        tooltip = #active > 1
            and string.format("Audio Mixer (%d tracks)", #active)
            or "Audio Mixer",
    }
    mp.commandv("script-message-to", "uosc", "set-button", BUTTON_NAME, utils.format_json(payload))
end

local function apply_routing_now()
    if state.apply_timer then
        state.apply_timer:kill()
        state.apply_timer = nil
    end

    if #state.tracks == 0 then
        state.mixer_active = false
        update_uosc_button()
        return
    end

    local active = get_active_tracks()
    state.applying_aid = true

    if #active == 0 then
        mp.set_property("lavfi-complex", "")
        mp.set_property("aid", "no")
        state.mixer_active = true
    elseif #active == 1 and math.abs(active[1].volume - 1.0) < 0.005 then
        mp.set_property("lavfi-complex", "")
        mp.set_property_number("aid", active[1].id)
        state.mixer_active = false
    elseif #active == 1 then
        mp.set_property("aid", "no")
        local graph = string.format("[aid%d]volume=%.2f[ao]", active[1].id, active[1].volume)
        mp.set_property("lavfi-complex", graph)
        state.mixer_active = true
    else
        mp.set_property("aid", "no")
        local parts = {}
        local pads = {}
        for i, item in ipairs(active) do
            local pad = "a" .. i
            parts[#parts + 1] = string.format("[aid%d]volume=%.2f[%s]", item.id, item.volume, pad)
            pads[#pads + 1] = "[" .. pad .. "]"
        end
        parts[#parts + 1] = string.format(
            "%samix=inputs=%d:duration=longest:dropout_transition=0:normalize=0[ao]",
            table.concat(pads),
            #active
        )
        local graph = table.concat(parts, ";")
        msg.verbose("Applying lavfi-complex: " .. graph)
        mp.set_property("lavfi-complex", graph)
        state.mixer_active = true
    end

    mp.add_timeout(0.05, function()
        state.applying_aid = false
    end)
    update_uosc_button()
end

local function schedule_routing(immediate)
    if state.apply_timer then
        state.apply_timer:kill()
        state.apply_timer = nil
    end
    if immediate then
        apply_routing_now()
    else
        state.apply_timer = mp.add_timeout(DEBOUNCE_SEC, apply_routing_now)
    end
end

local function make_snapshot()
    if #state.tracks == 0 then return nil end
    local by_id = {}
    local by_index = {}
    local by_name = {}
    local has_any_enabled = false

    for idx, t in ipairs(state.tracks) do
        local cfg = state.track_cfg[t.id]
        if cfg then
            local name = get_track_display_name(t)
            local entry = {
                id = t.id,
                index = idx,
                name = name,
                enabled = cfg.enabled == true,
                volume = cfg.volume,
                external = t.external == true,
            }
            by_id[tostring(t.id)] = entry
            by_index[idx] = entry
            if name ~= "Audio Track" and not by_name[name] then
                by_name[name] = entry
            end
            if cfg.enabled then has_any_enabled = true end
        end
    end

    return {
        by_id = by_id,
        by_index = by_index,
        by_name = by_name,
        all_muted = not has_any_enabled,
        updated_at = os.time(),
    }
end

local function save_current_profile(immediate)
    local snap = make_snapshot()
    if not snap then return end
    state.last_snapshot = snap
    state.profiles[GLOBAL_PROFILE_KEY] = snap
    if state.current_path then
        state.profiles[state.current_path] = snap
    end
    schedule_profiles_write(immediate)
end

local function clear_current_profile()
    state.profiles[GLOBAL_PROFILE_KEY] = nil
    if state.current_path then
        state.profiles[state.current_path] = nil
    end
    schedule_profiles_write(true)
end

local function apply_pending_restore(audio_tracks)
    local restore = state.pending_restore
    if not restore or #audio_tracks == 0 then return end

    local mode = restore.mode or "default"
    local data = restore.data or nil
    local used_name = {}
    local has_enabled = false

    for idx, t in ipairs(audio_tracks) do
        local enabled = false
        local volume = 1.0

        if mode == "snapshot" or mode == "profile" then
            local entry = data and (
                (data.by_id and data.by_id[tostring(t.id)])
                or (data.by_index and data.by_index[idx])
            )
            if entry then
                enabled = entry.enabled == true
                volume = round2(clamp(tonumber(entry.volume) or 1.0, VOL_MIN, VOL_MAX))
            end
        elseif mode == "inherit" then
            local name = get_track_display_name(t)
            local entry = nil
            if data and data.by_name and name ~= "Audio Track" and data.by_name[name] and not used_name[name] then
                entry = data.by_name[name]
                used_name[name] = true
            elseif data and data.by_index and data.by_index[idx] then
                entry = data.by_index[idx]
            end
            if entry then
                enabled = entry.enabled == true
                volume = round2(clamp(tonumber(entry.volume) or 1.0, VOL_MIN, VOL_MAX))
            end
        else
            enabled = (idx == 1)
            volume = 1.0
        end

        if enabled then has_enabled = true end
        state.track_cfg[t.id] = {
            enabled = enabled,
            volume = volume,
        }
        state.known_ids[t.id] = true
    end

    if not has_enabled and not (data and data.all_muted) then
        local first_id = audio_tracks[1].id
        state.track_cfg[first_id].enabled = true
        state.track_cfg[first_id].volume = 1.0
    end

    local active = {}
    local selected_id = nil
    for _, t in ipairs(audio_tracks) do
        if t.selected then selected_id = t.id end
        local cfg = state.track_cfg[t.id]
        if cfg and cfg.enabled then
            active[#active + 1] = { id = t.id, volume = cfg.volume }
        end
    end

    local needs_routing = (#active ~= 1)
        or (math.abs(active[1].volume - 1.0) >= 0.005)
        or (active[1].id ~= selected_id)
    if needs_routing then
        schedule_routing(true)
    else
        state.mixer_active = false
    end
end

local function sync_track_list(_, track_list)
    if type(track_list) ~= "table" then return end

    local audio_tracks = {}
    local present_ids = {}
    local newly_added_external = {}

    for _, t in ipairs(track_list) do
        if t.type == "audio" then
            audio_tracks[#audio_tracks + 1] = t
            present_ids[t.id] = true
        end
    end

    if #audio_tracks > 0 and state.pending_restore then
        state.tracks = audio_tracks
        apply_pending_restore(audio_tracks)
        state.initialized = true
        publish_tracks_ui()
        update_uosc_button()
        return
    end

    for _, t in ipairs(audio_tracks) do
        if not state.track_cfg[t.id] then
            local is_new_external = state.initialized and t.external == true and not state.known_ids[t.id]
            state.track_cfg[t.id] = {
                enabled = (not state.initialized and t.selected == true) or (state.mixer_active and is_new_external),
                volume = 1.0,
            }
            if is_new_external then
                newly_added_external[#newly_added_external + 1] = t
            end
        elseif not state.mixer_active and not state.applying_aid then
            state.track_cfg[t.id].enabled = (t.selected == true)
        end
        state.known_ids[t.id] = true
    end

    for id, _ in pairs(state.track_cfg) do
        if not present_ids[id] then
            state.track_cfg[id] = nil
            state.known_ids[id] = nil
        end
    end

    state.tracks = audio_tracks

    if not state.initialized and #audio_tracks > 0 then
        state.initialized = true
    end

    if #newly_added_external > 0 then
        local name = get_track_display_name(newly_added_external[1])
        if state.mixer_active then
            schedule_routing(true)
            save_current_profile(true)
            mp.osd_message("Added to mix: " .. name, 2.5)
        else
            mp.osd_message("Added audio: " .. name, 2.5)
        end
    end

    publish_tracks_ui()
    update_uosc_button()
end

mp.register_script_message("toggle-track", function(id_str)
    local id = tonumber(id_str)
    if not id or not state.track_cfg[id] then return end
    state.track_cfg[id].enabled = not state.track_cfg[id].enabled
    save_current_profile(true)
    publish_tracks_ui()
    schedule_routing(true)
end)

mp.register_script_message("set-volume", function(id_str, vol_str, immediate_str)
    local id = tonumber(id_str)
    local vol = tonumber(vol_str)
    if not id or not vol or not state.track_cfg[id] then return end
    local cfg = state.track_cfg[id]
    cfg.volume = round2(clamp(vol, VOL_MIN, VOL_MAX))
    if not cfg.enabled and cfg.volume > 0 then
        cfg.enabled = true
    end
    local immediate = (immediate_str == "1")
    save_current_profile(immediate)
    publish_tracks_ui()
    schedule_routing(immediate)
end)

mp.register_script_message("reset-all", function()
    local first_id = state.tracks[1] and state.tracks[1].id or nil
    for _, t in ipairs(state.tracks) do
        state.track_cfg[t.id] = {
            enabled = (t.id == first_id),
            volume = 1.0,
        }
    end
    clear_current_profile()
    state.last_snapshot = make_snapshot()
    publish_tracks_ui()
    schedule_routing(true)
    mp.osd_message("Audio Mixer: Reset to 100%", 1.8)
end)

mp.observe_property("user-data/audio_mixer/open", "bool", function(_, is_open)
    state.panel_open = (is_open == true)
    update_uosc_button()
end)

mp.register_event("start-file", function()
    if state.apply_timer then
        state.apply_timer:kill()
        state.apply_timer = nil
    end

    if #state.tracks > 0 then
        state.last_snapshot = make_snapshot()
    end

    local new_path = normalize_path(mp.get_property("path"))
    local is_same_file = (new_path ~= nil and new_path == state.last_path)
    local has_saved = (new_path ~= nil and state.profiles[new_path] ~= nil)
    local global_mix = state.profiles[GLOBAL_PROFILE_KEY] or state.last_snapshot

    if is_same_file and state.last_snapshot then
        state.pending_restore = { mode = "snapshot", data = state.last_snapshot }
    elseif has_saved then
        state.pending_restore = { mode = "profile", data = state.profiles[new_path] }
    elseif global_mix then
        state.pending_restore = { mode = "inherit", data = global_mix }
    else
        state.pending_restore = { mode = "default" }
    end

    local was_mixer = state.mixer_active or (mp.get_property("aid") == "no")
    state.current_path = new_path
    state.tracks = {}
    state.track_cfg = {}
    state.known_ids = {}
    state.initialized = false
    state.mixer_active = false
    mp.set_property("lavfi-complex", "")
    if was_mixer then
        mp.set_property("aid", "auto")
    end
    publish_tracks_ui()
    update_uosc_button()
end)

mp.register_event("file-loaded", function()
    state.initialized = true
    state.last_path = state.current_path or normalize_path(mp.get_property("path"))
    state.last_playlist_set = build_playlist_set(mp.get_property_native("playlist"))
    if state.pending_restore and #state.tracks > 0 then
        apply_pending_restore(state.tracks)
    end
    state.pending_restore = nil
    publish_tracks_ui()
    update_uosc_button()
end)

mp.register_event("shutdown", function()
    if state.profile_save_timer then
        write_profiles_now()
    end
end)

mp.observe_property("track-list", "native", sync_track_list)
mp.observe_property("aid", "native", function(_, aid)
    if state.applying_aid or state.mixer_active then return end
    for _, t in ipairs(state.tracks) do
        if state.track_cfg[t.id] then
            state.track_cfg[t.id].enabled = (t.id == aid)
        end
    end
    publish_tracks_ui()
    update_uosc_button()
end)

mp.add_key_binding(nil, "toggle-menu", function()
    mp.commandv("script-message-to", "uosc", "toggle-audio-mixer")
end)
mp.add_key_binding(nil, "open-menu", function()
    mp.commandv("script-message-to", "uosc", "open-audio-mixer")
end)
mp.add_key_binding(nil, "close-menu", function()
    mp.commandv("script-message-to", "uosc", "close-audio-mixer")
end)

load_profiles()
publish_tracks_ui()
update_uosc_button()
