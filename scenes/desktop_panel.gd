extends PanelContainer

signal resume_requested
signal recenter_requested
signal home_requested
signal quit_requested

var desktop_viewer: DesktopViewer
var _modes: Array = []
var _dpi_options: Array = [100, 125, 150, 175, 200]
var _orig_size := Vector2i(1920, 1080)
var _syncing := false


func _ready() -> void:
	%MonitorOption.item_selected.connect(_on_monitor_selected)
	%RefreshMonitors.pressed.connect(func():
		if desktop_viewer:
			desktop_viewer.refresh_monitors()
	)
	%SuperScreenCheck.toggled.connect(func(enabled: bool):
		if not _syncing and desktop_viewer:
			desktop_viewer.set_super_screen(enabled)
	)
	%BlackoutCheck.toggled.connect(func(enabled: bool):
		if not _syncing and desktop_viewer:
			desktop_viewer.set_blackout(enabled)
	)
	%PresetRecommended.pressed.connect(func():
		if desktop_viewer:
			desktop_viewer.apply_vr_recommended_preset()
			sync_from_viewer()
	)

	%Aspect169.pressed.connect(func(): _on_aspect_selected("16:9"))
	%Aspect1610.pressed.connect(func(): _on_aspect_selected("16:10"))
	%Aspect219.pressed.connect(func(): _on_aspect_selected("21:9"))
	%Aspect43.pressed.connect(func(): _on_aspect_selected("4:3"))
	%AspectNative.pressed.connect(func(): _on_aspect_selected("原屏"))
	%ResolutionOption.item_selected.connect(_on_resolution_selected)

	%Dpi100.pressed.connect(func(): _on_dpi_selected(100))
	%Dpi125.pressed.connect(func(): _on_dpi_selected(125))
	%Dpi150.pressed.connect(func(): _on_dpi_selected(150))
	%Dpi175.pressed.connect(func(): _on_dpi_selected(175))
	%Dpi200.pressed.connect(func(): _on_dpi_selected(200))

	%ShapeCurved.pressed.connect(func():
		if desktop_viewer:
			desktop_viewer.set_curved(true)
	)
	%ShapeFlat.pressed.connect(func():
		if desktop_viewer:
			desktop_viewer.set_curved(false)
	)
	%ZoomOut.pressed.connect(func():
		if desktop_viewer:
			desktop_viewer.zoom_out()
			_sync_zoom_label()
	)
	%ZoomReset.pressed.connect(func():
		if desktop_viewer:
			desktop_viewer.reset_zoom()
			_sync_zoom_label()
	)
	%ZoomIn.pressed.connect(func():
		if desktop_viewer:
			desktop_viewer.zoom_in()
			_sync_zoom_label()
	)
	%RecenterButton.pressed.connect(func(): recenter_requested.emit())
	%Fps30.pressed.connect(func(): _apply_fps(30))
	%Fps60.pressed.connect(func(): _apply_fps(60))
	%StereoMono.pressed.connect(func():
		if desktop_viewer:
			desktop_viewer.set_stereo_mode(0)
	)
	%StereoSBS.pressed.connect(func():
		if desktop_viewer:
			desktop_viewer.set_stereo_mode(1)
	)
	%StereoTB.pressed.connect(func():
		if desktop_viewer:
			desktop_viewer.set_stereo_mode(2)
	)
	%SwapEyesCheck.toggled.connect(func(enabled: bool):
		if not _syncing and desktop_viewer:
			desktop_viewer.set_swap_eyes(enabled)
	)
	%ResumeButton.pressed.connect(func(): resume_requested.emit())
	%HomeButton.pressed.connect(func(): home_requested.emit())
	%QuitButton.pressed.connect(func(): quit_requested.emit())


func bind_viewer(viewer: DesktopViewer) -> void:
	desktop_viewer = viewer
	if not desktop_viewer:
		return
	desktop_viewer.monitors_changed.connect(_on_monitors_changed)
	desktop_viewer.display_info_changed.connect(_on_display_info_changed)
	desktop_viewer.status_changed.connect(_on_status_changed)
	desktop_viewer.desktop_error.connect(_on_desktop_error)
	sync_from_viewer()


func sync_from_viewer() -> void:
	if not desktop_viewer:
		return
	_syncing = true
	%SuperScreenCheck.set_pressed_no_signal(desktop_viewer.is_super_screen())
	%BlackoutCheck.set_pressed_no_signal(desktop_viewer.is_blackout_enabled())
	%ShapeCurved.set_pressed_no_signal(desktop_viewer.is_curved())
	%ShapeFlat.set_pressed_no_signal(not desktop_viewer.is_curved())
	var fps := desktop_viewer.get_target_fps()
	%Fps30.set_pressed_no_signal(fps <= 30)
	%Fps60.set_pressed_no_signal(fps > 30)
	var sm := desktop_viewer.get_stereo_mode()
	%StereoMono.set_pressed_no_signal(sm == 0)
	%StereoSBS.set_pressed_no_signal(sm == 1)
	%StereoTB.set_pressed_no_signal(sm == 2)
	%SwapEyesCheck.set_pressed_no_signal(desktop_viewer.are_eyes_swapped())
	_sync_zoom_label()
	_sync_aspect_buttons(desktop_viewer.get_aspect_pref())
	_sync_dpi_buttons(desktop_viewer.get_target_dpi())
	_on_monitors_changed(desktop_viewer.get_monitors())
	var dinfo := desktop_viewer.get_display_info()
	if not dinfo.is_empty():
		_apply_display_info(dinfo)
	else:
		_populate_resolution_options(desktop_viewer.get_aspect_pref(), desktop_viewer.get_target_resolution())
	%StatusLabel.text = desktop_viewer.get_status_summary()
	_syncing = false


func _sync_zoom_label() -> void:
	if desktop_viewer:
		%ZoomReset.text = "%d%%" % int(round(desktop_viewer.get_screen_scale() * 100.0))


func _sync_aspect_buttons(aspect: String) -> void:
	%Aspect169.set_pressed_no_signal(aspect == "16:9")
	%Aspect1610.set_pressed_no_signal(aspect == "16:10")
	%Aspect219.set_pressed_no_signal(aspect == "21:9")
	%Aspect43.set_pressed_no_signal(aspect == "4:3")
	%AspectNative.set_pressed_no_signal(aspect == "原屏")


func _sync_dpi_buttons(target_dpi: int) -> void:
	var btns := {
		100: %Dpi100,
		125: %Dpi125,
		150: %Dpi150,
		175: %Dpi175,
		200: %Dpi200,
	}
	var allowed := {}
	for v in _dpi_options:
		allowed[int(v)] = true
	for dpi_val in btns:
		var btn: Button = btns[dpi_val]
		btn.disabled = not allowed.is_empty() and not allowed.has(dpi_val)
		btn.set_pressed_no_signal(dpi_val == target_dpi)


func _filter_modes_for_aspect(aspect: String) -> Array:
	if _modes.is_empty():
		return []
	var out: Array = []
	var orig_ratio := float(_orig_size.x) / float(maxi(1, _orig_size.y))
	for m in _modes:
		if not (m is Dictionary):
			continue
		var mw := int(m.get("w", 0))
		var mh := int(m.get("h", 0))
		if mw <= 0 or mh <= 0:
			continue
		if aspect == "原屏":
			var r := float(mw) / float(mh)
			if bool(m.get("native", false)) or absf(r - orig_ratio) < 0.04:
				out.append(m)
		elif str(m.get("aspect", "")) == aspect:
			out.append(m)
	return out


func _populate_resolution_options(aspect: String, target_res: Vector2i) -> void:
	%ResolutionOption.clear()
	var filtered := _filter_modes_for_aspect(aspect)
	if filtered.is_empty():
		if _modes.is_empty():
			%ResolutionOption.add_item("%d×%d" % [target_res.x, target_res.y])
			%ResolutionOption.set_item_metadata(0, target_res)
			%ResolutionOption.select(0)
			return
		filtered = _modes

	var selected_idx := 0
	var best_diff := 99999999
	for i in filtered.size():
		var m: Dictionary = filtered[i]
		var mw := int(m.get("w", 0))
		var mh := int(m.get("h", 0))
		var hz := int(m.get("hz", 60))
		var tag := " [原屏]" if bool(m.get("native", false)) else ""
		%ResolutionOption.add_item("%d×%d @%dHz%s" % [mw, mh, hz, tag])
		%ResolutionOption.set_item_metadata(i, Vector2i(mw, mh))
		var diff := absi(mw - target_res.x) + absi(mh - target_res.y)
		if diff < best_diff:
			best_diff = diff
			selected_idx = i
	%ResolutionOption.select(selected_idx)


func _on_aspect_selected(aspect: String) -> void:
	if _syncing or not desktop_viewer:
		return
	var filtered := _filter_modes_for_aspect(aspect)
	var chosen := desktop_viewer.get_target_resolution()
	if not filtered.is_empty():
		# Prefer 1920x1080 for 16:9, otherwise pick highest resolution in that aspect (or native)
		var pref_w := 1920 if aspect == "16:9" else int(filtered[0].get("w", 1920))
		var best_diff := 99999999
		for m in filtered:
			var mw := int(m.get("w", 0))
			var mh := int(m.get("h", 0))
			var diff := absi(mw - pref_w)
			if diff < best_diff:
				best_diff = diff
				chosen = Vector2i(mw, mh)
	_populate_resolution_options(aspect, chosen)
	desktop_viewer.set_super_resolution(chosen.x, chosen.y, aspect)


func _on_resolution_selected(index: int) -> void:
	if _syncing or not desktop_viewer:
		return
	var meta = %ResolutionOption.get_item_metadata(index)
	if meta is Vector2i:
		desktop_viewer.set_super_resolution(meta.x, meta.y, desktop_viewer.get_aspect_pref())


func _on_dpi_selected(dpi: int) -> void:
	if _syncing or not desktop_viewer:
		return
	desktop_viewer.set_super_dpi(dpi)


func _apply_fps(fps: int) -> void:
	if _syncing or not desktop_viewer:
		return
	desktop_viewer.set_quality(desktop_viewer.get_max_width(), fps)


func _on_monitor_selected(index: int) -> void:
	if not _syncing and desktop_viewer:
		desktop_viewer.set_monitor(index)


func _on_monitors_changed(monitors: Array) -> void:
	%MonitorOption.clear()
	if monitors.is_empty():
		%MonitorOption.add_item("主显示器 (自动)")
		%MonitorOption.select(0)
		return
	for i in monitors.size():
		var m: Dictionary = monitors[i]
		var w := int(m.get("w", 0))
		var h := int(m.get("h", 0))
		var primary_tag := " [主屏]" if bool(m.get("primary", false)) else ""
		%MonitorOption.add_item("显示器 %d (%dx%d)%s" % [i + 1, w, h, primary_tag])
	var selected := clampi(desktop_viewer.get_monitor_index() if desktop_viewer else 0, 0, monitors.size() - 1)
	%MonitorOption.select(selected)


func _on_display_info_changed(info: Dictionary) -> void:
	_syncing = true
	_apply_display_info(info)
	_syncing = false


func _apply_display_info(info: Dictionary) -> void:
	if info.has("orig_w") and info.has("orig_h"):
		_orig_size = Vector2i(int(info.get("orig_w", 1920)), int(info.get("orig_h", 1080)))
	if info.get("dpi_options") is Array:
		_dpi_options = info.get("dpi_options")
	if info.get("modes") is Array:
		_modes = info.get("modes")

	var cur_dpi := int(info.get("cur_dpi", desktop_viewer.get_target_dpi() if desktop_viewer else 150))
	_sync_dpi_buttons(cur_dpi)

	if desktop_viewer:
		var cw := int(info.get("cur_w", desktop_viewer.get_target_resolution().x))
		var ch := int(info.get("cur_h", desktop_viewer.get_target_resolution().y))
		_populate_resolution_options(desktop_viewer.get_aspect_pref(), Vector2i(cw, ch))
		%BlackoutCheck.set_pressed_no_signal(desktop_viewer.is_blackout_enabled())
		%SuperScreenCheck.set_pressed_no_signal(desktop_viewer.is_super_screen())

	var ow := _orig_size.x
	var oh := _orig_size.y
	var odpi := int(info.get("orig_dpi", 100))
	%DpiHint.text = "原屏 %dx%d · %d%%（退出自动还原）" % [ow, oh, odpi]


func _on_status_changed(text: String) -> void:
	%StatusLabel.add_theme_color_override("font_color", Color(0.63, 0.84, 0.93, 1))
	%StatusLabel.text = text


func _on_desktop_error(message: String) -> void:
	%StatusLabel.add_theme_color_override("font_color", Color(1.0, 0.55, 0.5, 1))
	%StatusLabel.text = message
