local mp = require 'mp'
local options = {preview = false}
require('mp.options').read_options(options, 'video_zoom')
local osd = mp.create_osd_overlay('ass-events')
local shown, dragging, bound = false, false, false
local pinned = false
local settings_path
if not options.preview then
    settings_path = mp.command_native({'expand-path', '~~/script-opts/video_zoom_visibility.conf'})
    local file = io.open(settings_path, 'r')
    if file then
        pinned = file:read('*l') == 'always'
        file:close()
    end
end
local origin
local max_zoom = 2
local function clamp(v, lo, hi) return math.max(lo, math.min(hi, v)) end
local view_zoom, clip_zoom = 0, 0
local view_pan_x, view_pan_y = 0, 0
local clip_pan_x, clip_pan_y = 0, 0
local function zoom() return view_zoom + clip_zoom end

local function bounds()
    local w, h = mp.get_osd_size()
    local aspect = mp.get_property_number('video-out-params/aspect', 0)
    if w >= 120 and h >= 110 and aspect > 0 then
        local width = math.min(220, w - 24)
        return w, h, w - width - 12, h - 84, width, aspect
    end
end

local function apply_pan()
    mp.set_property_number('video-pan-x', clip_pan_x + view_pan_x)
    mp.set_property_number('video-pan-y', clip_pan_y + view_pan_y)
end

local function pan(x, y)
    local w, h, _, _, _, aspect = bounds()
    if not w then
        view_pan_x, view_pan_y = x, y
        apply_pan()
        return
    end
    local scale = 2 ^ zoom()
    local vw, vh = math.min(w, h * aspect) * scale, math.min(h, w / aspect) * scale
    local lx, ly = math.max(0, (vw - w) / (2 * vw)), math.max(0, (vh - h) / (2 * vh))
    view_pan_x = clamp(x, -lx, lx)
    view_pan_y = clamp(y, -ly, ly)
    apply_pan()
end

local function set_zoom(value)
    view_zoom = clamp(value, 0, max_zoom)
    mp.set_property_number('video-zoom', zoom())
    pan(view_pan_x, view_pan_y)
end

local function rect(color, x, y, w, h)
    return string.format('{\\an7\\pos(%d,%d)\\bord0\\shad0\\1c&H%s&\\p1}m 0 0 l %d 0 %d %d 0 %d{\\p0}',
        math.floor(x), y, color, w, w, h, h)
end

local function draw()
    local w, h, x, y, width = bounds()
    if not options.preview then
        mp.set_property_native('user-data/solo-video-zoom', {
            visible = not not (shown and w),
            fraction = view_zoom / max_zoom,
        })
        return
    end
    if not shown or not w then osd:remove(); return end
    local left, length = x + 30, width - 60
    local offset = math.floor(length * view_zoom / max_zoom)
    osd.res_x, osd.res_y = w, h
    osd.data = table.concat({
        rect('211B19', x, y, width, 30),
        rect('746863', left, y + 14, length, 3),
        rect('F987AB', left, y + 14, offset, 3),
        rect('FFFFFF', left + offset - 4, y + 10, 8, 11),
        string.format('{\\an5\\pos(%d,%d)\\fs18\\bord0}−', x + 14, y + 15),
        string.format('{\\an5\\pos(%d,%d)\\fs18\\bord0}+', x + width - 14, y + 15)
    }, '\n')
    osd:update()
end

local function slider(event)
    local _, _, x, _, width = bounds()
    if not x then return end
    local mx = mp.get_mouse_pos()
    if event.event == 'down' then
        if mx < x + 25 then set_zoom(view_zoom - 0.2)
        elseif mx > x + width - 25 then set_zoom(view_zoom + 0.2)
        else dragging = true end
    end
    if dragging then set_zoom((mx - x - 30) / (width - 60) * max_zoom) end
    if event.event == 'up' then dragging = false end
    draw()
end

local function tick()
    local w, h, x, y, width, aspect = bounds()
    local mx, my = mp.get_mouse_pos()
    local over = options.preview and w and shown and mx >= x and mx <= x + width and my >= y and my <= y + 30
    local capture = not not (over or (w and dragging))
    if capture ~= bound then
        if capture then mp.add_forced_key_binding('MBTN_LEFT', 'slider', slider, {complex = true})
        else mp.remove_key_binding('slider') end
        bound = capture
    end
    if not w then return end
    if dragging then slider({event = 'move'}) end
    if origin then
        local scale = 2 ^ zoom()
        pan(origin.x + (mx - origin.mx) / (math.min(w, h * aspect) * scale),
            origin.y + (my - origin.my) / (math.min(h, w / aspect) * scale))
    end
end

local timer = mp.add_periodic_timer(1 / 60, tick)
timer:stop()
local function show(value)
    shown = value
    if not shown then dragging = false end
    tick()
    draw()
    if (options.preview and shown) or origin then timer:resume() else timer:stop() end
end

if options.preview then
    mp.observe_property('user-data/solo-editor-clip-zoom', 'number', function(_, value)
        clip_zoom = value or 0
        set_zoom(view_zoom)
    end)
    mp.observe_property('user-data/solo-editor-clip-pan', 'native', function(_, value)
        if type(value) == 'table' then
            clip_pan_x = tonumber(value.x) or 0
            clip_pan_y = tonumber(value.y) or 0
        else
            clip_pan_x, clip_pan_y = 0, 0
        end
        apply_pan()
    end)
end

local hide_timer = mp.add_timeout(2, function() show(pinned) end)
hide_timer:kill()

local function set_pinned(value)
    pinned = value
    if settings_path then
        local file = io.open(settings_path, 'w')
        if file then
            file:write(pinned and 'always\n' or 'while-zooming\n')
            file:close()
        end
    end
    hide_timer:kill()
    show(pinned)
end

local function change_zoom(delta)
    set_zoom(view_zoom + delta)
    show(true)
    if not pinned then
        hide_timer:kill()
        hide_timer:resume()
    end
end

mp.register_script_message('set-fraction', function(fraction)
    fraction = tonumber(fraction)
    if not fraction then return end
    set_zoom(fraction * max_zoom)
    show(true)
    if not pinned then
        hide_timer:kill()
        hide_timer:resume()
    end
end)

mp.add_key_binding(nil, 'toggle', function() set_pinned(not pinned) end)
mp.add_key_binding(nil, 'show', function() set_pinned(true) end)
mp.add_key_binding(nil, 'hide', function() set_pinned(false) end)
mp.add_key_binding(options.preview and 'Ctrl+WHEEL_UP' or nil, 'in', function() change_zoom(0.2) end, {repeatable = true})
mp.add_key_binding(options.preview and 'Ctrl+WHEEL_DOWN' or nil, 'out', function() change_zoom(-0.2) end, {repeatable = true})
mp.add_key_binding(options.preview and 'Ctrl+0' or nil, 'reset', function() origin = nil; set_zoom(0); pan(0, 0); hide_timer:kill(); show(pinned) end)
mp.add_key_binding(options.preview and 'MBTN_MID' or nil, 'pan', function(event)
    if event.event == 'down' and zoom() > 0 and bounds() then
        local mx, my = mp.get_mouse_pos()
        origin = {mx = mx, my = my, x = view_pan_x, y = view_pan_y}
        timer:resume()
    elseif event.event == 'up' then
        if origin then tick() end
        origin = nil
        if not options.preview or not shown then timer:stop() end
    end
end, {complex = true})

mp.observe_property('osd-dimensions', 'native', function() if shown then draw() end end)
mp.observe_property('video-out-params', 'native', function() if shown then draw() end end)
mp.register_event('file-loaded', function() if pinned then show(true) end end)
mp.register_event('end-file', function()
    origin = nil
    hide_timer:kill()
    if not options.preview then set_zoom(0); show(false) end
end)
