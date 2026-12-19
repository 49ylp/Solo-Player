-- ==============================================================================
-- Solo Player — pip_toggle.lua
-- Picture-in-Picture mode: borderless, 20% screen width, bottom-right, always on top
-- Integrated with uosc Managed Control Bar Button
-- ==============================================================================

local mp = require("mp")
local utils = require("mp.utils")

local BUTTON_NAME = "pip_toggle"
local PIP_WIDTH_PCT = 20
local PIP_MARGIN_RIGHT = 24
local PIP_MARGIN_BOTTOM = 56

local pip_active = false
local saved_state = nil

local function update_uosc_button()
    local payload = {
        icon = pip_active and "picture_in_picture" or "picture_in_picture_alt",
        active = pip_active,
        command = "script-binding pip_toggle/toggle",
        tooltip = pip_active and "Exit Picture-in-Picture" or "Picture-in-Picture",
    }
    mp.commandv("script-message-to", "uosc", "set-button", BUTTON_NAME, utils.format_json(payload))
end

local function enter_pip()
    saved_state = {
        fullscreen = mp.get_property_bool("fullscreen", false),
        maximized = mp.get_property_bool("window-maximized", false),
        border = mp.get_property_bool("border", false),
        ontop = mp.get_property_bool("ontop", false),
        autofit = mp.get_property("autofit", ""),
        geometry = mp.get_property("geometry", ""),
    }

    if saved_state.fullscreen then
        mp.set_property_bool("fullscreen", false)
    end
    if saved_state.maximized then
        mp.set_property_bool("window-maximized", false)
    end

    mp.set_property_bool("border", false)
    mp.set_property_bool("ontop", true)

    -- Delay geometry slightly if exiting fullscreen/maximized so Windows DWM settles
    local delay = (saved_state.fullscreen or saved_state.maximized) and 0.08 or 0.0
    mp.add_timeout(delay, function()
        if not pip_active then return end
        mp.set_property("autofit", string.format("%d%%", PIP_WIDTH_PCT))
        mp.set_property("geometry", string.format("%d%%-%d-%d", PIP_WIDTH_PCT, PIP_MARGIN_RIGHT, PIP_MARGIN_BOTTOM))
    end)

    pip_active = true
    update_uosc_button()
    mp.osd_message("Picture-in-Picture: ON", 1.8)
end

local function exit_pip()
    pip_active = false
    if saved_state then
        mp.set_property_bool("ontop", saved_state.ontop)
        mp.set_property_bool("border", saved_state.border)
        mp.set_property("autofit", saved_state.autofit or "")
        mp.set_property("geometry", saved_state.geometry or "")

        if saved_state.maximized then
            mp.set_property_bool("window-maximized", true)
        elseif saved_state.fullscreen then
            mp.set_property_bool("fullscreen", true)
        else
            -- Center window cleanly if no explicit prior geometry existed
            if not saved_state.geometry or saved_state.geometry == "" then
                mp.set_property("geometry", "50%:50%")
            end
        end
        saved_state = nil
    else
        mp.set_property_bool("ontop", false)
        mp.set_property("geometry", "")
    end

    update_uosc_button()
    mp.osd_message("Picture-in-Picture: OFF", 1.8)
end

local function toggle_pip()
    if pip_active then
        exit_pip()
    else
        enter_pip()
    end
end

mp.add_key_binding(nil, "toggle", toggle_pip)
mp.add_key_binding(nil, "enable", function()
    if not pip_active then enter_pip() end
end)
mp.add_key_binding(nil, "disable", function()
    if pip_active then exit_pip() end
end)

update_uosc_button()
