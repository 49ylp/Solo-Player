-- ==============================================================================
-- Solo Player — sleep_timer.lua
-- Predefined Sleep Timer (15m, 30m, 45m, 1h, 2h) with uosc Menu, Live Badge & OSD Toast
-- ==============================================================================

local mp = require("mp")
local utils = require("mp.utils")

local MENU_TYPE = "sleep_timer"
local BUTTON_NAME = "sleep_timer"

local PRESETS = {
    { label = "15 Minutes", minutes = 15 },
    { label = "30 Minutes", minutes = 30 },
    { label = "45 Minutes", minutes = 45 },
    { label = "1 Hour",     minutes = 60 },
    { label = "2 Hours",    minutes = 120 },
}

local state = {
    active = false,
    remaining_sec = 0,
    timer = nil,
    menu_open = false,
}

local function format_duration(sec)
    if sec < 0 then sec = 0 end
    local h = math.floor(sec / 3600)
    local m = math.floor((sec % 3600) / 60)
    local s = sec % 60
    if h > 0 then
        return string.format("%dh %02dm %02ds", h, m, s)
    end
    return string.format("%02dm %02ds", m, s)
end

local function format_badge(sec)
    if not state.active or sec <= 0 then return nil end
    if sec >= 3600 then
        return string.format("%dh", math.ceil(sec / 3600))
    elseif sec >= 60 then
        return string.format("%dm", math.ceil(sec / 60))
    else
        return string.format("%ds", sec)
    end
end

local function update_uosc_button()
    local payload = {
        icon = state.active and "bedtime" or "timer",
        active = state.active,
        badge = format_badge(state.remaining_sec),
        command = "script-binding sleep_timer/toggle-menu",
        tooltip = state.active
            and ("Sleep Timer: " .. format_duration(state.remaining_sec))
            or "Sleep Timer",
    }
    mp.commandv("script-message-to", "uosc", "set-button", BUTTON_NAME, utils.format_json(payload))
end

local function build_menu_data()
    local items = {}

    if state.active then
        items[#items + 1] = {
            title = "Active Countdown: " .. format_duration(state.remaining_sec),
            hint = "Quits on 00:00",
            icon = "hourglass_top",
            active = true,
            selectable = false,
            value = { kind = "noop" },
        }
    end

    for _, preset in ipairs(PRESETS) do
        items[#items + 1] = {
            title = preset.label,
            hint = preset.minutes >= 60 and string.format("%dh", preset.minutes / 60) or (preset.minutes .. "m"),
            icon = "schedule",
            value = { kind = "set", minutes = preset.minutes },
        }
    end

    if state.active then
        items[#items + 1] = {
            title = "Add +5 Minutes",
            hint = "+5m",
            icon = "more_time",
            separator = true,
            value = { kind = "add", minutes = 5 },
        }
        items[#items + 1] = {
            title = "Cancel Sleep Timer",
            hint = "Stop",
            icon = "timer_off",
            value = { kind = "cancel" },
        }
    end

    return {
        type = MENU_TYPE,
        title = "Sleep Timer",
        footnote = state.active
            and ("Remaining: " .. format_duration(state.remaining_sec))
            or "Select duration before player quits",
        keep_open = false,
        callback = { mp.get_script_name(), "menu-event" },
        on_close = { "script-message-to", mp.get_script_name(), "menu-closed" },
        items = items,
    }
end

local function open_or_update_menu(force_open)
    local json = utils.format_json(build_menu_data())
    if state.menu_open and not force_open then
        mp.commandv("script-message-to", "uosc", "update-menu", json)
    else
        state.menu_open = true
        mp.commandv("script-message-to", "uosc", "open-menu", json)
    end
end

local function stop_timer(silent)
    if state.timer then
        state.timer:kill()
        state.timer = nil
    end
    state.active = false
    state.remaining_sec = 0
    update_uosc_button()
    if not silent then
        mp.osd_message("Sleep Timer: Cancelled", 2)
    end
end

local function on_tick()
    if not state.active then return end
    state.remaining_sec = state.remaining_sec - 1

    if state.remaining_sec <= 0 then
        stop_timer(true)
        mp.osd_message("Sleep Timer finished — closing mpv", 2)
        mp.command("quit")
        return
    end

    -- Gentle periodic / final countdown toasts
    if state.remaining_sec == 60 then
        mp.osd_message("Sleep Timer: 1 minute remaining", 3)
    elseif state.remaining_sec == 30 then
        mp.osd_message("Sleep Timer: 30 seconds remaining", 3)
    elseif state.remaining_sec <= 10 then
        mp.osd_message(string.format("Sleep Timer: Quitting in %ds...", state.remaining_sec), 1.2)
    elseif state.remaining_sec % 300 == 0 then
        mp.osd_message("Sleep Timer: " .. format_duration(state.remaining_sec) .. " remaining", 2.5)
    end

    update_uosc_button()
    if state.menu_open then
        open_or_update_menu(false)
    end
end

local function start_timer(minutes)
    stop_timer(true)
    state.active = true
    state.remaining_sec = math.floor(minutes * 60)
    state.timer = mp.add_periodic_timer(1, on_tick)
    update_uosc_button()
    mp.osd_message("Sleep Timer set: " .. format_duration(state.remaining_sec), 2.5)
end

local function handle_menu_event(raw_json)
    local event = utils.parse_json(raw_json)
    if type(event) ~= "table" then return end

    if event.type == "close" then
        state.menu_open = false
        return
    end

    if event.type ~= "activate" or type(event.value) ~= "table" then return end
    local val = event.value

    if val.kind == "set" and val.minutes then
        start_timer(val.minutes)
        state.menu_open = false
        mp.commandv("script-message-to", "uosc", "close-menu", MENU_TYPE)
    elseif val.kind == "add" and val.minutes and state.active then
        state.remaining_sec = state.remaining_sec + math.floor(val.minutes * 60)
        update_uosc_button()
        mp.osd_message("Sleep Timer: " .. format_duration(state.remaining_sec), 2.5)
        open_or_update_menu(false)
    elseif val.kind == "cancel" then
        stop_timer(false)
        state.menu_open = false
        mp.commandv("script-message-to", "uosc", "close-menu", MENU_TYPE)
    end
end

local function toggle_menu()
    if state.menu_open then
        state.menu_open = false
        mp.commandv("script-message-to", "uosc", "close-menu", MENU_TYPE)
    else
        open_or_update_menu(true)
    end
end

mp.register_script_message("menu-event", handle_menu_event)
mp.register_script_message("menu-closed", function()
    state.menu_open = false
end)

mp.add_key_binding(nil, "toggle-menu", toggle_menu)
mp.add_key_binding(nil, "cancel", function() stop_timer(false) end)

update_uosc_button()
