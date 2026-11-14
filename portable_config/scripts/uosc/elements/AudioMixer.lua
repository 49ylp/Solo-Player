local Element = require('elements/Element')

---@class AudioMixerTrack
---@field id integer
---@field name string
---@field enabled boolean
---@field volume number
---@field external? boolean

---@class AudioMixer : Element
local AudioMixer = class(Element)

function AudioMixer:new() return Class.new(self) --[[@as AudioMixer]] end

function AudioMixer:init()
	Element.init(self, 'audio_mixer', {render_order = 1000, ignores_curtain = true})
	self.open = false
	---@type AudioMixerTrack[]
	self.tracks = {}
	self.scroll_offset = 0
	self.drag_track = nil
	self.last_slider_click_time = 0
	self.last_slider_track_id = nil
	self.panel_w = 0
	self.panel_h = 0
	self.header_h = 0
	self.row_h = 0
	self.row_gap = 0
	self.pad = 0
	self.visible_count = 0

	self:observe_mp_property('user-data/audio_mixer/tracks', function(_, val)
		if type(val) == 'table' then
			-- Preserve immediate visual volume while dragging
			if self.drag_track then
				for _, t in ipairs(val) do
					if t.id == self.drag_track.id and self.drag_track.volume ~= nil then
						t.volume = self.drag_track.volume
						t.enabled = true
					end
				end
			end
			self.tracks = val
			if self.open then
				self:update_dimensions()
				request_render()
			end
		end
	end)
end

function AudioMixer:on_display()
	if self.open then self:update_dimensions() end
end

function AudioMixer:on_options()
	if self.open then self:update_dimensions() end
end

function AudioMixer:on_controls_reflow()
	if self.open then self:update_dimensions() end
end

function AudioMixer:get_visibility()
	return self.open and 1 or 0
end

function AudioMixer:find_anchor_x()
	local controls = Elements.controls
	if controls and controls.layout then
		for _, item in ipairs(controls.layout) do
			if item.element and item.element.name == 'audio_mixer' and item.element.ax then
				return (item.element.ax + item.element.bx) / 2
			end
		end
	end
	return nil
end

function AudioMixer:update_dimensions()
	local s = state.scale
	self.pad = round(14 * s)
	self.header_h = round(34 * s)
	self.row_h = round(58 * s)
	self.row_gap = round(8 * s)

	local max_w = math.max(220, display.width - round(24 * s))
	self.panel_w = math.min(round(380 * s), max_w)

	local controls_ay = Elements:v('controls', 'ay') or Elements:v('timeline', 'ay') or (display.height - round(20 * s))
	local window_border = Elements:v('window_border', 'size', 0)
	local top_limit = (Elements:v('top_bar', 'by') or window_border) + round(12 * s)
	local bottom_anchor = controls_ay - round(10 * s)
	local max_panel_h = math.max(120, bottom_anchor - top_limit)

	local count = math.max(1, #self.tracks)
	local max_rows = math.max(1, math.floor((max_panel_h - self.pad * 2 - self.header_h - round(10 * s)) / (self.row_h + self.row_gap)))
	self.visible_count = math.min(count, max_rows)
	self.scroll_offset = clamp(0, self.scroll_offset, math.max(0, #self.tracks - self.visible_count))

	local content_h = self.visible_count * self.row_h + math.max(0, self.visible_count - 1) * self.row_gap
	self.panel_h = self.pad * 2 + self.header_h + round(10 * s) + content_h

	local anchor_x = self:find_anchor_x()
	local ax
	if anchor_x then
		ax = round(anchor_x - self.panel_w / 2)
	else
		ax = round(window_border + 16 * s)
	end
	ax = clamp(window_border + round(12 * s), ax, display.width - window_border - round(12 * s) - self.panel_w)

	local by = bottom_anchor
	local ay = math.max(top_limit, by - self.panel_h)
	self:set_coordinates(ax, ay, ax + self.panel_w, by)
end

function AudioMixer:toggle()
	if self.open then self:close() else self:show() end
end

function AudioMixer:show()
	if self.open then return end
	self.open = true
	self.drag_track = nil
	self:update_dimensions()
	self:add_key_binding('esc', function() self:close() end)
	mp.set_property_bool('user-data/audio_mixer/open', true)
	Elements:update_proximities()
	request_render()
end

function AudioMixer:close()
	if not self.open then return end
	self.open = false
	self.drag_track = nil
	self:remove_key_bindings()
	mp.set_property_bool('user-data/audio_mixer/open', false)
	Elements:update_proximities()
	request_render()
end

function AudioMixer:on_global_mouse_move()
	if not self.open or not self.drag_track then return end
	self:update_drag_volume(false)
end

function AudioMixer:update_drag_volume(immediate)
	if not self.drag_track then return end
	local span = self.drag_track.bar_bx - self.drag_track.bar_ax
	if span <= 0 then return end
	local frac = clamp(0, (cursor.x - self.drag_track.bar_ax) / span, 1)
	local vol = math.floor(frac * 100 + 0.5) / 100
	self.drag_track.volume = vol

	for _, t in ipairs(self.tracks) do
		if t.id == self.drag_track.id then
			t.volume = vol
			t.enabled = true
			break
		end
	end

	mp.commandv(
		'script-message-to', 'audio_mixer', 'set-volume',
		tostring(self.drag_track.id), string.format('%.2f', vol), immediate and '1' or '0'
	)
	request_render()
end

function AudioMixer:render()
	if not self.open then return end

	local s = state.scale
	local ass = assdraw.ass_new()
	local radius = math.max(state.radius, round(10 * s))

	-- Backdrop click-outside-to-close (lowest priority zone on this element)
	cursor:zone('primary_down', display, function() self:close() end)

	-- Panel glassmorphism card
	ass:rect(self.ax, self.ay, self.bx, self.by, {
		color = bg,
		opacity = math.max(0.88, config.opacity.menu),
		radius = radius,
		border = math.max(1, round(1.2 * s)),
		border_color = config.color.window_border,
	})
	-- Swallow clicks inside panel card padding
	cursor:zone('primary_down', self, function() end)

	-- Header
	local hx = self.ax + self.pad
	local hy = self.ay + self.pad
	local h_cy = hy + self.header_h / 2

	local active_count = 0
	for _, t in ipairs(self.tracks) do
		if t.enabled then active_count = active_count + 1 end
	end

	ass:txt(hx, h_cy, 4, 'Audio Mixer', {
		size = round(15 * s),
		color = bgt,
		bold = true,
	})

	local title_w = text_width('Audio Mixer', {size = round(15 * s), bold = true})
	ass:txt(hx + title_w + round(8 * s), h_cy, 4, active_count .. ' active', {
		size = round(11.5 * s),
		color = config.color.match,
	})

	-- Header Action Buttons: + Add & Reset
	local btn_h = round(24 * s)
	local btn_ay = h_cy - btn_h / 2
	local btn_by = h_cy + btn_h / 2
	local btn_r = round(6 * s)

	local reset_w = round(50 * s)
	local reset_ax = self.bx - self.pad - reset_w
	local reset_rect = {ax = reset_ax, ay = btn_ay, bx = reset_ax + reset_w, by = btn_by}
	local reset_hover = get_point_to_rectangle_proximity(cursor, reset_rect) <= 0
	ass:rect(reset_rect.ax, reset_rect.ay, reset_rect.bx, reset_rect.by, {
		color = reset_hover and fg or config.color.window_border,
		opacity = reset_hover and 0.28 or 0.55,
		radius = btn_r,
	})
	ass:txt((reset_rect.ax + reset_rect.bx) / 2, h_cy, 5, 'Reset', {
		size = round(11 * s),
		color = bgt,
	})
	cursor:zone('primary_click', reset_rect, function()
		mp.commandv('script-message-to', 'audio_mixer', 'reset-all')
	end)

	local add_w = round(56 * s)
	local add_ax = reset_ax - round(6 * s) - add_w
	local add_rect = {ax = add_ax, ay = btn_ay, bx = add_ax + add_w, by = btn_by}
	local add_hover = get_point_to_rectangle_proximity(cursor, add_rect) <= 0
	ass:rect(add_rect.ax, add_rect.ay, add_rect.bx, add_rect.by, {
		color = add_hover and fg or config.color.window_border,
		opacity = add_hover and 0.35 or 0.55,
		radius = btn_r,
	})
	ass:txt((add_rect.ax + add_rect.bx) / 2, h_cy, 5, '+ Add', {
		size = round(11 * s),
		color = config.color.match,
		bold = true,
	})
	cursor:zone('primary_click', add_rect, function()
		self:close()
		mp.command('script-binding uosc/load-audio')
	end)

	-- Divider
	local div_y = hy + self.header_h + round(4 * s)
	ass:rect(self.ax + self.pad, div_y, self.bx - self.pad, div_y + 1, {
		color = config.color.window_border,
		opacity = 0.7,
	})

	local list_y = div_y + round(6 * s)

	if #self.tracks == 0 then
		ass:rect(self.ax + self.pad, list_y, self.bx - self.pad, list_y + self.row_h, {
			color = config.color.window_border,
			opacity = 0.25,
			radius = round(8 * s),
		})
		ass:txt((self.ax + self.bx) / 2, list_y + self.row_h / 2, 5, 'No audio tracks', {
			size = round(13 * s),
			color = bgt,
			opacity = 0.55,
		})
		return ass
	end

	-- Scroll on panel
	cursor:zone('wheel_up', self, function()
		self.scroll_offset = clamp(0, self.scroll_offset - 1, math.max(0, #self.tracks - self.visible_count))
		request_render()
	end)
	cursor:zone('wheel_down', self, function()
		self.scroll_offset = clamp(0, self.scroll_offset + 1, math.max(0, #self.tracks - self.visible_count))
		request_render()
	end)

	for i = 1, self.visible_count do
		local t = self.tracks[i + self.scroll_offset]
		if not t then break end

		local rx0 = self.ax + self.pad
		local rx1 = self.bx - self.pad
		local ry0 = list_y + (i - 1) * (self.row_h + self.row_gap)
		local ry1 = ry0 + self.row_h
		local row_rect = {ax = rx0, ay = ry0, bx = rx1, by = ry1}
		local row_hover = get_point_to_rectangle_proximity(cursor, row_rect) <= 0

		ass:rect(rx0, ry0, rx1, ry1, {
			color = config.color.window_border,
			opacity = row_hover and 0.48 or (t.enabled and 0.34 or 0.2),
			radius = round(8 * s),
			border = t.enabled and 1 or 0,
			border_color = fg,
		})

		-- Top half: Checkbox + Track Name + Volume %
		local top_cy = ry0 + round(17 * s)
		local cb_size = round(16 * s)
		local cb_ax = rx0 + round(10 * s)
		local cb_ay = top_cy - cb_size / 2
		local cb_bx = cb_ax + cb_size
		local cb_by = cb_ay + cb_size

		if t.enabled then
			ass:rect(cb_ax, cb_ay, cb_bx, cb_by, {
				color = fg,
				opacity = 1,
				radius = round(4 * s),
			})
			ass:icon((cb_ax + cb_bx) / 2, top_cy, round(13 * s), 'check', {
				color = fgt,
			})
		else
			ass:rect(cb_ax, cb_ay, cb_bx, cb_by, {
				color = bg,
				opacity = 0.6,
				radius = round(4 * s),
				border = 1.2,
				border_color = bgt,
			})
		end

		local pct = round(clamp(0, t.volume or 1, 1) * 100)
		local pct_x = rx1 - round(10 * s)
		ass:txt(pct_x, top_cy, 6, pct .. '%', {
			size = round(12 * s),
			color = t.enabled and config.color.match or bgt,
			opacity = t.enabled and 1 or 0.55,
			bold = true,
		})

		local name_ax = cb_bx + round(9 * s)
		local name_bx = pct_x - round(40 * s)
		local name_clip = string.format('\\clip(%d,%d,%d,%d)', round(name_ax), round(ry0), round(name_bx), round(ry0 + round(32 * s)))
		ass:txt(name_ax, top_cy, 4, ass_escape(t.name), {
			size = round(13 * s),
			color = bgt,
			opacity = t.enabled and 1 or 0.6,
			bold = t.enabled,
			clip = name_clip,
		})

		local toggle_rect = {ax = rx0, ay = ry0, bx = rx1, by = ry0 + round(31 * s)}
		cursor:zone('primary_down', toggle_rect, function()
			mp.commandv('script-message-to', 'audio_mixer', 'toggle-track', tostring(t.id))
		end)

		-- Bottom half: 0% - 100% Volume Slider Bar
		local bar_ax = rx0 + round(12 * s)
		local bar_bx = rx1 - round(12 * s)
		local bar_cy = ry0 + round(43 * s)
		local bar_h = round(6 * s)
		local bar_ay = bar_cy - bar_h / 2
		local bar_by = bar_cy + bar_h / 2
		local bar_r = bar_h / 2

		ass:rect(bar_ax, bar_ay, bar_bx, bar_by, {
			color = bg,
			opacity = 0.75,
			radius = bar_r,
			border = 1,
			border_color = config.color.window_border,
		})

		local frac = clamp(0, t.volume or 1, 1)
		local fill_bx = bar_ax + (bar_bx - bar_ax) * frac
		if fill_bx > bar_ax + 2 then
			ass:rect(bar_ax, bar_ay, fill_bx, bar_by, {
				color = t.enabled and fg or config.color.window_border,
				opacity = t.enabled and 0.95 or 0.6,
				radius = bar_r,
			})
		end

		local slider_rect = {ax = rx0, ay = ry0 + round(31 * s), bx = rx1, by = ry1}
		local slider_hover = get_point_to_rectangle_proximity(cursor, slider_rect) <= 0
		local is_dragging = self.drag_track and self.drag_track.id == t.id
		local knob_r = (is_dragging or slider_hover) and round(6.5 * s) or round(5 * s)
		ass:circle(fill_bx, bar_cy, knob_r, {
			color = bgt,
			opacity = t.enabled and 1 or 0.65,
		})

		cursor:zone('primary_down', slider_rect, function()
			local now = mp.get_time()
			if (now - self.last_slider_click_time) < 0.35 and self.last_slider_track_id == t.id then
				self.last_slider_click_time = 0
				self.last_slider_track_id = nil
				self.drag_track = nil
				t.volume = 1.0
				t.enabled = true
				mp.commandv('script-message-to', 'audio_mixer', 'set-volume', tostring(t.id), '1.00', '1')
				request_render()
				return
			end
			self.last_slider_click_time = now
			self.last_slider_track_id = t.id
			self.drag_track = {id = t.id, bar_ax = bar_ax, bar_bx = bar_bx, volume = t.volume}
			self:update_drag_volume(false)
			cursor:once('primary_up', function()
				if self.drag_track then
					self:update_drag_volume(true)
					self.drag_track = nil
					request_render()
				end
			end)
		end)

		cursor:zone('wheel_up', slider_rect, function()
			local next_vol = math.min(1.0, (math.floor((t.volume or 1) * 100 + 0.5) + 5) / 100)
			t.volume = next_vol
			t.enabled = true
			mp.commandv('script-message-to', 'audio_mixer', 'set-volume', tostring(t.id), string.format('%.2f', next_vol), '0')
			request_render()
		end)

		cursor:zone('wheel_down', slider_rect, function()
			local next_vol = math.max(0.0, (math.floor((t.volume or 1) * 100 + 0.5) - 5) / 100)
			t.volume = next_vol
			if next_vol > 0 then t.enabled = true end
			mp.commandv('script-message-to', 'audio_mixer', 'set-volume', tostring(t.id), string.format('%.2f', next_vol), '0')
			request_render()
		end)
	end

	return ass
end

return AudioMixer
