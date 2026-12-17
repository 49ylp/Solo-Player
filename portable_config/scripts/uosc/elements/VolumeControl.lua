local Element = require('elements/Element')

---@class VolumeControl : Element
local VolumeControl = class(Element)

---@param props? ElementProps
function VolumeControl:new(props) return Class.new(self, props) --[[@as VolumeControl]] end
function VolumeControl:init(props)
	Element.init(self, 'volume_control', props)
	self.pressed = false
	self.last_click_time = 0
	self.last_mute_click_time = 0
	self.height = 0
	self.width = 0
	self.mute_rect = {ax = 0, ay = 0, bx = 0, by = 0}
	self.slider_rect = {ax = 0, ay = 0, bx = 0, by = 0}
end

function VolumeControl:get_visibility()
	if not state.is_idle and not state.has_audio then return 0 end
	return self.pressed and 1 or Elements:maybe('timeline', 'get_is_hovered') and -1
		or Element.get_visibility(self)
end

function VolumeControl:on_coordinates()
	self.height = self.by - self.ay
	self.width = self.bx - self.ax
	local mute_w = math.min(self.height, self.width * 0.4)
	local pad_right = round(8 * state.scale)
	local gap = round(2 * state.scale)
	self.mute_rect = {ax = self.ax, ay = self.ay, bx = round(self.ax + mute_w), by = self.by}
	self.slider_rect = {
		ax = round(self.ax + mute_w + gap),
		ay = self.ay,
		bx = math.max(round(self.ax + mute_w + gap + 8), self.bx - pad_right),
		by = self.by,
	}
	if self.id == 'volume_control' then Elements:maybe('zoom_control', 'update_dimensions') end
end

function VolumeControl:set_volume(volume)
	local max_vol = (type(state.volume_max) == 'number' and state.volume_max > 0) and state.volume_max or 100
	volume = clamp(0, round(volume / options.volume_step) * options.volume_step, max_vol)
	if state.mute and volume > 0 then
		mp.set_property_native('mute', false)
	end
	if state.volume ~= volume then
		mp.set_property_native('volume', volume)
	end
end

function VolumeControl:set_from_cursor()
	local span = self.slider_rect.bx - self.slider_rect.ax
	if span <= 0 then return end
	local max_vol = (type(state.volume_max) == 'number' and state.volume_max > 0) and state.volume_max or 100
	local fraction = clamp(0, (cursor.x - self.slider_rect.ax) / span, 1)
	self:set_volume(fraction * max_vol)
end

function VolumeControl:on_global_mouse_move()
	if self.pressed then self:set_from_cursor() end
end

function VolumeControl:on_global_mouse_leave()
	self.pressed = false
	request_render()
end

function VolumeControl:handle_wheel_up()
	self:set_volume((state.volume or 0) + options.volume_step)
end

function VolumeControl:handle_wheel_down()
	self:set_volume((state.volume or 0) - options.volume_step)
end

function VolumeControl:render()
	local visibility = self:get_visibility()
	if visibility <= 0 or self.width <= 0 or self.height <= 0 then return end

	cursor:zone('secondary_click', self, function()
		mp.set_property_native('mute', false)
		mp.set_property_native('volume', 100)
	end)
	cursor:zone('wheel_up', self, function() self:handle_wheel_up() end)
	cursor:zone('wheel_down', self, function() self:handle_wheel_down() end)

	cursor:zone('primary_down', self.mute_rect, function()
		local now = mp.get_time()
		if now - self.last_mute_click_time < 0.35 then
			self.last_mute_click_time = 0
			mp.set_property_native('mute', false)
			mp.set_property_native('volume', 100)
		else
			self.last_mute_click_time = now
			mp.commandv('cycle', 'mute')
		end
	end)

	cursor:zone('primary_down', self.slider_rect, function()
		local now = mp.get_time()
		if now - self.last_click_time < 0.35 then
			self.last_click_time = 0
			self.pressed = false
			mp.set_property_native('mute', false)
			mp.set_property_native('volume', 100)
			return
		end
		self.last_click_time = now
		self.pressed = true
		self:set_from_cursor()
		cursor:once('primary_up', function()
			self.pressed = false
			request_render()
		end)
	end)

	local icon = state.mute and 'volume_off' or (state.volume or 0) <= 0 and 'volume_mute'
		or (state.volume or 0) <= 60 and 'volume_down' or 'volume_up'
	local max_vol = (type(state.volume_max) == 'number' and state.volume_max > 0) and state.volume_max or 100
	local volume = state.volume or 0
	local tip = state.mute and 'Muted' or (tostring(round(volume)) .. '%')
	local fraction = state.mute and 0 or clamp(0, volume / max_vol, 1)
	return self:draw_slider(visibility, icon, state.mute, tip, fraction, max_vol > 100 and 100 / max_vol)
end

function VolumeControl:draw_slider(visibility, icon, icon_dimmed, tip, frac, reference)
	local ass = assdraw.ass_new()
	local is_hover = self.proximity_raw <= 0

	-- Glassmorphism container background
	if config.opacity.controls > 0 then
		ass:rect(self.ax, self.ay, self.bx, self.by, {
			color = bg,
			radius = state.radius,
			opacity = visibility * config.opacity.controls,
		})
	end

	if is_hover or self.pressed then ass:tooltip(self, tip) end

	local mute_cx = round((self.mute_rect.ax + self.mute_rect.bx) / 2)
	local mute_cy = round((self.mute_rect.ay + self.mute_rect.by) / 2)
	ass:icon(mute_cx, mute_cy, round(self.height * 0.66), icon, {
		color = icon_dimmed and fg or fgt,
		opacity = visibility * (icon_dimmed and 0.7 or 1),
		align = 5,
	})

	local track_ax = self.slider_rect.ax
	local track_bx = self.slider_rect.bx
	local track_w = track_bx - track_ax
	local track_h = round(clamp(4, self.height * 0.16, 7))
	local cy = round((self.ay + self.by) / 2)
	local track_ay = round(cy - track_h / 2)
	local track_by = track_ay + track_h
	local track_r = round(track_h / 2)

	-- Track background
	ass:rect(track_ax, track_ay, track_bx, track_by, {
		color = fgt,
		radius = track_r,
		opacity = visibility * 0.22,
	})

	-- 100% reference tick when volume_max > 100
	if reference then
		local mark_x = round(track_ax + track_w * reference)
		ass:rect(mark_x - 1, track_ay - round(2 * state.scale), mark_x + 1, track_by + round(2 * state.scale), {
			color = fgt,
			opacity = visibility * 0.35,
		})
	end

	-- Active fill bar
	local fill_x = round(track_ax + track_w * frac)
	if fill_x > track_ax then
		ass:rect(track_ax, track_ay, math.max(track_ax + track_r * 2, fill_x), track_by, {
			color = fg,
			radius = track_r,
			opacity = visibility * (self.pressed and 1 or 0.92),
		})
	end

	-- Thumb knob
	local thumb_r = round((is_hover or self.pressed) and math.max(5, track_h * 0.9) or math.max(4, track_h * 0.72))
	local thumb_x = clamp(track_ax + thumb_r, fill_x, track_bx - thumb_r)
	ass:circle(thumb_x, cy, thumb_r, {
		color = fgt,
		opacity = visibility,
	})

	return ass
end

return VolumeControl


