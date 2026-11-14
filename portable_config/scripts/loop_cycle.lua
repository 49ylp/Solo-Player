-- ==============================================================================
-- Solo Player — loop_cycle.lua
-- Single uosc button cycling: Off -> Loop Playlist -> Loop Current File (1) -> Off
-- ==============================================================================

local mp = require("mp")
local utils = require("mp.utils")

local BUTTON_NAME = "loop_cycle"

local function get_mode()
    local loop_file = mp.get_property("loop-file", "no")
    local loop_playlist = mp.get_property("loop-playlist", "no")
    if loop_file ~= "no" and loop_file ~= "false" then
        return "file"
    elseif loop_playlist ~= "no" and loop_playlist ~= "false" then
        return "playlist"
    end
    return "off"
end

local function update_uosc_button()
    local mode = get_mode()
    local payload
    if mode == "playlist" then
        payload = {
            icon = "repeat",
            active = true,
            command = "script-binding loop_cycle/cycle",
            tooltip = "Loop: Playlist",
        }
    elseif mode == "file" then
        payload = {
            icon = "repeat_one",
            active = true,
            command = "script-binding loop_cycle/cycle",
            tooltip = "Loop: Current Video",
        }
    else
        payload = {
            icon = "repeat",
            active = false,
            command = "script-binding loop_cycle/cycle",
            tooltip = "Loop: Off",
        }
    end
    mp.commandv("script-message-to", "uosc", "set-button", BUTTON_NAME, utils.format_json(payload))
end

local function cycle_loop()
    local mode = get_mode()
    if mode == "off" then
        mp.set_property("loop-file", "no")
        mp.set_property("loop-playlist", "inf")
        mp.osd_message("Loop: Playlist", 1.5)
    elseif mode == "playlist" then
        mp.set_property("loop-playlist", "no")
        mp.set_property("loop-file", "inf")
        mp.osd_message("Loop: Current Video", 1.5)
    else
        mp.set_property("loop-file", "no")
        mp.set_property("loop-playlist", "no")
        mp.osd_message("Loop: Off", 1.5)
    end
    update_uosc_button()
end

mp.observe_property("loop-file", "string", update_uosc_button)
mp.observe_property("loop-playlist", "string", update_uosc_button)
mp.add_key_binding(nil, "cycle", cycle_loop)

update_uosc_button()
