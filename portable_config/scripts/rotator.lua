-- ==============================================================================
-- Solo Player — rotator.lua
-- Video rotation control (0° -> 90° -> 180° -> 270° -> 0°)
-- Left-click: Rotate 90° clockwise (Right -> Down -> Left -> Normal)
-- Right-click: Reset back to original orientation (0°)
-- Integrated with uosc Managed Control Bar Button & context menu
-- ==============================================================================

local mp = require("mp")
local utils = require("mp.utils")

local BUTTON_NAME = "rotator"

local function normalize_rotation(deg)
    deg = (deg or 0) % 360
    if deg < 0 then deg = deg + 360 end
    return math.floor(deg + 0.5)
end

local function get_current_rotation()
    local val = mp.get_property_number("video-rotate", 0)
    return normalize_rotation(val)
end

local function update_uosc_button()
    local current = get_current_rotation()
    local is_rotated = (current ~= 0)

    local tooltip_text
    if is_rotated then
        tooltip_text = string.format("Rotate 90° (%d°) | Right-click: Reset", current)
    else
        tooltip_text = "Rotate 90° | Right-click: Reset"
    end

    local payload = {
        icon = "rotate_right",
        active = is_rotated,
        badge = is_rotated and string.format("%d°", current) or nil,
        command = "script-binding rotator/rotate-clockwise",
        secondary_command = "script-binding rotator/reset-rotation",
        tooltip = tooltip_text,
    }

    mp.commandv("script-message-to", "uosc", "set-button", BUTTON_NAME, utils.format_json(payload))
end

local function rotate_clockwise()
    local cur = get_current_rotation()
    local next_rot = (math.floor(cur / 90) * 90 + 90) % 360

    mp.set_property_number("video-rotate", next_rot)

    local direction_label = ""
    if next_rot == 0 then
        direction_label = " (Normal)"
    elseif next_rot == 90 then
        direction_label = " (Right)"
    elseif next_rot == 180 then
        direction_label = " (Down)"
    elseif next_rot == 270 then
        direction_label = " (Left)"
    end

    mp.osd_message(string.format("Rotation: %d°%s", next_rot, direction_label), 1.5)
    update_uosc_button()
end

local function reset_rotation()
    local cur = get_current_rotation()
    if cur == 0 then
        mp.osd_message("Rotation: Normal (0°)", 1.5)
        return
    end

    mp.set_property_number("video-rotate", 0)
    mp.osd_message("Rotation: Reset (0°)", 1.5)
    update_uosc_button()
end

-- Key & Script Bindings
mp.add_key_binding(nil, "rotate-clockwise", rotate_clockwise)
mp.add_key_binding(nil, "reset-rotation", reset_rotation)

-- Observe file changes and rotation property changes
mp.register_event("file-loaded", function()
    update_uosc_button()
end)

mp.observe_property("video-rotate", "number", function(_, _)
    update_uosc_button()
end)

-- Initial registration
update_uosc_button()
