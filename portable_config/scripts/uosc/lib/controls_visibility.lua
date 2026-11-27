local CUSTOM_LABELS = {
	menu = 'Menu Button',
	prev = 'Previous Track / File',
	['button:frame_back'] = 'Step Backward (Frame)',
	['button:seek_back'] = 'Seek Backward (Seconds)',
	['play-pause'] = 'Play / Pause',
	['button:seek_forward'] = 'Seek Forward (Seconds)',
	['button:frame_forward'] = 'Step Forward (Frame)',
	next = 'Next Track / File',
	['button:loop_cycle'] = 'Loop / Repeat',
	['button:audio_mixer'] = 'Audio Mixer',
	['button:pip_toggle'] = 'Picture-in-Picture',
	['button:rotator'] = 'Video Rotation',
	['button:editor_launch'] = 'Video Editor',
	['button:sleep_timer'] = 'Sleep Timer',
	['button:updater'] = 'Updates & Auto-Update',
	speed = 'Playback Speed Slider',
	volume = 'Volume Bar',
	subtitles = 'Subtitles Menu',
	items = 'Playlist / File Browser',
	fullscreen = 'Fullscreen Toggle',
}

local controls_visibility = {
	hidden = {},
	state_file = mp.command_native({'expand-path', '~~/script-opts/controls_hidden.json'}),
}

function controls_visibility:load()
	self.hidden = {}
	if not self.state_file then return end
	local f = io.open(self.state_file, 'r')
	if f then
		local raw = f:read('*a')
		f:close()
		local parsed = raw and raw ~= '' and utils.parse_json(raw) or nil
		if type(parsed) == 'table' then
			for k, v in pairs(parsed) do
				if type(k) == 'string' then
					if v == true then
						self.hidden[k] = true
					elseif v == false then
						self.hidden[k] = false
					end
				end
			end
		end
	end

	-- By default, if seek buttons are enabled and user hasn't explicitly set prev/next, hide prev/next
	if self.hidden['prev'] == nil and self.hidden['button:seek_back'] ~= true then
		self.hidden['prev'] = true
	end
	if self.hidden['next'] == nil and self.hidden['button:seek_forward'] ~= true then
		self.hidden['next'] = true
	end
end

function controls_visibility:save()
	if not self.state_file then return end
	local f, err = io.open(self.state_file, 'w')
	if not f then
		msg.warn('Failed to save hidden controls: ' .. tostring(err))
		return
	end
	local to_save = {}
	for k, v in pairs(self.hidden) do
		if v == true or v == false then
			to_save[k] = v
		end
	end
	local payload = next(to_save) ~= nil and utils.format_json(to_save) or '{}'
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
	if self:is_hidden(id) then
		self.hidden[id] = false
	else
		self.hidden[id] = true
	end

	-- If seek buttons are toggled, synchronize prev and next automatically:
	-- When seek buttons are shown, prev/next are hidden in their place.
	-- When seek buttons are both hidden, prev/next re-appear.
	if id == 'button:seek_back' or id == 'button:seek_forward' then
		local seek_active = not self:is_hidden('button:seek_back') or not self:is_hidden('button:seek_forward')
		if seek_active then
			if self.hidden['prev'] ~= false then self.hidden['prev'] = true end
			if self.hidden['next'] ~= false then self.hidden['next'] = true end
		else
			if self.hidden['prev'] == true then self.hidden['prev'] = false end
			if self.hidden['next'] == true then self.hidden['next'] = false end
		end
	end

	self:save()
	self:apply()
end

function controls_visibility:reset()
	self.hidden = {
		prev = true,
		next = true,
	}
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

	do
		local hidden = self:is_hidden('button:updater')
		if hidden then hidden_count = hidden_count + 1 end
		items[#items + 1] = {
			title = CUSTOM_LABELS['button:updater'] or 'Updates & Auto-Update',
			icon = hidden and 'check_box_outline_blank' or 'check_box',
			active = not hidden,
			hint = hidden and 'Hidden' or 'Shown',
			value = 'button:updater',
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
