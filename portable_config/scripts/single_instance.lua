-- ==============================================================================
-- Solo Player — single_instance.lua
-- Single-instance management via Windows Named Pipe IPC
-- When opening a new video file:
-- 1. If Solo Player is already running: sends the new file to the active window
--    replacing the previous clip, unminimizes/focuses it, and immediately quits.
-- 2. If no instance is running: acts as the primary instance and creates the IPC pipe.
-- ==============================================================================

local mp = require("mp")
local utils = require("mp.utils")
local msg = require("mp.msg")

local PIPE_PATH = [[\\.\pipe\soloplayer-ipc]]

local function escape_json(s)
    if not s then return "" end
    return (s:gsub("\\", "\\\\"):gsub("\"", "\\\""):gsub("\n", "\\n"):gsub("\r", "\\r"))
end

local function get_absolute_path(p)
    if not p or p == "" then return "" end
    -- If already absolute (starts with drive letter, UNC path, or URI scheme)
    if p:find("^%a+://") or p:find("^\\\\") or p:find("^%a:[/\\]") then
        return p
    end
    local wd = mp.get_property("working-directory", "")
    if wd and wd ~= "" and not (p:find("^%a:[/\\]") or p:find("^[/\\]")) then
        return utils.join_path(wd, p)
    end
    return p
end

local function handle_secondary_instance()
    -- Attempt to open the IPC pipe as a client
    local f = io.open(PIPE_PATH, "w")
    if not f then
        return false
    end

    -- Secondary instance detected
    msg.info("Existing Solo Player instance detected. Forwarding playback...")

    local playlist = mp.get_property_native("playlist", {})
    if playlist and #playlist > 0 then
        for i, item in ipairs(playlist) do
            local abs = get_absolute_path(item.filename)
            local mode = (i == 1) and "replace" or "append"
            local cmd = string.format('{"command": ["loadfile", "%s", "%s"]}\n', escape_json(abs), mode)
            f:write(cmd)
        end
        f:write('{"command": ["set_property", "pause", false]}\n')
    end

    -- Restore window if minimized
    f:write('{"command": ["set_property", "window-minimized", false]}\n')
    f:flush()
    f:close()

    -- Exit secondary instance immediately
    mp.commandv("quit")
    return true
end

-- Initialize
if not handle_secondary_instance() then
    -- Primary instance: initialize IPC pipe server
    mp.set_property("input-ipc-server", PIPE_PATH)
    msg.info("Primary Solo Player instance active. IPC server listening.")
end
