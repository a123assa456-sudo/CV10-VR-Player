extends Node3D
class_name DesktopViewer

signal monitors_changed(monitors: Array)
signal display_info_changed(info: Dictionary)
signal hotkey_triggered(action: String)
signal status_changed(status_text: String)
signal desktop_error(message: String)

const CONFIG_PATH := "user://library.cfg"
const BASE_DISTANCE := 2.6
const BASE_HEIGHT := 1.98
const MIN_SCREEN_DISTANCE := 1.35
const DRAG_RADIANS_PER_PIXEL := 0.0007
const CURVE_SEGMENTS := 64

const MSG_MONITORS := 1
const MSG_FRAME := 2
const MSG_HOTKEY := 3
const MSG_STATUS := 4
const MSG_DISPLAY_INFO := 5

const CMD_ACK := 10
const CMD_CONFIG := 11
const CMD_REFRESH_MONITORS := 12
const CMD_FOCUS_GODOT := 13
const CMD_FOCUS_DESKTOP := 14
const CMD_STOP := 15
const CMD_APPLY_SUPER_SCREEN := 16
const CMD_SET_BLACKOUT := 17

var _projection: Node3D
var _screen_mesh: MeshInstance3D
var _material: ShaderMaterial
var _texture: ImageTexture

var _cfg := ConfigFile.new()
var _curved := true
var _screen_scale := 1.0
var _max_width := 2560
var _target_fps := 60
var _monitor_index := 0
var _stereo_mode := 0
var _swap_eyes := false

var _super_screen := true
var _blackout_pc := true
var _aspect_pref := "16:9"
var _target_res_w := 1920
var _target_res_h := 1080
var _target_dpi := 150

var _active := false
var _hotkeys_enabled := true
var _allow_blackout := false
var _monitors: Array = []
var _display_info: Dictionary = {}
var _engine_name := "dxgi"
var _measured_fps := 0.0
var _last_status_error := ""
var _src_size := Vector2i(1920, 1080)
var _mesh_dirty := true

var _server: TCPServer
var _helper_pid := -1
var _thread: Thread
var _thread_running := false
var _mutex := Mutex.new()
var _cmd_mutex := Mutex.new()
var _outbound_cmds: Array[PackedByteArray] = []

var _latest_image: Image
var _latest_src_size := Vector2i.ZERO
var _pending_monitors: Variant = null
var _pending_display_info: Variant = null
var _pending_hotkeys: Array[String] = []
var _pending_status: Variant = null
var _pending_error := ""
var _logged_first_frame := false


func _ready() -> void:
	_load_settings()

	_projection = get_node_or_null("Projection") as Node3D
	if _projection == null:
		_projection = Node3D.new()
		_projection.name = "Projection"
		_projection.position = Vector3(0.0, 1.8, 0.0)
		add_child(_projection)
	_projection.hide()

	_screen_mesh = _projection.get_node_or_null("ScreenMesh") as MeshInstance3D
	if _screen_mesh == null:
		_screen_mesh = MeshInstance3D.new()
		_screen_mesh.name = "ScreenMesh"
		_projection.add_child(_screen_mesh)

	_material = ShaderMaterial.new()
	_material.shader = preload("res://material/desktop_screen.gdshader")
	_material.set_shader_parameter("stereo_mode", _stereo_mode)
	_material.set_shader_parameter("cross_eyes", int(_swap_eyes))
	var placeholder := Image.create_empty(2, 2, false, Image.FORMAT_RGB8)
	placeholder.fill(Color(0.06, 0.11, 0.17))
	_texture = ImageTexture.create_from_image(placeholder)
	_material.set_shader_parameter("desktop_tex", _texture)
	_screen_mesh.material_override = _material
	_rebuild_mesh()
	set_process(false)


func _exit_tree() -> void:
	stop_capture()


func is_active() -> bool:
	return _active


func is_curved() -> bool:
	return _curved


func get_screen_scale() -> float:
	return _screen_scale


func get_max_width() -> int:
	return _max_width


func get_target_fps() -> int:
	return _target_fps


func get_monitor_index() -> int:
	return _monitor_index


func get_stereo_mode() -> int:
	return _stereo_mode


func are_eyes_swapped() -> bool:
	return _swap_eyes


func is_super_screen() -> bool:
	return _super_screen


func is_blackout_enabled() -> bool:
	return _blackout_pc


func get_aspect_pref() -> String:
	return _aspect_pref


func get_target_resolution() -> Vector2i:
	return Vector2i(_target_res_w, _target_res_h)


func get_target_dpi() -> int:
	return _target_dpi


func get_display_info() -> Dictionary:
	return _display_info.duplicate(true)


func get_monitors() -> Array:
	return _monitors.duplicate(true)


func get_status_summary() -> String:
	var cw := int(_display_info.get("cur_w", 0))
	var ch := int(_display_info.get("cur_h", 0))
	var dpi := int(_display_info.get("cur_dpi", _target_dpi if _super_screen else 100))
	var res_label := "%dx%d · %d%%" % [cw, ch, dpi] if cw > 0 and ch > 0 else "显示器 %d" % (_monitor_index + 1)
	if cw <= 0 and _monitor_index >= 0 and _monitor_index < _monitors.size():
		var m: Dictionary = _monitors[_monitor_index]
		res_label = "%dx%d" % [int(m.get("w", 0)), int(m.get("h", 0))]
	var engine_label := _engine_name.to_upper()
	var fps_str := ("%d FPS" % int(round(_measured_fps))) if _measured_fps > 0.5 else ("%d FPS" % _target_fps)
	var base := "%s · %s · %s" % [res_label, fps_str, engine_label]
	if bool(_display_info.get("blackout", false)):
		base += " · 电脑黑屏"
	if not _last_status_error.is_empty():
		return "%s · %s" % [base, _last_status_error]
	return base


func start_capture(hotkeys: bool = true, allow_blackout: bool = false) -> bool:
	stop_capture()
	_hotkeys_enabled = hotkeys
	_allow_blackout = allow_blackout

	var helper_path := _find_helper_executable()
	if helper_path.is_empty():
		print("CV10 Desktop: DesktopCapture.exe not found")
		desktop_error.emit("未找到桌面采集组件 DesktopCapture.exe")
		return false

	_server = TCPServer.new()
	var err := _server.listen(0, "127.0.0.1")
	if err != OK:
		_server = null
		print("CV10 Desktop: TCPServer.listen failed: ", err)
		desktop_error.emit("无法启动桌面采集本地端口 (%d)" % err)
		return false
	var port := _server.get_local_port()

	var hwnd := DisplayServer.window_get_native_handle(DisplayServer.WINDOW_HANDLE, 0)
	var args := PackedStringArray([
		"--port", str(port),
		"--parent-pid", str(OS.get_process_id()),
		"--godot-hwnd", str(hwnd),
	])
	_helper_pid = OS.create_process(helper_path, args)
	print("CV10 Desktop: starting helper=", helper_path, " port=", port, " pid=", _helper_pid)
	if _helper_pid <= 0:
		_server.stop()
		_server = null
		desktop_error.emit("无法启动桌面采集进程 DesktopCapture.exe")
		return false

	_clear_pending_state()
	_logged_first_frame = false
	_active = true
	_thread_running = true
	_mesh_dirty = true
	_rebuild_mesh()
	_projection.show()
	set_process(true)

	_thread = Thread.new()
	_thread.start(_network_thread_func)
	return true


func stop_capture() -> void:
	var was_active := _active or _thread != null or _server != null or _helper_pid > 0
	_active = false
	set_process(false)

	if _thread_running:
		_queue_command(CMD_STOP, PackedByteArray())
		_thread_running = false

	if _thread != null:
		if _thread.is_started():
			_thread.wait_to_finish()
		_thread = null

	if _server != null:
		_server.stop()
		_server = null

	if _helper_pid > 0:
		var deadline := Time.get_ticks_msec() + 3000
		while OS.is_process_running(_helper_pid) and Time.get_ticks_msec() < deadline:
			OS.delay_msec(15)
		if OS.is_process_running(_helper_pid):
			OS.kill(_helper_pid)
		_helper_pid = -1

	if _projection:
		_projection.hide()
	_clear_pending_state()
	if was_active:
		_last_status_error = ""


func recenter_view(view: Transform3D) -> void:
	if _projection:
		_projection.global_transform = view


func rotate_view(motion: Vector2) -> void:
	if not _projection:
		return
	var angles := _projection.global_rotation
	angles.y -= motion.x * DRAG_RADIANS_PER_PIXEL
	angles.x = clampf(angles.x - motion.y * DRAG_RADIANS_PER_PIXEL, -PI / 2.0, PI / 2.0)
	_projection.global_rotation = angles


func set_curved(curved: bool) -> void:
	if _curved == curved:
		return
	_curved = curved
	_mesh_dirty = true
	_rebuild_mesh()
	_save_settings()


func set_screen_scale(value: float) -> void:
	var clamped := clampf(value, 0.55, 2.0)
	if is_equal_approx(_screen_scale, clamped):
		return
	_screen_scale = clamped
	_mesh_dirty = true
	_rebuild_mesh()
	_save_settings()


func zoom_in() -> void:
	set_screen_scale(_screen_scale * 1.125)


func zoom_out() -> void:
	set_screen_scale(_screen_scale / 1.125)


func reset_zoom() -> void:
	set_screen_scale(1.0)


func set_quality(max_width: int, fps: int) -> void:
	_max_width = clampi(max_width, 640, 3840)
	_target_fps = clampi(fps, 10, 120)
	_send_config()
	_save_settings()
	status_changed.emit(get_status_summary())


func set_monitor(index: int) -> void:
	_monitor_index = maxi(0, index)
	_send_config()
	if _super_screen:
		_send_super_screen_cmd()
	_save_settings()
	status_changed.emit(get_status_summary())


func set_super_screen(enabled: bool) -> void:
	_super_screen = enabled
	_send_config()
	_send_super_screen_cmd()
	_save_settings()
	status_changed.emit(get_status_summary())


func set_blackout(enabled: bool) -> void:
	_blackout_pc = enabled
	_save_settings()
	if _active:
		var effective := _blackout_pc and _allow_blackout
		_queue_command(CMD_SET_BLACKOUT, JSON.stringify({"blackout": effective}).to_utf8_buffer())
	status_changed.emit(get_status_summary())


func toggle_blackout() -> void:
	set_blackout(not _blackout_pc)


func set_super_resolution(w: int, h: int, aspect: String) -> void:
	_target_res_w = maxi(800, w)
	_target_res_h = maxi(600, h)
	_aspect_pref = aspect
	_super_screen = true
	_send_config()
	_send_super_screen_cmd()
	_save_settings()
	status_changed.emit(get_status_summary())


func set_super_dpi(dpi: int) -> void:
	_target_dpi = clampi(dpi, 100, 500)
	_super_screen = true
	_send_super_screen_cmd()
	_save_settings()
	status_changed.emit(get_status_summary())


func apply_vr_recommended_preset() -> void:
	_super_screen = true
	_blackout_pc = true
	_aspect_pref = "16:9"
	_target_res_w = 1920
	_target_res_h = 1080
	_target_dpi = 150
	_curved = true
	_screen_scale = 1.0
	_target_fps = 60
	_mesh_dirty = true
	_rebuild_mesh()
	_send_config()
	_send_super_screen_cmd()
	_save_settings()
	status_changed.emit(get_status_summary())


func refresh_monitors() -> void:
	if _active:
		_queue_command(CMD_REFRESH_MONITORS, PackedByteArray())


func set_stereo_mode(mode: int) -> void:
	_stereo_mode = clampi(mode, 0, 2)
	if _material:
		_material.set_shader_parameter("stereo_mode", _stereo_mode)
	_mesh_dirty = true
	_rebuild_mesh()


func set_swap_eyes(swap: bool) -> void:
	_swap_eyes = swap
	if _material:
		_material.set_shader_parameter("cross_eyes", int(swap))


func focus_godot_window() -> void:
	if _active:
		_queue_command(CMD_FOCUS_GODOT, PackedByteArray())


func focus_desktop_window() -> void:
	if _active:
		_queue_command(CMD_FOCUS_DESKTOP, PackedByteArray())


func _process(_delta: float) -> void:
	if not _active:
		return

	var img: Image = null
	var new_src_size := Vector2i.ZERO
	var mons: Variant = null
	var dinfo: Variant = null
	var hotkeys: Array[String] = []
	var st: Variant = null
	var err_msg := ""

	_mutex.lock()
	img = _latest_image
	_latest_image = null
	new_src_size = _latest_src_size
	if _pending_monitors != null:
		mons = _pending_monitors
		_pending_monitors = null
	if _pending_display_info != null:
		dinfo = _pending_display_info
		_pending_display_info = null
	if not _pending_hotkeys.is_empty():
		hotkeys = _pending_hotkeys.duplicate()
		_pending_hotkeys.clear()
	if _pending_status != null:
		st = _pending_status
		_pending_status = null
	if not _pending_error.is_empty():
		err_msg = _pending_error
		_pending_error = ""
	_mutex.unlock()

	if img != null and not img.is_empty():
		if not _logged_first_frame:
			_logged_first_frame = true
			print("CV10 Desktop: first frame arrived (", img.get_width(), "x", img.get_height(), " src=", new_src_size.x, "x", new_src_size.y, ")")
		if new_src_size.x > 0 and new_src_size.y > 0 and new_src_size != _src_size:
			_src_size = new_src_size
			_mesh_dirty = true
		if _texture == null or _texture.get_width() != img.get_width() or _texture.get_height() != img.get_height():
			_texture = ImageTexture.create_from_image(img)
			_material.set_shader_parameter("desktop_tex", _texture)
		else:
			_texture.update(img)
		if _mesh_dirty:
			_rebuild_mesh()

	if mons is Array:
		_monitors = mons
		print("CV10 Desktop: monitors=", mons.size())
		if _monitor_index >= _monitors.size() and not _monitors.is_empty():
			_monitor_index = 0
			_send_config()
		monitors_changed.emit(_monitors)
		status_changed.emit(get_status_summary())

	if dinfo is Dictionary:
		_display_info = dinfo
		display_info_changed.emit(_display_info)
		status_changed.emit(get_status_summary())

	if st is Dictionary:
		_engine_name = str(st.get("engine", _engine_name))
		_measured_fps = float(st.get("fps", _measured_fps))
		_last_status_error = str(st.get("error", ""))
		status_changed.emit(get_status_summary())

	for action in hotkeys:
		hotkey_triggered.emit(action)

	if not err_msg.is_empty():
		print("CV10 Desktop: error=", err_msg)
		desktop_error.emit(err_msg)


func _rebuild_mesh() -> void:
	if not _screen_mesh:
		return
	_mesh_dirty = false

	var src_aspect := float(maxi(1, _src_size.x)) / float(maxi(1, _src_size.y))
	if _stereo_mode == 1:
		src_aspect *= 0.5
	elif _stereo_mode == 2:
		src_aspect *= 2.0

	# Scale height gently for ultrawide monitors (e.g., 32:9) so width remains comfortable in VR
	var height := BASE_HEIGHT * _screen_scale
	if src_aspect > 2.4:
		height *= pow(2.4 / src_aspect, 0.45)
	var width := height * src_aspect

	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	var verts := PackedVector3Array()
	var uvs := PackedVector2Array()
	var normals := PackedVector3Array()
	var indices := PackedInt32Array()

	if not _curved:
		var hw := width * 0.5
		var hh := height * 0.5
		var z := -BASE_DISTANCE
		verts = PackedVector3Array([
			Vector3(-hw, -hh, z),
			Vector3(hw, -hh, z),
			Vector3(hw, hh, z),
			Vector3(-hw, hh, z),
		])
		uvs = PackedVector2Array([
			Vector2(0.0, 1.0),
			Vector2(1.0, 1.0),
			Vector2(1.0, 0.0),
			Vector2(0.0, 0.0),
		])
		normals = PackedVector3Array([
			Vector3.BACK, Vector3.BACK, Vector3.BACK, Vector3.BACK
		])
		indices = PackedInt32Array([0, 3, 2, 0, 2, 1])
	else:
		# Cylinder arc centered around viewer; ensure edges never come closer than MIN_SCREEN_DISTANCE
		var max_half_angle := 0.92
		var radius := maxf(BASE_DISTANCE / 0.88, width / (2.0 * max_half_angle))
		var half_angle := width / (2.0 * radius)
		var sag := radius * (1.0 - cos(half_angle))
		var center_dist := maxf(BASE_DISTANCE, MIN_SCREEN_DISTANCE + sag)
		var center_z := radius - center_dist
		var hh := height * 0.5

		for i in range(CURVE_SEGMENTS + 1):
			var t := float(i) / float(CURVE_SEGMENTS)
			var theta := lerpf(-half_angle, half_angle, t)
			var sx := sin(theta)
			var cz := cos(theta)
			var x := radius * sx
			var z := center_z - radius * cz
			var n := Vector3(-sx, 0.0, cz).normalized()

			verts.append(Vector3(x, -hh, z))
			uvs.append(Vector2(t, 1.0))
			normals.append(n)

			verts.append(Vector3(x, hh, z))
			uvs.append(Vector2(t, 0.0))
			normals.append(n)

		for i in range(CURVE_SEGMENTS):
			var i0 := i * 2
			var i1 := i0 + 1
			var i2 := i0 + 2
			var i3 := i0 + 3
			indices.append_array([i0, i1, i2, i2, i1, i3])

	arrays[Mesh.ARRAY_VERTEX] = verts
	arrays[Mesh.ARRAY_TEX_UV] = uvs
	arrays[Mesh.ARRAY_NORMAL] = normals
	arrays[Mesh.ARRAY_INDEX] = indices

	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
	_screen_mesh.mesh = mesh


func _network_thread_func() -> void:
	var peer: StreamPeerTCP = null
	var wait_deadline := Time.get_ticks_msec() + 6000
	while _thread_running and Time.get_ticks_msec() < wait_deadline:
		if _server != null and _server.is_connection_available():
			peer = _server.take_connection()
			break
		OS.delay_msec(10)

	if peer == null:
		if _thread_running:
			_mutex.lock()
			_pending_error = "桌面采集服务连接超时"
			_mutex.unlock()
		return

	print("CV10 Desktop: TCP client connected")
	peer.set_no_delay(true)
	_send_config()
	if _super_screen:
		_send_super_screen_cmd()
	elif _blackout_pc and _allow_blackout:
		_queue_command(CMD_SET_BLACKOUT, JSON.stringify({"blackout": true}).to_utf8_buffer())

	while _thread_running:
		_flush_outbound(peer)
		peer.poll()
		var st := peer.get_status()
		if st == StreamPeerTCP.STATUS_ERROR or st == StreamPeerTCP.STATUS_NONE:
			print("CV10 Desktop: TCP disconnected status=", st)
			break
		if st != StreamPeerTCP.STATUS_CONNECTED:
			OS.delay_msec(5)
			continue

		if peer.get_available_bytes() < 8:
			OS.delay_msec(2)
			continue

		var hdr := _read_exact(peer, 8)
		if hdr.size() != 8:
			print("CV10 Desktop: TCP header read ended")
			break

		var msg_type := hdr.decode_u32(0)
		var payload_len := hdr.decode_u32(4)
		if payload_len > 64 * 1024 * 1024:
			print("CV10 Desktop: invalid payload_len=", payload_len)
			break

		var payload := PackedByteArray()
		if payload_len > 0:
			payload = _read_exact(peer, payload_len)
			if payload.size() != int(payload_len):
				print("CV10 Desktop: TCP payload read ended")
				break

		_handle_packet_bg(peer, msg_type, payload)

	if peer != null:
		_flush_outbound(peer)
		peer.disconnect_from_host()


func _handle_packet_bg(peer: StreamPeerTCP, msg_type: int, payload: PackedByteArray) -> void:
	match msg_type:
		MSG_MONITORS:
			var parsed = JSON.parse_string(payload.get_string_from_utf8())
			if parsed is Array:
				_mutex.lock()
				_pending_monitors = parsed
				_mutex.unlock()
		MSG_FRAME:
			if payload.size() < 20:
				return
			var seq := payload.decode_u32(0)
			var w := payload.decode_u32(4)
			var h := payload.decode_u32(8)
			var src_w := payload.decode_u32(12)
			var src_h := payload.decode_u32(16)
			var expected := int(w) * int(h) * 3
			if w <= 0 or h <= 0 or payload.size() != 20 + expected:
				return
			var rgb := payload.slice(20)
			var img := Image.create_from_data(int(w), int(h), false, Image.FORMAT_RGB8, rgb)

			# Send ACK immediately so capture helper can prepare next frame
			var ack := PackedByteArray()
			ack.resize(12)
			ack.encode_u32(0, CMD_ACK)
			ack.encode_u32(4, 4)
			ack.encode_u32(8, seq)
			peer.put_data(ack)

			_mutex.lock()
			_latest_image = img
			_latest_src_size = Vector2i(int(src_w), int(src_h))
			_mutex.unlock()
		MSG_HOTKEY:
			var action := payload.get_string_from_utf8()
			if not action.is_empty():
				_mutex.lock()
				_pending_hotkeys.append(action)
				_mutex.unlock()
		MSG_STATUS:
			var parsed = JSON.parse_string(payload.get_string_from_utf8())
			if parsed is Dictionary:
				_mutex.lock()
				_pending_status = parsed
				_mutex.unlock()
		MSG_DISPLAY_INFO:
			var parsed = JSON.parse_string(payload.get_string_from_utf8())
			if parsed is Dictionary:
				_mutex.lock()
				_pending_display_info = parsed
				_mutex.unlock()


func _read_exact(peer: StreamPeerTCP, size: int) -> PackedByteArray:
	var out := PackedByteArray()
	while out.size() < size and _thread_running:
		peer.poll()
		var st := peer.get_status()
		if st != StreamPeerTCP.STATUS_CONNECTED:
			return PackedByteArray()
		var avail := peer.get_available_bytes()
		if avail <= 0:
			OS.delay_msec(1)
			continue
		var to_read := mini(avail, size - out.size())
		var res := peer.get_data(to_read)
		var err := int(res[0])
		var chunk: PackedByteArray = res[1]
		if err != OK or chunk.is_empty():
			return PackedByteArray()
		out.append_array(chunk)
	return out if out.size() == size else PackedByteArray()


func _flush_outbound(peer: StreamPeerTCP) -> void:
	var cmds: Array[PackedByteArray] = []
	_cmd_mutex.lock()
	if not _outbound_cmds.is_empty():
		cmds = _outbound_cmds.duplicate()
		_outbound_cmds.clear()
	_cmd_mutex.unlock()

	for pkt in cmds:
		if peer.get_status() == StreamPeerTCP.STATUS_CONNECTED:
			peer.put_data(pkt)


func _queue_command(cmd_type: int, payload: PackedByteArray) -> void:
	var pkt := PackedByteArray()
	pkt.resize(8)
	pkt.encode_u32(0, cmd_type)
	pkt.encode_u32(4, payload.size())
	if not payload.is_empty():
		pkt.append_array(payload)
	_cmd_mutex.lock()
	_outbound_cmds.append(pkt)
	_cmd_mutex.unlock()


func _effective_capture_width() -> int:
	if _super_screen:
		return 3840 if _target_res_w > 2560 else 2560
	return _max_width


func _send_config() -> void:
	var cfg := {
		"monitor": _monitor_index,
		"max_width": _effective_capture_width(),
		"fps": _target_fps,
		"hotkeys": _hotkeys_enabled,
	}
	_queue_command(CMD_CONFIG, JSON.stringify(cfg).to_utf8_buffer())


func _send_super_screen_cmd() -> void:
	if not _active:
		return
	var cmd := {
		"enabled": _super_screen,
		"w": _target_res_w,
		"h": _target_res_h,
		"dpi": _target_dpi,
		"blackout": _blackout_pc and _allow_blackout,
	}
	_queue_command(CMD_APPLY_SUPER_SCREEN, JSON.stringify(cmd).to_utf8_buffer())


func _clear_pending_state() -> void:
	_mutex.lock()
	_latest_image = null
	_latest_src_size = Vector2i.ZERO
	_pending_monitors = null
	_pending_display_info = null
	_pending_hotkeys.clear()
	_pending_status = null
	_pending_error = ""
	_mutex.unlock()

	_cmd_mutex.lock()
	_outbound_cmds.clear()
	_cmd_mutex.unlock()
	_display_info.clear()


func _find_helper_executable() -> String:
	var exe_dir := OS.get_executable_path().get_base_dir()
	var candidates := PackedStringArray([
		exe_dir.path_join("DesktopCapture.exe"),
		ProjectSettings.globalize_path("res://portable/DesktopCapture.exe"),
		ProjectSettings.globalize_path("res://dist/app/DesktopCapture.exe"),
		ProjectSettings.globalize_path("res://DesktopCapture.exe"),
	])
	for candidate in candidates:
		if FileAccess.file_exists(candidate):
			return candidate
	return ""


func _load_settings() -> void:
	_cfg.load(CONFIG_PATH)
	_curved = bool(_cfg.get_value("desktop", "curved", true))
	_screen_scale = clampf(float(_cfg.get_value("desktop", "scale", 1.0)), 0.55, 2.0)
	_max_width = clampi(int(_cfg.get_value("desktop", "max_width", 2560)), 640, 3840)
	_target_fps = clampi(int(_cfg.get_value("desktop", "fps", 60)), 10, 120)
	_monitor_index = maxi(0, int(_cfg.get_value("desktop", "monitor", 0)))
	_super_screen = bool(_cfg.get_value("desktop", "super_screen", true))
	_blackout_pc = bool(_cfg.get_value("desktop", "blackout_pc", true))
	_aspect_pref = str(_cfg.get_value("desktop", "aspect", "16:9"))
	_target_res_w = maxi(800, int(_cfg.get_value("desktop", "res_w", 1920)))
	_target_res_h = maxi(600, int(_cfg.get_value("desktop", "res_h", 1080)))
	_target_dpi = clampi(int(_cfg.get_value("desktop", "dpi", 150)), 100, 500)


func _save_settings() -> void:
	_cfg.set_value("desktop", "curved", _curved)
	_cfg.set_value("desktop", "scale", _screen_scale)
	_cfg.set_value("desktop", "max_width", _max_width)
	_cfg.set_value("desktop", "fps", _target_fps)
	_cfg.set_value("desktop", "monitor", _monitor_index)
	_cfg.set_value("desktop", "super_screen", _super_screen)
	_cfg.set_value("desktop", "blackout_pc", _blackout_pc)
	_cfg.set_value("desktop", "aspect", _aspect_pref)
	_cfg.set_value("desktop", "res_w", _target_res_w)
	_cfg.set_value("desktop", "res_h", _target_res_h)
	_cfg.set_value("desktop", "dpi", _target_dpi)
	_cfg.save(CONFIG_PATH)
