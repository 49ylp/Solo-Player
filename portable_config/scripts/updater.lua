-- ==============================================================================
-- Solo Player — updater.lua
-- GitHub Auto-Updater & Manual Installer Integration
-- Checks GitHub (releases & main commits), notifies on update,
-- and supports both Auto-Update and Manual Update modes.
-- ==============================================================================

local mp = require("mp")
local utils = require("mp.utils")
local msg = require("mp.msg")

local BUTTON_NAME = "updater"
local MENU_TYPE = "solo_updater_menu"
local CONFIG_FILE = mp.command_native({ "expand-path", "~~/script-opts/updater_config.json" })
local WORKER_SCRIPT = mp.command_native({ "expand-path", "~~/tools/updater_worker.ps1" })
local APP_DIR = mp.command_native({ "expand-path", "~~/.." })

local state = {
    auto_update = false,
    github_token = "",
    status = "idle",         -- idle | checking | up_to_date | update_available | installing | auth_required | error
    update_kind = "none",
    commit_message = "",
    error_message = "",
    menu_open = false,
    checking = false,
    installing = false,
}

local toast_overlay = mp.create_osd_overlay("ass-events")
toast_overlay.res_x = 1280
toast_overlay.res_y = 720
local toast_timer = nil

local function show_small_toast(text, duration)
    if toast_timer then
        toast_timer:kill()
        toast_timer = nil
    end
    local safe = tostring(text or ""):gsub("[{}\\]", "")
    toast_overlay.data = string.format(
        "{\\an9\\pos(1260,54)\\fs18\\fnInter\\b1\\bord1.8\\shad0.8\\1c&HF1F3F9&\\3c&H170F0D&\\4c&H80000000&\\q2}%s",
        safe
    )
    toast_overlay:update()
    toast_timer = mp.add_timeout(duration or 3.0, function()
        toast_overlay:remove()
        toast_timer = nil
    end)
end

local function load_config()
    if not CONFIG_FILE then return end
    local f = io.open(CONFIG_FILE, "r")
    if not f then return end
    local raw = f:read("*a")
    f:close()
    local parsed = raw and raw ~= "" and utils.parse_json(raw) or nil
    if type(parsed) == "table" then
        state.auto_update = (parsed.auto_update == true)
        if type(parsed.github_token) == "string" then
            state.github_token = parsed.github_token
        end
    end
end

local function save_config()
    if not CONFIG_FILE then return end
    local f, err = io.open(CONFIG_FILE, "w")
    if not f then
        msg.warn("Failed to save updater_config.json: " .. tostring(err))
        return
    end
    f:write(utils.format_json({
        auto_update = state.auto_update,
        github_token = state.github_token or "",
    }))
    f:close()
end

local function update_uosc_button()
    local has_update = (state.status == "update_available")
    local is_busy = (state.checking or state.installing)
    local tooltip = "Updates (Up to date) | Right-click: Check Now"

    if state.installing then
        tooltip = "Downloading & Installing Update..."
    elseif state.checking then
        tooltip = "Checking GitHub for Updates..."
    elseif has_update then
        tooltip = "Update Available! Click to Install | Auto-Update: " .. (state.auto_update and "ON" or "OFF")
    elseif state.status == "auth_required" then
        tooltip = "Updater: Private Repo (Click to configure)"
    elseif state.status == "error" then
        tooltip = "Updater: Check failed (Click to retry)"
    end

    local payload = {
        icon = is_busy and "sync" or "system_update_alt",
        active = has_update or state.installing,
        badge = has_update and "!" or nil,
        command = "script-binding updater/open-menu",
        secondary_command = "script-binding updater/check-now",
        tooltip = tooltip,
    }
    mp.commandv("script-message-to", "uosc", "set-button", BUTTON_NAME, utils.format_json(payload))
end

local function build_menu_data()
    local status_title = "Status: Not checked yet"
    local status_hint = ""
    local status_icon = "info"

    if state.installing then
        status_title = "Downloading & installing update..."
        status_icon = "sync"
    elseif state.checking then
        status_title = "Checking GitHub for updates..."
        status_icon = "sync"
    elseif state.status == "up_to_date" then
        status_title = "Solo Player is up to date"
        status_icon = "check_circle"
    elseif state.status == "update_available" then
        status_title = "Update Available on GitHub!"
        status_hint = state.commit_message ~= "" and state.commit_message or "New update ready"
        status_icon = "new_releases"
    elseif state.status == "auth_required" then
        status_title = "Private Repo: Auth required"
        status_hint = "Set token or make repo public"
        status_icon = "lock"
    elseif state.status == "error" then
        status_title = "Update check failed"
        status_hint = state.error_message
        status_icon = "error"
    end

    local items = {
        {
            title = status_title,
            hint = status_hint ~= "" and status_hint or nil,
            icon = status_icon,
            selectable = false,
            muted = (state.status ~= "update_available"),
            separator = true,
        },
        {
            title = state.checking and "Checking..." or "Check for Updates Now",
            icon = "refresh",
            value = "script-message-to updater run-check-manual",
            keep_open = true,
        },
        {
            title = state.installing and "Installing Update..." or "Download & Install Update Now",
            icon = "download",
            active = (state.status == "update_available"),
            value = "script-message-to updater run-install",
        },
        {
            title = "Auto-Update",
            hint = state.auto_update and "ON" or "OFF",
            icon = state.auto_update and "check_box" or "check_box_outline_blank",
            active = state.auto_update,
            value = "script-message-to updater toggle-auto",
            keep_open = true,
            separator = true,
        },
        {
            title = "Set GitHub Token (for Private Repo)",
            hint = (state.github_token ~= "") and "Configured" or "Optional",
            icon = "vpn_key",
            value = "script-message-to updater prompt-token",
        },
        {
            title = "Open GitHub Releases in Browser",
            icon = "open_in_new",
            value = "script-message-to updater open-releases",
        },
    }

    return {
        type = MENU_TYPE,
        title = "Solo Player Updater",
        footnote = "Syncs with github.com/49ylp/Solo-Player",
        on_close = "script-message-to updater menu-closed",
        items = items,
    }
end

local function refresh_menu_if_open()
    if state.menu_open then
        mp.commandv("script-message-to", "uosc", "update-menu", utils.format_json(build_menu_data()))
    end
end

local function get_mpv_pid()
    local pid = mp.get_property_number("pid", 0)
    if pid and pid > 0 then return math.floor(pid) end
    return utils.getpid and utils.getpid() or 0
end

local function install_update(from_auto)
    if state.installing then return end
    state.installing = true
    state.status = "installing"
    update_uosc_button()
    refresh_menu_if_open()

    mp.osd_message(from_auto
        and "Auto-Update: Downloading & installing update from GitHub..."
        or "Downloading & installing Solo Player update...", 4.0)

    local path = mp.get_property("path", "")
    local pid = get_mpv_pid()

    local args = {
        "powershell.exe",
        "-NoProfile",
        "-WindowStyle", "Hidden",
        "-ExecutionPolicy", "Bypass",
        "-File", WORKER_SCRIPT,
        "-Action", "install",
        "-AppDir", APP_DIR,
        "-CurrentPid", tostring(pid),
    }
    if path and path ~= "" and not path:match("^%a+://") then
        table.insert(args, "-ReopenFile")
        table.insert(args, path)
    end

    mp.command_native_async({
        name = "subprocess",
        playback_only = false,
        capture_stdout = true,
        capture_stderr = true,
        args = args,
    }, function(success, result, err)
        state.installing = false
        if not success or not result or result.status ~= 0 then
            state.status = "error"
            state.error_message = err or (result and result.stderr) or "Install failed"
            mp.osd_message("Update failed: " .. tostring(state.error_message), 3.5)
            update_uosc_button()
            refresh_menu_if_open()
            return
        end

        local out = (result.stdout or ""):match("({.+})")
        local parsed = out and utils.parse_json(out) or nil
        if type(parsed) == "table" and parsed.status == "installing" then
            mp.osd_message("Restarting Solo Player to apply update...", 2.5)
            mp.add_timeout(0.35, function()
                mp.command("quit")
            end)
        elseif type(parsed) == "table" and parsed.status == "up_to_date" then
            state.status = "up_to_date"
            mp.osd_message("Solo Player is already up to date.", 2.5)
            update_uosc_button()
            refresh_menu_if_open()
        else
            state.status = "error"
            state.error_message = parsed and parsed.message or "Unexpected updater response"
            mp.osd_message("Update error: " .. tostring(state.error_message), 3.5)
            update_uosc_button()
            refresh_menu_if_open()
        end
    end)
end

local last_update_notice
local function check_updates(silent)
    if state.checking or state.installing then return end
    state.checking = true
    update_uosc_button()
    refresh_menu_if_open()

    if not silent then
        mp.osd_message("Checking GitHub for updates...", 2.0)
    end

    mp.command_native_async({
        name = "subprocess",
        playback_only = false,
        capture_stdout = true,
        capture_stderr = true,
        args = {
            "powershell.exe",
            "-NoProfile",
            "-WindowStyle", "Hidden",
            "-ExecutionPolicy", "Bypass",
            "-File", WORKER_SCRIPT,
            "-Action", "check",
            "-AppDir", APP_DIR,
        },
    }, function(success, result, err)
        state.checking = false
        if not success or not result or result.status ~= 0 then
            state.status = "error"
            state.error_message = err or "Check failed"
            if not silent then mp.osd_message("Update check failed.", 2.5) end
            update_uosc_button()
            refresh_menu_if_open()
            return
        end

        local out = (result.stdout or ""):match("({.+})")
        local parsed = out and utils.parse_json(out) or nil
        if type(parsed) ~= "table" then
            state.status = "error"
            state.error_message = "Invalid JSON from updater"
            update_uosc_button()
            refresh_menu_if_open()
            return
        end

        state.status = parsed.status or "error"
        state.update_kind = parsed.update_kind or "none"
        state.commit_message = parsed.commit_message or ""
        state.error_message = parsed.message or ""

        update_uosc_button()
        refresh_menu_if_open()

        if state.status == "update_available" then
            if state.auto_update then
                show_small_toast("Auto-Update: Installing update...", 3.0)
                mp.add_timeout(0.8, function()
                    install_update(true)
                end)
            elseif not silent or parsed.remote_release_updated ~= last_update_notice then
                last_update_notice = parsed.remote_release_updated
                show_small_toast("Solo Player update available", 2.5)
            end
        elseif state.status == "up_to_date" and not silent then
            show_small_toast("Solo Player is up to date.", 2.2)
        elseif state.status == "auth_required" and not silent then
            show_small_toast("GitHub repo is private (Set token in Updater menu).", 3.0)
        elseif state.status == "error" and not silent then
            show_small_toast("Update error: " .. tostring(state.error_message), 3.0)
        end
    end)
end

local function open_menu()
    if state.menu_open then
        mp.commandv("script-message-to", "uosc", "close-menu", MENU_TYPE)
        state.menu_open = false
        return
    end
    state.menu_open = true
    mp.commandv("script-message-to", "uosc", "open-menu", utils.format_json(build_menu_data()))
end

local function prompt_token()
    mp.command_native_async({
        name = "subprocess",
        playback_only = false,
        capture_stdout = true,
        args = {
            "powershell.exe",
            "-NoProfile",
            "-STA",
            "-Command",
            "Add-Type -AssemblyName Microsoft.VisualBasic; [Microsoft.VisualBasic.Interaction]::InputBox('Enter GitHub Personal Access Token (leave blank to clear):', 'Solo Player Updater', '')"
        }
    }, function(success, result)
        if success and result and result.stdout then
            local tok = result.stdout:gsub("[\r\n]+$", "")
            state.github_token = tok
            save_config()
            mp.osd_message(tok ~= "" and "GitHub token saved. Checking..." or "GitHub token cleared.", 2.0)
            check_updates(false)
        end
    end)
end

mp.register_script_message("menu-closed", function()
    state.menu_open = false
end)

mp.register_script_message("run-check-manual", function()
    check_updates(false)
end)

mp.register_script_message("run-install", function()
    if state.status == "update_available" then
        install_update(false)
    else
        check_updates(false)
    end
end)

mp.register_script_message("toggle-auto", function()
    state.auto_update = not state.auto_update
    save_config()
    update_uosc_button()
    refresh_menu_if_open()
    mp.osd_message("Auto-Update: " .. (state.auto_update and "ON" or "OFF"), 1.5)
    if state.auto_update and state.status == "update_available" then
        install_update(true)
    end
end)

mp.register_script_message("prompt-token", prompt_token)

mp.register_script_message("open-releases", function()
    mp.command_native_async({
        name = "subprocess",
        playback_only = false,
        detach = true,
        args = { "cmd.exe", "/c", "start", "", "https://github.com/49ylp/Solo-Player/releases/latest" }
    }, function() end)
end)

mp.add_key_binding(nil, "open-menu", open_menu)
mp.add_key_binding(nil, "check-now", function() check_updates(false) end)

load_config()
update_uosc_button()
mp.add_timeout(0.1, update_uosc_button)
mp.add_timeout(2.2, function() check_updates(true) end)
