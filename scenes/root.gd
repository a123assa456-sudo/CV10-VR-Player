extends Node3D

class Switch:
	var pressed := false
	var just_pressed := false
	var just_released := false

	func update(active: bool) -> void:
		just_pressed = active and not pressed
		just_released = pressed and not active
		pressed = active


const STICK_DEAD_ZONE := 0.23
const CURSOR_SPEED := 650.0
const WHEEL_SEEK_SECONDS := 5.0
const RIGHT_DRAG_THRESHOLD := 6.0
const LIBRARY_SCALE := 1.4
const PLAYBACK_HINT_TEXT := "单击右键 显示/隐藏控制界面  ·  按住右键拖动 调整视角"
const DESKTOP_HINT_TEXT := "已开启虚拟超级屏 · 电脑端已黑屏防窥 · F10/Ctrl+Alt+M 调分辨率与缩放 · Ctrl+Alt+B 开关黑屏 · Ctrl+Alt+H 退出并恢复"

@onready var menu_pointer: RayCast3D = $FlatView/RayCast3D
@onready var menu_view: MenuView = $MenuView
@onready var video_node: VideoNode = $VideoNode
@onready var desktop_viewer: DesktopViewer = $DesktopViewer
@onready var volume_indicator = $VolumeIndicator3D

var vr_stuff: Node3D
var menu_hand: XRController3D
var _menu_transform_base: Transform3D
var _desktop_look := false
var _mouse_pointer := false
var _right_button_down := false
var _view_dragging := false
var _pending_right_motion := Vector2.ZERO
var _gamepad_click_device := -1
var _opened_xr_session := false
var _dashboard_command_pid := -1
var _left_trigger := Switch.new()
var _right_trigger := Switch.new()
var _seek_left := Switch.new()
var _seek_right := Switch.new()
var _scroll_remaining := 0.0
var _quitting := false
var _playback_hint: Label3D
var _playback_hint_time := 0.0
var _stream_status_text := ""
var _show_hint_after_stream := false
var _xr_viewport: SubViewport
var _pc_privacy_layer: CanvasLayer
var _pc_privacy_mode := false
var _window_parked := false
var _saved_window_pos := Vector2i.ZERO
var _parked_msec := 0
var _desktop_focus_retry_until := 0
var _desktop_focus_retry_last := 0


func _ready() -> void:
	get_tree().auto_accept_quit = false
	var interface := XRServer.find_interface("OpenXR") as OpenXRInterface
	if interface and interface.is_initialized():
		DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_DISABLED)
		get_viewport().physics_object_picking = false
		_xr_viewport = SubViewport.new()
		_xr_viewport.name = "XRViewport"
		_xr_viewport.use_xr = true
		_xr_viewport.own_world_3d = false
		_xr_viewport.physics_object_picking = false
		_xr_viewport.render_target_update_mode = SubViewport.UPDATE_ALWAYS
		add_child(_xr_viewport)
		menu_view.pointer = menu_pointer
		$FlatView.remove_child(menu_pointer)
		vr_stuff = preload("res://scenes/vr_stuff.tscn").instantiate()
		_xr_viewport.add_child(vr_stuff)
		menu_hand = vr_stuff.right_hand
		menu_hand.add_child(menu_pointer)
		vr_stuff.left_hand.button_pressed.connect(_on_left_btn_pressed)
		vr_stuff.right_hand.button_pressed.connect(_on_right_btn_pressed)
		interface.session_visible.connect(_on_xr_visible)
		interface.session_focussed.connect(_on_xr_focused)
		menu_view.set_cursor_mode(true)
		print("CV10 Player: OpenXR initialized")
	else:
		DisplayServer.window_set_vsync_mode(DisplayServer.VSYNC_ENABLED)
		print("CV10 Player: desktop mode")

	_init_playback_hint()
	_init_pc_privacy_layer()
	get_window().focus_entered.connect(_on_window_focus)
	get_window().focus_exited.connect(_on_window_blur)
	get_window().files_dropped.connect(_on_files_dropped)
	get_window().close_requested.connect(quit_app)
	Input.joy_connection_changed.connect(_on_gamepad_connection_changed)
	menu_view.menu.recenter_requested.connect(_recenter_view)
	menu_view.menu.home_requested.connect(_return_to_home)
	menu_view.menu.quit_requested.connect(quit_app)
	menu_view.menu.playback_started.connect(_on_playback_started)
	menu_view.menu.pc_privacy_toggled.connect(set_pc_privacy_mode)
	menu_view.menu.desktop_mode_requested.connect(_enter_desktop_mode)
	menu_view.menu.resume_desktop_requested.connect(_close_desktop_menu)
	desktop_viewer.hotkey_triggered.connect(_on_desktop_hotkey)
	desktop_viewer.desktop_error.connect(_on_desktop_error)
	video_node.media_opened.connect(_dim_background)
	video_node.stream_status_changed.connect(_on_stream_status_changed)
	_menu_transform_base = menu_view.transform
	menu_view.menu.library.visibility_changed.connect(_on_menu_surface_changed)
	menu_view.menu.get_node("FolderDialog").visibility_changed.connect(_on_menu_surface_changed)
	set_pc_privacy_mode(video_node.get_pc_privacy_mode())
	show_menu()

	var files := _startup_media_files()
	if not files.is_empty():
		_on_files_dropped(files)
	else:
		menu_view.menu.library.show_library.call_deferred()
	_ensure_nolo_home_registration()


func _notification(what: int) -> void:
	if what == NOTIFICATION_WM_CLOSE_REQUEST:
		quit_app()


func _init_playback_hint() -> void:
	_playback_hint = Label3D.new()
	var font := SystemFont.new()
	font.font_names = PackedStringArray(["Microsoft YaHei", "SimHei", "Noto Sans CJK SC", "Arial"])
	_playback_hint.font = font
	_playback_hint.font_size = 34
	_playback_hint.outline_size = 6
	_playback_hint.pixel_size = 0.0011
	_playback_hint.no_depth_test = true
	_playback_hint.render_priority = 5
	_playback_hint.modulate = Color(0.92, 0.97, 1.0, 0.95)
	_playback_hint.text = "单击右键 显示/隐藏控制界面  ·  按住右键拖动 调整视角"
	_playback_hint.visible = false
	_playback_hint.transform = Transform3D(Basis.IDENTITY, Vector3(0.0, -0.26, -1.25))
	_active_camera().add_child(_playback_hint)


func _show_playback_hint(text: String = "", duration: float = 3.5) -> void:
	if not _playback_hint:
		return
	_playback_hint.transform = Transform3D(Basis.IDENTITY, Vector3(0.0, -0.26, -1.25))
	if not text.is_empty():
		_playback_hint.text = text
		_playback_hint.visible = true
		_playback_hint_time = duration
		return
	if not _stream_status_text.is_empty():
		_show_hint_after_stream = true
		_playback_hint.text = _stream_status_text
		_playback_hint.visible = true
		_playback_hint_time = -1.0
		return
	_playback_hint.text = PLAYBACK_HINT_TEXT
	_playback_hint.visible = true
	_playback_hint_time = duration


func _hide_playback_hint() -> void:
	if _playback_hint:
		_playback_hint.visible = false
	_playback_hint_time = 0.0


func _on_stream_status_changed(text: String) -> void:
	if text == _stream_status_text:
		return
	_stream_status_text = text
	if not _playback_hint:
		return
	if not text.is_empty():
		_playback_hint.text = text
		_playback_hint.transform = Transform3D(Basis.IDENTITY, Vector3(0.0, -0.26, -1.25))
		_playback_hint.visible = true
		_playback_hint_time = -1.0
	else:
		var should_show := _show_hint_after_stream
		_show_hint_after_stream = false
		_playback_hint.text = PLAYBACK_HINT_TEXT
		if should_show and not is_menu_open() and video_node.has_active_media() and not desktop_viewer.is_active():
			_show_playback_hint()
		else:
			_hide_playback_hint()


func quit_app() -> void:
	if _quitting:
		return
	_quitting = true
	_hide_playback_hint()
	desktop_viewer.stop_capture()
	_restore_window_from_desktop()
	video_node.stop_playback()
	if menu_view and menu_view.menu and menu_view.menu.library:
		menu_view.menu.library.cancel_background_jobs()
	await get_tree().process_frame
	get_tree().quit(0)


func _return_to_home() -> void:
	_hide_playback_hint()
	var was_desktop := desktop_viewer.is_active()
	if was_desktop:
		desktop_viewer.stop_capture()
		_restore_window_from_desktop()
	video_node.stop_playback()
	$WorldEnvironment.environment.sky.sky_material.set_shader_parameter("brightness", 1.0)
	menu_view.menu.library.show_library()
	show_menu()
	if was_desktop and vr_stuff != null:
		get_window().grab_focus()


func _on_playback_started() -> void:
	if desktop_viewer.is_active():
		desktop_viewer.stop_capture()
		_restore_window_from_desktop()
	hide_menu()
	_show_playback_hint()


func _startup_media_files() -> PackedStringArray:
	var result := PackedStringArray()
	for arg in OS.get_cmdline_user_args():
		if arg.get_extension().to_lower() in VideoNode.FILE_EXTS and FileAccess.file_exists(arg):
			result.append(arg)
	if not result.is_empty():
		return result
	for arg in OS.get_cmdline_args():
		if not arg.begins_with("-") and arg.get_extension().to_lower() in VideoNode.FILE_EXTS and FileAccess.file_exists(arg):
			result.append(arg)
	return result


func _on_xr_visible() -> void:
	print("CV10 Player: OpenXR session visible")
	if _opened_xr_session:
		return
	_opened_xr_session = true
	_hide_steamvr_dashboard()
	await get_tree().process_frame
	_recenter_view()


func _on_xr_focused() -> void:
	print("CV10 Player: OpenXR session focused")


func _find_steamvr_vrcmd() -> String:
	var env_tool := OS.get_environment("CV10_STEAMVR_VRCMD")
	if not env_tool.is_empty() and FileAccess.file_exists(env_tool):
		return env_tool
	var vrpath := OS.get_environment("LOCALAPPDATA").path_join("openvr/openvrpaths.vrpath")
	if not FileAccess.file_exists(vrpath):
		return ""
	var parsed = JSON.parse_string(FileAccess.get_file_as_string(vrpath))
	if not (parsed is Dictionary):
		return ""
	for runtime in parsed.get("runtime", []):
		var candidate := str(runtime).path_join("bin/win64/vrcmd.exe")
		if FileAccess.file_exists(candidate):
			return candidate
	return ""


func _hide_steamvr_dashboard() -> void:
	var tool := _find_steamvr_vrcmd()
	if not vr_stuff or tool.is_empty():
		return
	if _dashboard_command_pid > 0 and OS.is_process_running(_dashboard_command_pid):
		return
	_dashboard_command_pid = OS.create_process(tool, PackedStringArray(["--hidedashboard"]))
	if _dashboard_command_pid > 0:
		print("CV10 Player: requested SteamVR dashboard dismissal")


func _ensure_nolo_home_registration() -> void:
	if OS.get_name() != "Windows":
		return
	var app_dir := OS.get_executable_path().get_base_dir()
	var manifest_path := app_dir.path_join("cv10_vr_player.vrmanifest")
	var register_exe := app_dir.path_join("RegisterNoloHome.exe")
	if FileAccess.file_exists(manifest_path) and FileAccess.file_exists(register_exe):
		OS.create_process(register_exe, PackedStringArray(["--ensure", "--silent", "--no-elevate"]))


func _dim_background(_file_name: String) -> void:
	$WorldEnvironment.environment.sky.sky_material.set_shader_parameter("brightness", 0.28)


func _on_files_dropped(files: PackedStringArray) -> void:
	if not files.is_empty() and FileAccess.file_exists(files[0]):
		if desktop_viewer.is_active():
			desktop_viewer.stop_capture()
			_restore_window_from_desktop()
		if video_node.load_media_file(files[0]):
			menu_view.dismiss_dialog()
			_on_playback_started()


func _enter_desktop_mode() -> void:
	_hide_playback_hint()
	video_node.stop_playback()
	menu_view.menu.library.hide()
	hide_menu()
	$WorldEnvironment.environment.sky.sky_material.set_shader_parameter("brightness", 0.22)
	if not desktop_viewer.start_capture(vr_stuff != null, vr_stuff != null):
		_return_to_home()
		return
	desktop_viewer.recenter_view(_view_alignment())
	_show_playback_hint(DESKTOP_HINT_TEXT, 5.0)
	if vr_stuff != null:
		_park_window_for_desktop()
		desktop_viewer.focus_desktop_window()


func _park_window_for_desktop() -> void:
	if vr_stuff == null or _window_parked:
		return
	_saved_window_pos = DisplayServer.window_get_position()
	_window_parked = true
	_parked_msec = Time.get_ticks_msec()
	_reset_right_drag()
	_mouse_pointer = false
	Input.mouse_mode = Input.MOUSE_MODE_VISIBLE
	DisplayServer.window_set_position(Vector2i(-10000, -10000))


func _restore_window_from_desktop() -> void:
	if not _window_parked:
		return
	_window_parked = false
	var usable := DisplayServer.screen_get_usable_rect(0)
	var win_size := DisplayServer.window_get_size()
	var pos := _saved_window_pos
	var inside := pos.x >= usable.position.x - 100 and pos.x < usable.position.x + usable.size.x - 80 and pos.y >= usable.position.y - 40 and pos.y < usable.position.y + usable.size.y - 80
	if not inside or pos.x <= -5000 or pos.y <= -5000:
		pos = usable.position + Vector2i(maxi(0, (usable.size.x - win_size.x) / 2), maxi(0, (usable.size.y - win_size.y) / 2))
	else:
		pos.x = clampi(pos.x, usable.position.x, maxi(usable.position.x, usable.position.x + usable.size.x - mini(win_size.x, usable.size.x)))
		pos.y = clampi(pos.y, usable.position.y, maxi(usable.position.y, usable.position.y + usable.size.y - mini(win_size.y, usable.size.y)))
	DisplayServer.window_set_position(pos)


func _open_desktop_menu() -> void:
	if not desktop_viewer.is_active():
		return
	_restore_window_from_desktop()
	menu_view.menu.library.hide()
	menu_view.menu.sync_surface()
	show_menu()
	_set_pointer(vr_stuff != null, true)
	get_window().grab_focus()
	desktop_viewer.focus_godot_window()
	_desktop_focus_retry_until = Time.get_ticks_msec() + 800
	_desktop_focus_retry_last = Time.get_ticks_msec()


func _close_desktop_menu() -> void:
	if not desktop_viewer.is_active():
		return
	_desktop_focus_retry_until = 0
	hide_menu()
	if vr_stuff != null:
		_park_window_for_desktop()
		desktop_viewer.focus_desktop_window()


func _on_desktop_hotkey(action: String) -> void:
	if not desktop_viewer.is_active():
		return
	match action:
		"toggle_menu":
			if is_menu_open():
				_close_desktop_menu()
			else:
				_open_desktop_menu()
		"recenter":
			desktop_viewer.recenter_view(_view_alignment())
			if is_menu_open():
				_position_menu(true)
		"zoom_in":
			desktop_viewer.zoom_in()
			if is_menu_open():
				menu_view.menu.sync_surface()
		"zoom_out":
			desktop_viewer.zoom_out()
			if is_menu_open():
				menu_view.menu.sync_surface()
		"toggle_blackout":
			desktop_viewer.toggle_blackout()
			if is_menu_open():
				menu_view.menu.sync_surface()
		"home":
			_return_to_home()


func _on_desktop_error(_message: String) -> void:
	if desktop_viewer.is_active() and not is_menu_open():
		_open_desktop_menu()


func _on_window_focus() -> void:
	if desktop_viewer.is_active() and is_menu_open():
		_desktop_focus_retry_until = 0
		_set_pointer(vr_stuff != null, true)
		_update_pointer()
	elif desktop_viewer.is_active() and _window_parked:
		Input.mouse_mode = Input.MOUSE_MODE_VISIBLE
		if Time.get_ticks_msec() - _parked_msec < 350:
			desktop_viewer.focus_desktop_window()


func _init_pc_privacy_layer() -> void:
	_pc_privacy_layer = CanvasLayer.new()
	_pc_privacy_layer.layer = 100
	_pc_privacy_layer.visible = false
	add_child(_pc_privacy_layer)

	var bg := ColorRect.new()
	bg.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	bg.color = Color(0.03, 0.05, 0.08, 1.0)
	bg.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_pc_privacy_layer.add_child(bg)

	var center := CenterContainer.new()
	center.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	center.mouse_filter = Control.MOUSE_FILTER_IGNORE
	bg.add_child(center)

	var box := VBoxContainer.new()
	box.alignment = BoxContainer.ALIGNMENT_CENTER
	box.add_theme_constant_override("separation", 10)
	box.mouse_filter = Control.MOUSE_FILTER_IGNORE
	center.add_child(box)

	var title := Label.new()
	title.text = "隐私模式已开启"
	title.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	title.add_theme_font_size_override("font_size", 28)
	title.add_theme_color_override("font_color", Color(0.49, 0.92, 0.78, 1.0))
	title.mouse_filter = Control.MOUSE_FILTER_IGNORE
	box.add_child(title)

	var desc := Label.new()
	desc.text = "PC 端画面已隐藏，仅 VR 眼镜端可见视频与控制界面"
	desc.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	desc.add_theme_font_size_override("font_size", 18)
	desc.add_theme_color_override("font_color", Color(0.84, 0.91, 0.96, 1.0))
	desc.mouse_filter = Control.MOUSE_FILTER_IGNORE
	box.add_child(desc)

	var hint := Label.new()
	hint.text = "请保持本窗口在前台以使用鼠标 / 键盘 / 手柄控制  ·  可在眼镜端主界面关闭（或按 F9）"
	hint.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	hint.add_theme_font_size_override("font_size", 14)
	hint.add_theme_color_override("font_color", Color(0.62, 0.76, 0.85, 1.0))
	hint.mouse_filter = Control.MOUSE_FILTER_IGNORE
	box.add_child(hint)


func set_pc_privacy_mode(enabled: bool) -> void:
	_pc_privacy_mode = enabled
	video_node.set_pc_privacy_mode(enabled)
	if menu_view and menu_view.menu and menu_view.menu.library:
		menu_view.menu.library.set_pc_privacy_state(enabled)
	if vr_stuff != null:
		$FlatView.cull_mask = 0 if enabled else 0xFFFFF
		if _pc_privacy_layer:
			_pc_privacy_layer.visible = enabled
	else:
		$FlatView.cull_mask = 0xFFFFF
		if _pc_privacy_layer:
			_pc_privacy_layer.visible = false


func _active_camera() -> Camera3D:
	return vr_stuff.camera if vr_stuff else $FlatView


func _view_alignment() -> Transform3D:
	var view := _active_camera().global_transform
	var angles := view.basis.orthonormalized().get_euler()
	angles.z = 0.0
	view.basis = Basis.from_euler(angles)
	return view


func _is_library_surface() -> bool:
	return menu_view.menu.library.visible or menu_view.menu.is_picking_folder()


func _position_menu(force_recenter: bool = false) -> void:
	var wide := _is_library_surface()
	var target_parent: Node = self if wide else _active_camera()
	var parent_changed := menu_view.get_parent() != target_parent
	if parent_changed:
		menu_view.reparent(target_parent, false)
	var base_scale := _menu_transform_base.basis.get_scale()
	if wide:
		if parent_changed or force_recenter:
			menu_view.global_transform = _view_alignment() * _menu_transform_base
		menu_view.scale = base_scale * LIBRARY_SCALE
	else:
		menu_view.transform = _menu_transform_base
		menu_view.scale = base_scale


func _on_menu_surface_changed() -> void:
	_position_menu(false)


func _recenter_view() -> void:
	var view := _view_alignment()
	video_node.recenter_view(view)
	if desktop_viewer.is_active():
		desktop_viewer.recenter_view(view)
	_position_menu(true)


func show_menu() -> void:
	_desktop_look = false
	_hide_playback_hint()
	menu_view.menu.sync_surface()
	_position_menu(true)
	menu_view.set_open(true)
	_update_pointer()


func hide_menu() -> void:
	menu_view.dismiss_dialog()
	menu_view.set_open(false)
	_gamepad_click_device = -1
	_update_pointer()
	if not _stream_status_text.is_empty() and not desktop_viewer.is_active():
		_show_playback_hint()


func is_menu_open() -> bool:
	return menu_view.visible


func toggle_menu() -> void:
	if desktop_viewer.is_active():
		if is_menu_open():
			_close_desktop_menu()
		else:
			_open_desktop_menu()
		return
	if is_menu_open():
		if menu_view.menu.is_picking_folder():
			menu_view.menu.get_node("FolderDialog").hide()
			return
		if menu_view.menu.library.visible:
			if video_node.has_active_media():
				menu_view.menu.library.hide()
				hide_menu()
			return
		hide_menu()
	else:
		if video_node.has_active_media():
			menu_view.menu.library.hide()
			show_menu()
		else:
			show_menu()
			menu_view.menu.library.show_library()


func _set_pointer(cursor: bool, mouse: bool = false) -> void:
	if menu_view.using_cursor != cursor or _mouse_pointer != mouse:
		menu_view.release()
		_gamepad_click_device = -1
		menu_view.set_cursor_mode(cursor)
		_mouse_pointer = mouse
	_update_pointer()


func _update_pointer() -> void:
	menu_pointer.visible = vr_stuff != null and is_menu_open() and not menu_view.using_cursor
	var can_drag := _right_button_down and not menu_view.has_dialog()
	var capture := can_drag or _desktop_look or (vr_stuff != null and is_menu_open() and _mouse_pointer)
	Input.mouse_mode = Input.MOUSE_MODE_CAPTURED if capture and get_window().has_focus() else Input.MOUSE_MODE_VISIBLE


func _on_window_blur() -> void:
	menu_view.release()
	_gamepad_click_device = -1
	_mouse_pointer = false
	_desktop_look = false
	_reset_right_drag()
	Input.mouse_mode = Input.MOUSE_MODE_VISIBLE


func _on_gamepad_connection_changed(device: int, connected: bool) -> void:
	if not connected and _gamepad_click_device == device:
		_gamepad_click_device = -1
		menu_view.release()


func _on_left_btn_pressed(button: String) -> void:
	_on_vr_button_pressed(vr_stuff.left_hand, button)


func _on_right_btn_pressed(button: String) -> void:
	_on_vr_button_pressed(vr_stuff.right_hand, button)


func _on_vr_button_pressed(hand: XRController3D, button: String) -> void:
	if button == &"by_button":
		_use_hand(hand)
		toggle_menu()
	elif button == &"ax_button":
		if is_menu_open():
			_use_hand(hand)
			menu_view.press(true)
			menu_view.press(false)
		else:
			video_node.toggle_pause()


func _use_hand(hand: XRController3D) -> void:
	if menu_hand != hand:
		menu_view.release()
		menu_pointer.reparent(hand, false)
		menu_hand = hand
	_set_pointer(false)
	if is_menu_open():
		menu_view.update_ray()


func _process(delta: float) -> void:
	if _playback_hint_time > 0.0:
		_playback_hint_time -= delta
		if _playback_hint_time <= 0.0:
			_hide_playback_hint()
	if is_menu_open() and get_window().has_focus():
		_move_gamepad_cursor(delta)
	if vr_stuff and desktop_viewer.is_active() and is_menu_open():
		if get_window().has_focus():
			_desktop_focus_retry_until = 0
			if not _mouse_pointer or Input.mouse_mode != Input.MOUSE_MODE_CAPTURED:
				_set_pointer(true, true)
				_update_pointer()
		else:
			var now := Time.get_ticks_msec()
			if now < _desktop_focus_retry_until and now - _desktop_focus_retry_last >= 120:
				_desktop_focus_retry_last = now
				get_window().grab_focus()
				desktop_viewer.focus_godot_window()
	if vr_stuff:
		if not _pc_privacy_mode:
			$FlatView.global_transform = vr_stuff.camera.global_transform
		_poll_vr_hands(delta)


func _move_gamepad_cursor(delta: float) -> void:
	for device in Input.get_connected_joypads():
		var stick := Vector2(Input.get_joy_axis(device, JOY_AXIS_LEFT_X), Input.get_joy_axis(device, JOY_AXIS_LEFT_Y))
		var magnitude := stick.length()
		if magnitude <= STICK_DEAD_ZONE:
			continue
		if _gamepad_click_device != -1 and _gamepad_click_device != device:
			continue
		_set_pointer(true)
		var speed := CURSOR_SPEED * inverse_lerp(STICK_DEAD_ZONE, 1.0, minf(magnitude, 1.0))
		menu_view.move_cursor(stick.normalized() * speed * delta, delta)
		return


func _poll_vr_hands(delta: float) -> void:
	var left: XRController3D = vr_stuff.left_hand
	var right: XRController3D = vr_stuff.right_hand
	var left_stick := left.get_vector2(&"primary")
	var right_stick := right.get_vector2(&"primary")
	_left_trigger.update(left.get_float(&"trigger") > 0.15)
	_right_trigger.update(right.get_float(&"trigger") > 0.15)
	_seek_left.update(left_stick.x < -0.5 or right_stick.x < -0.5)
	_seek_right.update(left_stick.x > 0.5 or right_stick.x > 0.5)

	if is_menu_open():
		if _left_trigger.just_pressed:
			_use_hand(left)
			menu_view.press(true)
		if _right_trigger.just_pressed:
			_use_hand(right)
			menu_view.press(true)
		var active_trigger := _left_trigger if menu_hand == left else _right_trigger
		if not menu_view.using_cursor and active_trigger.just_released:
			menu_view.release()
		var scroll_y := left_stick.y if absf(left_stick.y) > absf(right_stick.y) else right_stick.y
		if not menu_view.using_cursor and absf(scroll_y) > 0.5:
			_scroll_remaining -= delta
			if _scroll_remaining <= 0.0:
				_scroll_menu(scroll_y > 0.0)
				_scroll_remaining = 0.1
		else:
			_scroll_remaining = 0.0
	else:
		if _seek_left.just_pressed:
			video_node.press_left()
		if _seek_right.just_pressed:
			video_node.press_right()
		if absf(left_stick.y) > 0.1:
			add_volume_db(left_stick.y * 20.0 * delta, left)
		if absf(right_stick.y) > 0.1:
			add_volume_db(right_stick.y * 20.0 * delta, right)
		if _left_trigger.just_pressed or _right_trigger.just_pressed:
			video_node.toggle_pause()


func add_volume_db(delta: float, indicator_parent: Node3D) -> void:
	video_node.volume_db = clampf(video_node.volume_db + delta, -60.0, 12.0)
	volume_indicator.volume_db = video_node.volume_db
	volume_indicator.time_left = 0.8
	if volume_indicator.get_parent() != indicator_parent:
		volume_indicator.reparent(indicator_parent, false)
	volume_indicator.show()


func _input(event: InputEvent) -> void:
	if event is InputEventMouseButton:
		_handle_mouse_button(event)
	elif event is InputEventMouseMotion:
		_handle_mouse_motion(event)
	elif event is InputEventJoypadButton:
		_handle_gamepad_button(event)
	elif event is InputEventKey and event.pressed and not event.echo:
		_handle_key(event)


func _scroll_menu(up: bool, factor: float = 1.0) -> void:
	if menu_view.menu.library.visible and not menu_view.menu.is_picking_folder():
		menu_view.menu.library.scroll_by(not up, factor)
	else:
		menu_view.scroll(up)


func _handle_mouse_button(event: InputEventMouseButton) -> void:
	if event.button_index == MOUSE_BUTTON_RIGHT:
		_handle_right_button(event)
		get_viewport().set_input_as_handled()
		return
	if event.button_index == MOUSE_BUTTON_WHEEL_UP or event.button_index == MOUSE_BUTTON_WHEEL_DOWN:
		if event.pressed:
			var forward := event.button_index == MOUSE_BUTTON_WHEEL_UP
			if is_menu_open() and menu_view.has_dialog():
				_set_pointer(vr_stuff != null, true)
				if not vr_stuff:
					menu_view.update_ray()
				_scroll_menu(forward, event.factor if event.factor > 0.0 else 1.0)
			elif desktop_viewer.is_active():
				if forward:
					desktop_viewer.zoom_in()
				else:
					desktop_viewer.zoom_out()
				if is_menu_open():
					menu_view.menu.sync_surface()
			else:
				var step := WHEEL_SEEK_SECONDS * (event.factor if event.factor > 0.0 else 1.0)
				video_node.seek_relative(-step if forward else step)
		get_viewport().set_input_as_handled()
		return
	if is_menu_open() and event.button_index == MOUSE_BUTTON_LEFT:
		if not _view_dragging:
			_set_pointer(vr_stuff != null, true)
			if not vr_stuff:
				menu_view.update_ray()
			menu_view.press(event.pressed)
		get_viewport().set_input_as_handled()
	elif not is_menu_open() and not vr_stuff and event.button_index == MOUSE_BUTTON_MIDDLE and event.pressed:
		_desktop_look = not _desktop_look
		_update_pointer()


func _handle_right_button(event: InputEventMouseButton) -> void:
	if event.pressed:
		_right_button_down = true
		_update_pointer()
		return
	var clicked := _right_button_down and not _view_dragging and not event.canceled
	_reset_right_drag()
	if clicked:
		_set_pointer(vr_stuff != null, true)
		toggle_menu()
	else:
		_update_pointer()


func _reset_right_drag() -> void:
	_right_button_down = false
	_view_dragging = false
	_pending_right_motion = Vector2.ZERO


func _handle_mouse_motion(event: InputEventMouseMotion) -> void:
	if _right_button_down and not menu_view.has_dialog():
		if _view_dragging:
			if desktop_viewer.is_active():
				desktop_viewer.rotate_view(event.screen_relative)
			else:
				video_node.rotate_view(event.screen_relative)
		else:
			_pending_right_motion += event.screen_relative
			if _pending_right_motion.length() >= RIGHT_DRAG_THRESHOLD:
				menu_view.release()
				_view_dragging = true
				if desktop_viewer.is_active():
					desktop_viewer.rotate_view(_pending_right_motion)
				else:
					video_node.rotate_view(_pending_right_motion)
		get_viewport().set_input_as_handled()
		return
	if is_menu_open() and not event.screen_relative.is_zero_approx():
		_set_pointer(vr_stuff != null, true)
		if vr_stuff:
			menu_view.move_cursor(event.screen_relative * 0.85)
	elif not vr_stuff and (_desktop_look or Input.is_mouse_button_pressed(MOUSE_BUTTON_LEFT)):
		var camera := get_viewport().get_camera_3d()
		camera.rotation.y += event.relative.x / 200.0
		camera.rotation.x = clampf(camera.rotation.x + event.relative.y / 200.0, -TAU / 4.0, TAU / 4.0)


func _handle_gamepad_button(event: InputEventJoypadButton) -> void:
	if event.button_index == JOY_BUTTON_A and not event.pressed:
		if _gamepad_click_device == event.device:
			_gamepad_click_device = -1
			menu_view.release()
		return
	if not event.pressed:
		return
	match event.button_index:
		JOY_BUTTON_START:
			_set_pointer(true)
			toggle_menu()
		JOY_BUTTON_B:
			if is_menu_open():
				toggle_menu()
		JOY_BUTTON_A:
			if is_menu_open():
				if _gamepad_click_device != -1:
					return
				_set_pointer(true)
				_gamepad_click_device = event.device
				menu_view.press(true)
			else:
				video_node.toggle_pause()
		JOY_BUTTON_DPAD_LEFT:
			video_node.press_left()
		JOY_BUTTON_DPAD_RIGHT:
			video_node.press_right()
		JOY_BUTTON_DPAD_UP:
			if is_menu_open() and menu_view.using_cursor:
				_scroll_menu(true)
			else:
				video_node.raise_volume()
		JOY_BUTTON_DPAD_DOWN:
			if is_menu_open() and menu_view.using_cursor:
				_scroll_menu(false)
			else:
				video_node.lower_volume()
		_:
			return
	get_viewport().set_input_as_handled()


func _handle_key(event: InputEventKey) -> void:
	if event.keycode == KEY_F8 and vr_stuff:
		_hide_steamvr_dashboard()
		get_viewport().set_input_as_handled()
		return
	if event.keycode == KEY_F9:
		set_pc_privacy_mode(not _pc_privacy_mode)
		get_viewport().set_input_as_handled()
		return
	if event.keycode == KEY_F10:
		if desktop_viewer.is_active():
			toggle_menu()
			get_viewport().set_input_as_handled()
			return
		elif menu_view.menu.library.visible:
			_enter_desktop_mode()
			get_viewport().set_input_as_handled()
			return
	if event.keycode == KEY_ESCAPE:
		toggle_menu()
		get_viewport().set_input_as_handled()
		return
	if is_menu_open() and menu_view.has_dialog():
		return
	match event.keycode:
		KEY_SPACE:
			video_node.toggle_pause()
		KEY_LEFT:
			video_node.press_left()
		KEY_RIGHT:
			video_node.press_right()
		KEY_UP:
			video_node.raise_volume()
		KEY_DOWN:
			video_node.lower_volume()
		KEY_R:
			_recenter_view()
		_:
			return
	get_viewport().set_input_as_handled()
