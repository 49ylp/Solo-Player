local VolumeControl = require('elements/VolumeControl')
local ZoomControl = class(VolumeControl)

function ZoomControl:new() return Class.new(self) end

function ZoomControl:init()
	VolumeControl.init(self, {id = 'zoom_control', render_order = 7})
	self.zoom = {}
	self:observe_mp_property('user-data/solo-video-zoom', 'native', function(_, value)
		self.zoom = value or {}
		self:update_dimensions()
		request_render()
	end)
	self:update_dimensions()
end

function ZoomControl:update_dimensions()
	local volume = Elements.volume_control
	local gap = round(4 * state.scale)
	if volume and volume.enabled and volume.bx > volume.ax then
		self:set_coordinates(volume.ax, volume.ay - volume.height - gap, volume.bx, volume.ay - gap)
	else
		local height = round(options.controls_size * state.scale)
		local right = display.width - round(16 * state.scale)
		local controls = Elements.controls
		local bottom = (controls and controls.ay or display.height - height) - gap
		self:set_coordinates(right - round(height * 3.2), bottom - height, right, bottom)
	end
end

function ZoomControl:on_display() self:update_dimensions() end
function ZoomControl:on_controls_reflow() self:update_dimensions() end

function ZoomControl:get_visibility()
	if not self.zoom or (not self.zoom.visible and not self.pressed) then return 0 end
	return Elements.curtain.opacity > 0 and 0 or 1
end

function ZoomControl:set_from_cursor()
	local span = self.slider_rect.bx - self.slider_rect.ax
	if span > 0 then
		local fraction = clamp(0, (cursor.x - self.slider_rect.ax) / span, 1)
		mp.commandv('script-message-to', 'video_zoom', 'set-fraction', fraction)
	end
end

function ZoomControl:render()
	if self:get_visibility() <= 0 or self.width <= 0 or self.height <= 0 then return end
	cursor:zone('primary_down', self.mute_rect, function()
		mp.commandv('script-binding', 'video_zoom/reset')
	end)
	cursor:zone('primary_down', self.slider_rect, function()
		self.pressed = true
		self:set_from_cursor()
		cursor:once('primary_up', function()
			self.pressed = false
			request_render()
		end)
	end)
	local fraction = self.zoom.fraction or 0
	return self:draw_slider(1, 'zoom_in', false, round(100 * 2 ^ (fraction * 2)) .. '%', fraction)
end

return ZoomControl

