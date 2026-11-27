-- ==============================================================================
-- Solo Player — editor_launch.lua
-- Launches SoloEditor.exe for the currently playing local clip at current timestamp
-- Integrated with uosc Managed Control Bar Button, hotkeys, and context menu
-- ==============================================================================

local mp = require("mp")
local utils = require("mp.utils")
local msg = require("mp.msg")

local BUTTON_NAME = "editor_launch"

local function find_editor_exe()
    local candidates = {
        mp.command_native({ "expand-path", "~~/../SoloEditor.exe" }),
        "SoloEditor.exe",
    }
    for _, p in ipairs(candidates) do
        if p and p ~= "" then
            local info = utils.file_info(p)
            if info and info.is_file then
                return p
            end
        end
    end
    return nil
end

local function update_uosc_button()
    local path = mp.get_property("path", "")
    local has_file = (path ~= "" and not path:match("^%a+://"))
    local payload = {
        icon = "content_cut",
        active = false,
        command = "script-binding editor_launch/open",
        tooltip = has_file and "Open in Video Editor (Alt+E)" or "Video Editor (Load a local file first)",
    }
    mp.commandv("script-message-to", "uosc", "set-button", BUTTON_NAME, utils.format_json(payload))
end

local function get_absolute_path(p)
    if not p or p == "" then return "" end
    if p:find("^%a:[/\\]") or p:find("^\\\\") then
        return p
    end
    local wd = mp.get_property("working-directory", "")
    if wd and wd ~= "" then
        return utils.join_path(wd, p)
    end
    return p
end

local function open_editor()
    local path = mp.get_property("path", "")
    if not path or path == "" then
        mp.osd_message("Load a video file first to edit.", 2.0)
        return
    end
    if path:match("^https?://") or path:match("^rtsp://") then
        mp.osd_message("Video Editor supports local media files only.", 2.5)
        return
    end

    local editor_exe = find_editor_exe()
    if not editor_exe then
        mp.osd_message("SoloEditor.exe not found next to Solo Player.", 3.0)
        msg.error("SoloEditor.exe could not be located.")
        return
    end

    local abs_path = get_absolute_path(path)
    local pos = mp.get_property_number("time-pos", 0) or 0

    -- Pause playback cleanly while editing
    mp.set_property_bool("pause", true)
    mp.osd_message("Opening in Solo Editor...", 1.5)

    mp.command_native_async({
        name = "subprocess",
        playback_only = false,
        detach = true,
        args = {
            editor_exe,
            abs_path,
            "--start-at",
            string.format("%.3f", pos),
        },
    }, function(success, _, err)
        if not success then
            msg.warn("Failed to launch SoloEditor.exe: " .. tostring(err))
        end
    end)
end

mp.add_key_binding(nil, "open", open_editor)
mp.register_event("file-loaded", update_uosc_button)
mp.add_timeout(0.05, update_uosc_button)
mp.add_timeout(0.2, update_uosc_button)
update_uosc_button()
