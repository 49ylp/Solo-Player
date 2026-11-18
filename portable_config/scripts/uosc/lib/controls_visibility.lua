local CUSTOM_LABELS = {
	menu = 'Menu Button',
	['button:loop_cycle'] = 'Loop / Repeat',
	['button:audio_mixer'] = 'Audio Mixer',
	['button:pip_toggle'] = 'Picture-in-Picture',
	['button:rotator'] = 'Video Rotation',
	['button:sleep_timer'] = 'Sleep Timer',
	speed = 'Playback Speed Slider',
	volume = 'Volume Bar',
}

local controls_visibility = {
	hidden = {},
	state_file = mp.command_native({'expand-path', '~~/script-opts/controls_hidden.json'}),
}

function controls_visibility:load()
	self.hidden = {}
	if not self.state_file then return end
	local f = io.open(self.state_file, 'r')
	if not f then return end
	local raw = f:read('*a')
	f:close()
	local parsed = raw and raw ~= '' and utils.parse_json(raw) or nil
	if type(parsed) == 'table' then
		for k, v in pairs(parsed) do
			if type(k) == 'string' and v == true then
				self.hidden[k] = true
			end
		end
	end
end

function controls_visibility:save()
	if not self.state_file then return end
	local f, err = io.open(self.state_file, 'w')
	if not f then
		msg.warn('Failed to save hidden controls: ' .. tostring(err))
		return
	end
	local payload = next(self.hidden) ~= nil and utils.format_json(self.hidden) or '{}'
	f:write(payload or '{}')
	f:close()
end

---@param id? string
---@return boolean
function controls_visibility:is_hidden(id)
	return id ~= nil and self.hidden[id] == true
end

function controls_visibility:apply()
	if Elements then
		Elements:maybe('controls', 'reflow')
	end
	if Manager then
		Manager:disable('customizer', self.hidden['volume'] and 'volume' or '')
	end
	request_render()
end

---@param id string
function controls_visibility:toggle(id)
	if not id or id == '' then return end
	if self.hidden[id] then
		self.hidden[id] = nil
	else
		self.hidden[id] = true
	end
	self:save()
	self:apply()
end

function controls_visibility:reset()
	self.hidden = {}
	self:save()
	self:apply()
end

---@return MenuDataItem[]
function controls_visibility:build_menu_items()
	local items = {}
	local seen = {}
	local hidden_count = 0

	if Elements and Elements.controls and Elements.controls.controls then
		for _, control in ipairs(Elements.controls.controls) do
			if control.kind ~= 'gap' and control.kind ~= 'space' and control.id and not seen[control.id] then
				seen[control.id] = true
				local hidden = self:is_hidden(control.id)
				if hidden then hidden_count = hidden_count + 1 end
				local title = CUSTOM_LABELS[control.id] or control.label or control.id
				items[#items + 1] = {
					title = title,
					icon = hidden and 'check_box_outline_blank' or 'check_box',
					active = not hidden,
					hint = hidden and 'Hidden' or 'Shown',
					value = control.id,
					keep_open = true,
				}
			end
		end
	end

	if itable_index_of({'left', 'right'}, options.volume) then
		local hidden = self:is_hidden('volume')
		if hidden then hidden_count = hidden_count + 1 end
		items[#items + 1] = {
			title = CUSTOM_LABELS.volume,
			icon = hidden and 'check_box_outline_blank' or 'check_box',
			active = not hidden,
			hint = hidden and 'Hidden' or 'Shown',
			value = 'volume',
			keep_open = true,
		}
	end

	if #items > 0 then
		items[#items].separator = true
	end

	items[#items + 1] = {
		title = 'Show All Buttons (Reset)',
		icon = 'restart_alt',
		hint = hidden_count > 0 and (hidden_count .. ' hidden') or 'All shown',
		value = '__reset__',
		keep_open = true,
	}

	return items
end

function controls_visibility:toggle_menu()
	if Menu:is_open('customize_buttons') then
		Menu:close()
		return
	end

	local parent_anchor = Elements.menu and Elements.menu.anchor or nil
	local menu
	local function update_menu()
		if menu and not menu.destroyed then
			menu:update_items(self:build_menu_items())
		end
	end

	menu = Menu:open({
		type = 'customize_buttons',
		title = 'Show / Hide Buttons',
		footnote = 'Click any button to show or hide it live',
		keep_open = true,
		items = self:build_menu_items(),
	}, function(event)
		if event.type == 'activate' then
			if event.value == '__reset__' then
				self:reset()
			else
				self:toggle(event.value)
			end
			if state.fullscreen then
				Elements:flash({'controls', 'volume'})
			end
			update_menu()
		elseif event.type == 'close' then
			menu:close()
		end
	end, {
		mouse_nav = true,
		anchor = parent_anchor,
	})
end

controls_visibility:load()

return controls_visibility
