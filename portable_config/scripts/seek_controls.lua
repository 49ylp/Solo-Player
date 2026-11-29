-- ==============================================================================
-- Solo Player — seek_controls.lua
-- Configurable Seek Controls (5s, 10s, 15s, 20s, 25s, 30s, 60s)
-- Frame-by-Frame Stepping Controls (Backward / Forward)
-- Left-click: Seek by selected step / Step 1 frame
-- Right-click (Seek buttons): Open context menu to choose step duration
-- ==============================================================================

local mp = require("mp")
local utils = require("mp.utils")
local msg = require("mp.msg")

local ALLOWED_STEPS = { 5, 10, 15, 20, 25, 30, 60 }
local DEFAULT_STEP = 5

local state_file = mp.command_native({"expand-path", "~~/script-opts/seek_step.json"})
local current_step = DEFAULT_STEP
local menu_is_open = false

local function load_saved_step()
    if not state_file then return DEFAULT_STEP end
    local f = io.open(state_file, "r")
    if not f then return DEFAULT_STEP end
    local raw = f:read("*a")
    f:close()
    local parsed = raw and raw ~= "" and utils.parse_json(raw) or nil
    if type(parsed) == "table" and type(parsed.step) == "number" then
        local s = math.floor(parsed.step)
        for _, v in ipairs(ALLOWED_STEPS) do
            if v == s then return s end
        end
    end
    return DEFAULT_STEP
end

local function save_step(s)
    if not state_file then return end
    local f, err = io.open(state_file, "w")
    if not f then
        msg.warn("Failed to save seek step: " .. tostring(err))
        return
    end
    f:write(utils.format_json({ step = s }))
    f:close()
end

local function get_seek_icons(step)
    if step == 5 then
        return "replay_5", "forward_5", nil
    elseif step == 10 then
        return "replay_10", "forward_10", nil
    elseif step == 30 then
        return "replay_30", "forward_30", nil
    else
        return "replay", "rotate_right", tostring(step)
    end
end

local function update_seek_buttons()
    local step_str = tostring(current_step) .. "s"
    local back_icon, fwd_icon, center_num = get_seek_icons(current_step)

    -- Seek Backward Button (Circular arrow with seconds number)
    local back_payload = {
        icon = back_icon,
        center_text = center_num,
        command = "script-binding seek_controls/seek-backward",
        secondary_command = "script-binding seek_controls/open-menu",
        tooltip = string.format("Seek Backward (%s) | Right-click: Change Step", step_str),
    }
    mp.commandv("script-message-to", "uosc", "set-button", "seek_back", utils.format_json(back_payload))

    -- Seek Forward Button (Circular arrow with seconds number)
    local fwd_payload = {
        icon = fwd_icon,
        center_text = center_num,
        command = "script-binding seek_controls/seek-forward",
        secondary_command = "script-binding seek_controls/open-menu",
        tooltip = string.format("Seek Forward (%s) | Right-click: Change Step", step_str),
    }
    mp.commandv("script-message-to", "uosc", "set-button", "seek_forward", utils.format_json(fwd_payload))
end

local function update_frame_buttons()
    -- Frame Backward Button
    local back_payload = {
        icon = "skip_previous",
        command = "frame-back-step",
        tooltip = "Previous Frame (Step Back)",
    }
    mp.commandv("script-message-to", "uosc", "set-button", "frame_back", utils.format_json(back_payload))

    -- Frame Forward Button
    local fwd_payload = {
        icon = "skip_next",
        command = "frame-step",
        tooltip = "Next Frame (Step Forward)",
    }
    mp.commandv("script-message-to", "uosc", "set-button", "frame_forward", utils.format_json(fwd_payload))
end

local function update_all_buttons()
    update_seek_buttons()
    update_frame_buttons()
end

-- --- Seek Actions ---
local function seek_backward()
    mp.commandv("seek", -current_step, "relative+exact")
    mp.osd_message(string.format("Seek: -%ds", current_step), 1.0)
end

local function seek_forward()
    mp.commandv("seek", current_step, "relative+exact")
    mp.osd_message(string.format("Seek: +%ds", current_step), 1.0)
end

-- --- Context Menu for Selecting Step ---
local function open_step_menu()
    if menu_is_open then
        mp.commandv("script-message-to", "uosc", "close-menu", "seek_step_menu")
        menu_is_open = false
        return
    end

    local items = {}
    for _, s in ipairs(ALLOWED_STEPS) do
        local is_active = (s == current_step)
        local label = string.format("%d seconds", s)
        if s == 60 then
            label = "60 seconds (1 minute)"
        end
        local item_icon = is_active and "check" or (s == 5 and "forward_5" or (s == 10 and "forward_10" or (s == 30 and "forward_30" or "rotate_right")))
        items[#items + 1] = {
            title = label,
            hint = is_active and "Active" or nil,
            icon = item_icon,
            active = is_active,
            value = string.format("script-message-to seek_controls set-step %d", s),
        }
    end

    local menu_data = {
        type = "seek_step_menu",
        title = "Seek Step Duration",
        footnote = "Select seek jump duration in seconds",
        on_close = "script-message-to seek_controls menu-closed",
        items = items,
    }

    mp.commandv("script-message-to", "uosc", "open-menu", utils.format_json(menu_data))
    menu_is_open = true
end

local function set_step_from_msg(arg)
    local s = tonumber(arg)
    if not s then return end

    local valid = false
    for _, v in ipairs(ALLOWED_STEPS) do
        if v == s then
            valid = true
            break
        end
    end
    if not valid then return end

    current_step = s
    save_step(s)
    update_seek_buttons()
    menu_is_open = false
    mp.commandv("script-message-to", "uosc", "close-menu", "seek_step_menu")
    mp.osd_message(string.format("Seek Step: %ds", current_step), 1.5)
end

-- Script Messages
mp.register_script_message("set-step", set_step_from_msg)
mp.register_script_message("menu-closed", function()
    menu_is_open = false
end)
mp.register_script_message("open-menu", open_step_menu)

-- Key & Script Bindings
mp.add_key_binding(nil, "seek-backward", seek_backward)
mp.add_key_binding(nil, "seek-forward", seek_forward)
mp.add_key_binding(nil, "open-menu", open_step_menu)
mp.add_key_binding(nil, "frame-back", function() mp.command("frame-back-step") end)
mp.add_key_binding(nil, "frame-forward", function() mp.command("frame-step") end)

-- Lifecycle
current_step = load_saved_step()

mp.register_event("file-loaded", update_all_buttons)
mp.add_timeout(0.05, update_all_buttons)
mp.add_timeout(0.2, update_all_buttons)
update_all_buttons()
