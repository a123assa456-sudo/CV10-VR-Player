extends Node3D
class_name VideoNode

const VIDEO_FILE_EXTS = ["avi", "flv", "h264", "m4v", "mkv", "mod", "mov", "mp4", "mpeg", "mpg", "ogv", "webm", "wmv", "ts", "m2ts", "mts", "rm", "rmvb", "asf", "3gp", "3g2", "vob", "f4v"]
const IMAGE_FILE_EXTS = ["png", "bmp", "tga", "webp", "jpg", "jpeg", "mpo"]
const FILE_EXTS = VIDEO_FILE_EXTS + IMAGE_FILE_EXTS
const BUTTON_SEEK_SECONDS := 10.0
const DRAG_RADIANS_PER_PIXEL := 0.0007
const LIBRARY_STATE := "user://library.cfg"
const CHECKPOINT_INTERVAL := 5.0
const GPU_STREAM_ROOT := "user://gpu_stream"
const GPU_STREAM_SEG_SECONDS := 8
const GPU_STREAM_SEEK_DEBOUNCE_MS := 280
const GPU_STREAM_KEEP_PAST_SEGS := 2

enum PLAYBACK_STATE {STOPPED, PLAYING, PAUSED}
signal playback_state_changed(state: PLAYBACK_STATE)
signal media_opened(file_name: String)
signal media_failed(file_name: String, codec: String)
signal stream_status_changed(text: String)

var is_loop = true

enum VIEW_MODE {VIDEO, IMAGE}
var _view_mode = VIEW_MODE.VIDEO

var mono_material
var stereo_materials = []
# mpo image support
var _texture2 = null
var stereo_2img_material = preload("res://material/stereo_shader_2img.tres")


var video_surface = null
enum SURFACES {PLANE, HALF_SPHERE, SPHERE, EAC_SPHERE}

var surfaces = []
var _surface_id = -1
var _is_stereo := false
var _stereo_top_bottom := false
var _swap_eyes := false
var _current_media := ""
var _library_state := ConfigFile.new()
var _checkpoint_time := CHECKPOINT_INTERVAL

var _seg_active := false
var _seg_src_path := ""
var _seg_dir := ""
var _seg_csv_path := ""
var _seg_pid := -1
var _seg_use_cuda := true
var _seg_target_size := Vector2i(4096, 2048)
var _seg_total_duration := 0.0
var _seg_base_sec := 0.0
var _seg_list: Array[Dictionary] = []
var _seg_csv_lines_read := 0
var _seg_index := -1
var _seg_waiting := false
var _seg_eof := false
var _seg_seek_pending := false
var _seg_seek_target := 0.0
var _seg_seek_due_msec := 0
var _seg_paused_before_buffer := false
var _seg_poll_msec := 0
var _seg_seq := 0
var _seg_initial_open := false
var _seg_status_text := ""

@onready var player = $VideoViewport/VideoPlayer
@onready var projection: Node3D = $Projection


# quick file navigation
var _file_list
var _current_dir
var _current_file_idx
var current_file # for file dialog

var _volume_db: float = 0.0
var volume_db: float:
	set(val):
		_volume_db = val
		if player && !is_muted():
			player.volume_db = val
	get:
		return _volume_db


# Called when the node enters the scene tree for the first time.
func _ready():
	projection.hide()
	_library_state.load(LIBRARY_STATE)
	
	# initialize materials
	stereo_materials = []
	for res in ["res://material/stereo_shader.tres", "res://material/stereo_shader360eac.tres"]:
		var m = load(res)
		m.set_shader_parameter("stereo_img", $VideoViewport.get_texture())
		m.set_shader_parameter("cross_eyes", 0)
		stereo_materials.push_back(m)
	stereo_materials.push_front(stereo_materials[0])
	stereo_materials.push_front(stereo_materials[0])
		
	mono_material = StandardMaterial3D.new()
	mono_material.albedo_texture = $VideoViewport.get_texture()
	mono_material.flags_unshaded = true
	
	
	# initialize surfaces
	for i in range(SURFACES.size()):
		surfaces.append(MeshInstance3D.new())
		surfaces[i].scale = Vector3(1000, 1000, 1000)
		surfaces[i].material_override = mono_material

	surfaces[SURFACES.PLANE].mesh = load("res://geometry/plane.obj")
	surfaces[SURFACES.PLANE].position = Vector3(0, 0, -500)

	surfaces[SURFACES.HALF_SPHERE].mesh = load("res://geometry/half_sphere.obj")
	surfaces[SURFACES.EAC_SPHERE].mesh = load("res://geometry/eac_sphere.obj")
	surfaces[SURFACES.SPHERE].mesh = load("res://geometry/sphere.obj")
	
	load_surface(SURFACES.PLANE)
	_cleanup_all_gpu_streams()


func _exit_tree() -> void:
	if player:
		player.stop()
		player.stream = null
	_stop_gpu_stream()
	for surface in surfaces:
		if not surface.get_parent():
			surface.free()


func has_active_media() -> bool:
	return not _current_media.is_empty() and (projection.visible or _seg_active)


func stop_playback() -> void:
	checkpoint()
	if player:
		player.stop()
		player.stream = null
	_stop_gpu_stream()
	_current_media = ""
	projection.hide()
	playback_state_changed.emit(PLAYBACK_STATE.STOPPED)


func _process(delta: float) -> void:
	if _seg_active:
		_poll_gpu_stream()
	if _view_mode != VIEW_MODE.VIDEO or _current_media.is_empty() or _seg_waiting or _seg_seek_pending or player.paused:
		return
	_checkpoint_time -= delta
	if _checkpoint_time <= 0.0:
		checkpoint()


func _normalize_folder(folder: String) -> String:
	var clean := folder.replace("\\", "/")
	while clean.length() > 1 and clean.ends_with("/"):
		if clean.length() == 3 and clean[1] == ":":
			break
		clean = clean.substr(0, clean.length() - 1)
	return clean


func get_imported_folders() -> PackedStringArray:
	var saved = _library_state.get_value("library", "imported_folders", PackedStringArray())
	var result := PackedStringArray()
	var seen := {}
	if saved is PackedStringArray or saved is Array:
		for item in saved:
			var norm := _normalize_folder(str(item))
			var key := norm.to_lower()
			if not norm.is_empty() and DirAccess.dir_exists_absolute(norm) and not seen.has(key):
				seen[key] = true
				result.append(norm)
	if result.is_empty():
		var fallback := _normalize_folder(str(_library_state.get_value("library", "directory", "")))
		if not fallback.is_empty() and DirAccess.dir_exists_absolute(fallback):
			result.append(fallback)
			_library_state.set_value("library", "imported_folders", result)
			_library_state.save(LIBRARY_STATE)
	return result


func add_imported_folder(folder: String) -> void:
	var norm := _normalize_folder(folder)
	if norm.is_empty() or not DirAccess.dir_exists_absolute(norm):
		return
	var folders := get_imported_folders()
	var key := norm.to_lower()
	var exists := false
	for item in folders:
		if item.to_lower() == key:
			exists = true
			break
	if not exists:
		folders.append(norm)
		_library_state.set_value("library", "imported_folders", folders)
	_library_state.set_value("library", "directory", norm)
	_library_state.save(LIBRARY_STATE)


func remove_imported_folder(folder: String) -> void:
	var key := _normalize_folder(folder).to_lower()
	var folders := get_imported_folders()
	var updated := PackedStringArray()
	for item in folders:
		if item.to_lower() != key:
			updated.append(item)
	_library_state.set_value("library", "imported_folders", updated)
	if _normalize_folder(str(_library_state.get_value("library", "directory", ""))).to_lower() == key:
		_library_state.set_value("library", "directory", updated[0] if not updated.is_empty() else "")
	_library_state.save(LIBRARY_STATE)


func has_configured_library() -> bool:
	return not get_imported_folders().is_empty()


func get_library_folder() -> String:
	var saved: String = _library_state.get_value("library", "directory", "")
	if not saved.is_empty() and DirAccess.dir_exists_absolute(saved):
		return _normalize_folder(saved)
	var folders := get_imported_folders()
	if not folders.is_empty():
		return folders[0]
	var videos := OS.get_system_dir(OS.SYSTEM_DIR_MOVIES)
	return videos if not videos.is_empty() and DirAccess.dir_exists_absolute(videos) else OS.get_system_dir(OS.SYSTEM_DIR_DOCUMENTS)


func remember_library_folder(folder: String) -> void:
	var norm := _normalize_folder(folder)
	if norm == _library_state.get_value("library", "directory", ""):
		return
	_library_state.set_value("library", "directory", norm)
	_library_state.save(LIBRARY_STATE)


func get_pc_privacy_mode() -> bool:
	return bool(_library_state.get_value("privacy", "hide_pc_view", false))


func set_pc_privacy_mode(enabled: bool) -> void:
	if get_pc_privacy_mode() == enabled:
		return
	_library_state.set_value("privacy", "hide_pc_view", enabled)
	_library_state.save(LIBRARY_STATE)


func get_last_video() -> String:
	var path: String = _library_state.get_value("library", "last_video", "")
	return path if FileAccess.file_exists(path) else ""


func get_last_position() -> float:
	return float(_library_state.get_value("library", "position", 0.0))


func get_last_duration() -> float:
	return float(_library_state.get_value("library", "duration", 0.0))


func get_playback_position() -> float:
	if _seg_active:
		if _seg_seek_pending:
			return clampf(_seg_seek_target, 0.0, _seg_total_duration)
		if _seg_waiting or _seg_index < 0 or _seg_index >= _seg_list.size():
			if _seg_index >= 0 and _seg_index < _seg_list.size():
				return clampf(_seg_base_sec + float(_seg_list[_seg_index].end), 0.0, _seg_total_duration)
			return clampf(_seg_base_sec, 0.0, _seg_total_duration)
		return clampf(_seg_base_sec + float(_seg_list[_seg_index].start) + player.stream_position, 0.0, _seg_total_duration)
	return player.stream_position if (player and player.stream) else 0.0


func get_playback_length() -> float:
	if _seg_active:
		return _seg_total_duration
	return player.get_stream_length() if (player and player.stream) else 0.0


func checkpoint() -> void:
	if _view_mode != VIEW_MODE.VIDEO or _current_media.is_empty():
		return
	if _seg_active and _seg_initial_open:
		return
	_checkpoint_time = CHECKPOINT_INTERVAL
	_library_state.set_value("library", "last_video", _current_media)
	_library_state.set_value("library", "position", get_playback_position())
	_library_state.set_value("library", "duration", get_playback_length())
	_library_state.set_value("library", "projection", _surface_id)
	_library_state.set_value("library", "layout", get_layout())
	_library_state.set_value("library", "swap", _swap_eyes)
	_library_state.save(LIBRARY_STATE)


func get_layout() -> MediaProbe.Layout:
	if not _is_stereo:
		return MediaProbe.Layout.MONO
	return MediaProbe.Layout.TOP_BOTTOM if _stereo_top_bottom else MediaProbe.Layout.SIDE_BY_SIDE


func get_projection_format() -> int:
	return _surface_id


func are_eyes_swapped() -> bool:
	return _swap_eyes


func _adjust_plane_size():
	var texture = player.get_video_texture()
	if _view_mode == VIEW_MODE.IMAGE:
		texture = mono_material.albedo_texture
	if _surface_id == SURFACES.PLANE and texture:
		var tex = texture.get_size()
		if tex.y <= 0:
			return
		var eye_aspect := 1.0
		if _is_stereo and not _texture2:
			eye_aspect = 2.0 if _stereo_top_bottom else 0.5
		video_surface.scale.x = video_surface.scale.y * tex.x / tex.y * eye_aspect


func recenter_view(view: Transform3D) -> void:
	projection.global_transform = view


func rotate_view(motion: Vector2) -> void:
	var angles := projection.global_rotation
	angles.y -= motion.x * DRAG_RADIANS_PER_PIXEL
	angles.x = clampf(angles.x - motion.y * DRAG_RADIANS_PER_PIXEL, -PI / 2.0, PI / 2.0)
	projection.global_rotation = angles

func _load_mpo(buffer):
	# TODO
	# first image
	var img = Image.new()
	img.load_jpg_from_buffer(buffer)
	
	
	var img2 = Image.new()
	var buffer2 = null
	
	for i in range(3, buffer.size() - 4):
		if buffer.subarray(i,i+3).hex_encode() == "ffd8ffe1":
			buffer2 = buffer.subarray(i, -1)
	if buffer2:
		img2.load_jpg_from_buffer(buffer2)
		_texture2 = ImageTexture.new()
		_texture2.create_from_image(img2)
	
	return img

# stupid workaround
func _load_external_tex(path: String):
	var extension := path.get_extension().to_lower()
	if not extension in IMAGE_FILE_EXTS:
		return null

	var tex_file = FileAccess.open(path, FileAccess.READ)
	if not tex_file:
		return null
	var bytes = tex_file.get_buffer(tex_file.get_length())
	var img = Image.new()
	if extension == "png":
		img.load_png_from_buffer(bytes)
	if extension == "bmp":
		img.load_bmp_from_buffer(bytes)
	if extension == "tga":
		img.load_tga_from_buffer(bytes)
	if extension == "webp":
		img.load_webp_from_buffer(bytes)
	if extension in ["jpg", "jpeg"]:
		img.load_jpg_from_buffer(bytes)
	if extension == "mpo":
		img = _load_mpo(bytes)
	tex_file.close()
	return null if img.is_empty() else ImageTexture.create_from_image(img)

func load_media_file(path: String, resume: bool = false, playback_override: String = "") -> bool:
	checkpoint()
	if player:
		player.stop()
		player.stream = null
	_stop_gpu_stream()
	var restore := resume and path == get_last_video()
	var is_video := path.get_extension().to_lower() in VIDEO_FILE_EXTS
	var info := MediaProbe.detect(path) if is_video else MediaProbe.new()
	if is_video and not info.supported:
		media_failed.emit(path.get_file(), info.unsupported_reason)
		return false
	if is_video and playback_override.is_empty() and not info.needs_transcode and info.needs_gpu_stream:
		return _open_gpu_stream_video(path, info, restore)
	var actual_video_path := playback_override if not playback_override.is_empty() else path
	if is_video and playback_override.is_empty() and info.needs_transcode:
		actual_video_path = MediaProbe.transcode_sync(path, info)
		if actual_video_path.is_empty():
			media_failed.emit(path.get_file(), info.transcode_reason)
			return false
	# try to load video
	var texture
	_texture2 = null # mpo support
		# try to load image
	texture = _load_external_tex(path)
	if texture:
		_view_mode = VIEW_MODE.IMAGE
		player.stop()

	elif is_video and _load_video(actual_video_path):
		texture = $VideoViewport.get_texture()
		_view_mode = VIEW_MODE.VIDEO
	else:
		var reason := ""
		if is_video:
			reason = MediaProbe.codec_display_name(info.codec) if not info.codec.is_empty() else "解码不支持"
		media_failed.emit(path.get_file(), reason)
		return false
	
	if path.get_base_dir() != _current_dir:
		_current_dir = path.get_base_dir()
		_file_list = _get_file_list(_current_dir)
	_current_file_idx = _file_list.find(path.get_file())
	current_file = path.get_file()
	_current_media = path

	mono_material.albedo_texture = texture
	for m in stereo_materials:
		m.set_shader_parameter("stereo_img", texture)
	if _texture2:
		stereo_2img_material.set_shader_parameter("stereo_img", texture)
		stereo_2img_material.set_shader_parameter("stereo_img2", _texture2)

	if _view_mode == VIEW_MODE.VIDEO:
		if restore:
			_set_video_format(
				int(_library_state.get_value("library", "projection", SURFACES.PLANE)),
				int(_library_state.get_value("library", "layout", MediaProbe.Layout.MONO)),
				bool(_library_state.get_value("library", "swap", false)))
			set_video_position(get_last_position())
		else:
			_set_video_format(info.projection, info.layout, info.swap_eyes)
		var video_size: Vector2 = player.get_video_texture().get_size()
		var fmt_summary := MediaProbe.format_summary(get_projection_format(), get_layout())
		print("CV10 Player: video opened (%s, %d × %d%s)" % [info.codec, int(video_size.x), int(video_size.y), (", " + fmt_summary) if not fmt_summary.is_empty() else ""])
		if not restore:
			_library_state.set_value("library", "directory", path.get_base_dir())
		checkpoint()
	set_stereo(_is_stereo)
	projection.show()
	media_opened.emit(current_file)
	return true


func _set_video_format(surface: int, layout: int, swap: bool) -> void:
	load_surface(surface if surface >= SURFACES.PLANE and surface <= SURFACES.EAC_SPHERE else SURFACES.PLANE)
	if layout in [MediaProbe.Layout.SIDE_BY_SIDE, MediaProbe.Layout.TOP_BOTTOM]:
		set_stereo_layout(layout == MediaProbe.Layout.TOP_BOTTOM)
	else:
		set_stereo(false)
	set_swap_eyes(swap)


func _load_video(video):
	var stream = FFmpegVideoStream.new()
	stream.file = video
	var previous_stream = player.stream
	var previous_position = player.stream_position
	var was_playing = player.is_playing()
	var was_paused = player.paused
	player.stream = stream
	if not player.get_video_texture():
		player.stream = previous_stream
		if was_playing:
			player.play()
			player.stream_position = previous_position
			player.paused = was_paused
		return false
	
	$VideoViewport.size = player.get_video_texture().get_size()
	player.play()
	playback_state_changed.emit(PLAYBACK_STATE.PLAYING)
	player.paused = false
	return true
	
# p in seconds
func set_video_position(p):
	if _seg_active:
		var target := clampf(float(p), 0.0, maxf(0.0, _seg_total_duration - 0.2))
		if not _seg_waiting and not _seg_seek_pending and player and player.stream:
			_seg_paused_before_buffer = player.paused
		for i in _seg_list.size():
			var seg: Dictionary = _seg_list[i]
			var seg_start := _seg_base_sec + float(seg.start)
			var seg_end := _seg_base_sec + float(seg.end)
			if target >= seg_start - 0.05 and target < seg_end and FileAccess.file_exists(str(seg.path)):
				_seg_seek_pending = false
				var local_pos := maxf(0.0, target - seg_start)
				if i == _seg_index and not _seg_waiting and player.stream:
					player.stream_position = local_pos
				else:
					_play_segment(i, local_pos)
				return
		_seg_seek_pending = true
		_seg_seek_target = target
		_seg_seek_due_msec = Time.get_ticks_msec() + GPU_STREAM_SEEK_DEBOUNCE_MS
		_set_stream_status("正在跳转到 %s…（GPU 缓冲中）" % _format_mmss(target))
		return
	if player.stream:
		player.stream_position = clampf(p, 0.0, maxf(0.0, player.get_stream_length() - 0.05))


func set_stereo(is_stereo):
	if !is_stereo:
		video_surface.material_override = mono_material
		_is_stereo = false
	else:
		video_surface.material_override = stereo_materials[_surface_id]
		_is_stereo = true
		
		# mpo support
		if _texture2:
			video_surface.material_override = stereo_2img_material
	_adjust_plane_size()


func set_stereo_layout(top_bottom: bool) -> void:
	_stereo_top_bottom = top_bottom
	for material in stereo_materials:
		material.set_shader_parameter("stereo_top_bottom", top_bottom)
	set_stereo(true)


func load_surface(surface_id):
	if surface_id == _surface_id:
		return
	
	if video_surface:
		projection.remove_child(video_surface)
	video_surface = surfaces[surface_id]
	projection.add_child(video_surface)
	_surface_id = surface_id
	_adjust_plane_size()
	set_stereo(_is_stereo) # refresh material

func toggle_pause():
	if _view_mode != VIEW_MODE.VIDEO:
		return
	if _seg_active and _seg_waiting:
		_seg_paused_before_buffer = not _seg_paused_before_buffer
		playback_state_changed.emit(PLAYBACK_STATE.PAUSED if _seg_paused_before_buffer else PLAYBACK_STATE.PLAYING)
		return
	if not player.stream:
		return
	if player.is_playing():
		if player.paused:
			player.paused = false
			playback_state_changed.emit(PLAYBACK_STATE.PLAYING)

		else:
			player.paused = true
			playback_state_changed.emit(PLAYBACK_STATE.PAUSED)
	else:
		player.play()
		#set_video_position(0)
		playback_state_changed.emit(PLAYBACK_STATE.PLAYING)


func zoom_in():
	if _surface_id == SURFACES.PLANE:
		video_surface.scale.x *= 1.125
		video_surface.scale.y *= 1.125
func zoom_out():
	if _surface_id == SURFACES.PLANE:
		video_surface.scale.x /= 1.125
		video_surface.scale.y /= 1.125



func _on_video_player_finished():
	if _seg_active:
		_parse_segment_csv()
		if _seg_index + 1 < _seg_list.size():
			_play_segment(_seg_index + 1, 0.0)
		elif _seg_eof:
			if is_loop:
				if _seg_base_sec < 0.1 and not _seg_list.is_empty() and FileAccess.file_exists(str(_seg_list[0].path)):
					_play_segment(0, 0.0)
				else:
					_start_gpu_stream_at(0.0)
			else:
				playback_state_changed.emit(PLAYBACK_STATE.STOPPED)
		else:
			_seg_waiting = true
			_set_stream_status("正在缓冲下一段…")
		return
	if is_loop:
		set_video_position(0)
		player.play()
		print("start again")
	else:
		playback_state_changed.emit(PLAYBACK_STATE.STOPPED)

func set_swap_eyes(swap_eyes):
	_swap_eyes = swap_eyes
	for m in stereo_materials:
		m.set_shader_parameter("cross_eyes", int(swap_eyes))
	stereo_2img_material.set_shader_parameter("cross_eyes", int(swap_eyes))

## STATIC UTILITY FUNCTION
func _get_file_list(dir_path):
	var files = []
	var dir = DirAccess.open(dir_path)
	if dir:
		for file in dir.get_files():
			if file.get_extension().to_lower() not in FILE_EXTS:
				continue
			files.push_back(file)
	return files

func load_next_file():
	if not _file_list:
		return
	if _current_file_idx + 1 < _file_list.size():
		_current_file_idx += 1
	else:
		_current_file_idx = 0
	load_media_file(_current_dir + '/' + _file_list[_current_file_idx])
func load_prev_file():
	if not _file_list:
		return
	if _current_file_idx > 0:
		_current_file_idx -= 1
	else:
		_current_file_idx = _file_list.size() - 1
	load_media_file(_current_dir + '/' + _file_list[_current_file_idx])


func skip_forward():
	seek_relative(BUTTON_SEEK_SECONDS)
	
func skip_backward():
	seek_relative(-BUTTON_SEEK_SECONDS)


func seek_relative(seconds: float) -> void:
	if _view_mode == VIEW_MODE.VIDEO and (_seg_active or player.stream):
		set_video_position(get_playback_position() + seconds)

func press_left():
	if _view_mode == VIEW_MODE.VIDEO:
		skip_backward()
	else:
		load_prev_file()
func press_right():
	if _view_mode == VIEW_MODE.VIDEO:
		skip_forward()
	else:
		load_next_file()


func set_mute(val: bool):
	if val:
		player.volume = 0
	else:
		player.volume_db = volume_db
func is_muted() -> bool:
	return player != null and player.volume == 0

func raise_volume():
	volume_db = minf(volume_db + 5.0, 12.0)
func lower_volume():
	volume_db = maxf(volume_db - 5.0, -60.0)


func _set_stream_status(text: String) -> void:
	if text == _seg_status_text:
		return
	_seg_status_text = text
	stream_status_changed.emit(text)


func _format_mmss(seconds: float) -> String:
	var t := maxi(0, int(seconds))
	@warning_ignore("integer_division")
	var mins := t / 60
	if mins < 60:
		return "%d:%02d" % [mins, t % 60]
	@warning_ignore("integer_division")
	return "%d:%02d:%02d" % [mins / 60, mins % 60, t % 60]


func _remove_dir_recursive(dir_path: String) -> void:
	if dir_path.is_empty() or not DirAccess.dir_exists_absolute(dir_path):
		return
	var dir := DirAccess.open(dir_path)
	if dir:
		for file_name in dir.get_files():
			DirAccess.remove_absolute(dir_path.path_join(file_name))
		for sub_name in dir.get_directories():
			_remove_dir_recursive(dir_path.path_join(sub_name))
	DirAccess.remove_absolute(dir_path)


func _cleanup_all_gpu_streams() -> void:
	var root_dir := ProjectSettings.globalize_path(GPU_STREAM_ROOT)
	if not DirAccess.dir_exists_absolute(root_dir):
		return
	var dir := DirAccess.open(root_dir)
	if dir == null:
		return
	for sub_name in dir.get_directories():
		_remove_dir_recursive(root_dir.path_join(sub_name))
	for file_name in dir.get_files():
		DirAccess.remove_absolute(root_dir.path_join(file_name))


func _stop_gpu_stream(keep_active: bool = false) -> void:
	if _seg_pid > 0:
		if OS.is_process_running(_seg_pid):
			OS.kill(_seg_pid)
		_seg_pid = -1
	if not _seg_dir.is_empty():
		_remove_dir_recursive(_seg_dir)
		for _retry in 15:
			if not DirAccess.dir_exists_absolute(_seg_dir):
				break
			OS.delay_msec(20)
			_remove_dir_recursive(_seg_dir)
		_seg_dir = ""
	_seg_csv_path = ""
	_seg_list.clear()
	_seg_csv_lines_read = 0
	_seg_index = -1
	_seg_waiting = false
	_seg_eof = false
	_seg_seek_pending = false
	_seg_seek_target = 0.0
	_seg_seek_due_msec = 0
	if not keep_active:
		_seg_active = false
		_seg_src_path = ""
		_seg_total_duration = 0.0
		_seg_base_sec = 0.0
		_seg_paused_before_buffer = false
		_seg_initial_open = false
		_set_stream_status("")


func _open_gpu_stream_video(path: String, info: MediaProbe, restore: bool) -> bool:
	if path.get_base_dir() != _current_dir:
		_current_dir = path.get_base_dir()
		_file_list = _get_file_list(_current_dir)
	_current_file_idx = _file_list.find(path.get_file())
	current_file = path.get_file()
	_current_media = path
	_view_mode = VIEW_MODE.VIDEO
	_texture2 = null

	var texture = $VideoViewport.get_texture()
	mono_material.albedo_texture = texture
	for m in stereo_materials:
		m.set_shader_parameter("stereo_img", texture)

	if restore:
		_set_video_format(
			int(_library_state.get_value("library", "projection", SURFACES.PLANE)),
			int(_library_state.get_value("library", "layout", MediaProbe.Layout.MONO)),
			bool(_library_state.get_value("library", "swap", false)))
	else:
		_set_video_format(info.projection, info.layout, info.swap_eyes)
		_library_state.set_value("library", "directory", path.get_base_dir())

	projection.hide()
	_seg_active = true
	_seg_src_path = path
	_seg_total_duration = info.duration
	_seg_target_size = MediaProbe.gpu_stream_target_size(info.dimensions)
	_seg_use_cuda = MediaProbe.supports_cuda_stream()
	_seg_initial_open = true
	_seg_paused_before_buffer = false
	_seg_seek_pending = false

	var start_sec := clampf(get_last_position(), 0.0, maxf(0.0, info.duration - 2.0)) if restore else 0.0
	if not _start_gpu_stream_at(start_sec):
		_stop_gpu_stream()
		_current_media = ""
		media_failed.emit(path.get_file(), "GPU 流式启动失败")
		return false
	media_opened.emit(current_file)
	return true


func _start_gpu_stream_at(start_sec: float) -> bool:
	var muted: bool = is_muted()
	if player:
		player.stop()
		player.stream = null
		if muted:
			player.volume = 0
		else:
			player.volume_db = volume_db
	_stop_gpu_stream(true)
	var ffmpeg := MediaProbe.tool("ffmpeg")
	if not FileAccess.file_exists(ffmpeg):
		return false
	_seg_seq += 1
	_seg_dir = ProjectSettings.globalize_path(GPU_STREAM_ROOT).path_join("s_%d_%d" % [Time.get_ticks_usec(), _seg_seq])
	DirAccess.make_dir_recursive_absolute(_seg_dir)
	_seg_csv_path = _seg_dir.path_join("list.csv")
	_seg_base_sec = maxf(0.0, start_sec)
	_seg_waiting = true
	_seg_poll_msec = 0

	var args := MediaProbe.build_gpu_stream_args(
		_seg_src_path,
		_seg_dir.path_join("seg_%05d.mp4"),
		_seg_csv_path,
		_seg_base_sec,
		_seg_target_size,
		GPU_STREAM_SEG_SECONDS,
		_seg_use_cuda
	)
	_seg_pid = OS.create_process(ffmpeg, args)
	if _seg_pid <= 0:
		_seg_pid = -1
		return false
	if _seg_base_sec < 1.0:
		_set_stream_status("正在 GPU 实时解码 8K…（约 4 秒开播）")
	else:
		_set_stream_status("正在 GPU 实时解码 8K（%s）…" % _format_mmss(_seg_base_sec))
	return true


func _parse_segment_csv() -> void:
	if _seg_csv_path.is_empty() or not FileAccess.file_exists(_seg_csv_path):
		return
	var text := FileAccess.get_file_as_string(_seg_csv_path)
	if text.is_empty():
		return
	var lines := text.split("\n")
	while _seg_csv_lines_read < lines.size():
		var raw := lines[_seg_csv_lines_read].strip_edges()
		if raw.is_empty():
			if _seg_csv_lines_read == lines.size() - 1:
				break
			_seg_csv_lines_read += 1
			continue
		var parts := raw.split(",")
		if parts.size() < 3:
			if _seg_csv_lines_read == lines.size() - 1:
				break
			_seg_csv_lines_read += 1
			continue
		var fname := parts[0].strip_edges()
		var seg_path := _seg_dir.path_join(fname)
		if not FileAccess.file_exists(seg_path):
			break
		_seg_list.append({
			"path": seg_path,
			"start": float(parts[1]),
			"end": float(parts[2]),
		})
		_seg_csv_lines_read += 1


func _fail_gpu_stream(reason: String) -> void:
	var fname := str(current_file)
	_stop_gpu_stream()
	_current_media = ""
	media_failed.emit(fname, reason)


func _poll_gpu_stream() -> void:
	var now := Time.get_ticks_msec()
	if _seg_seek_pending and now >= _seg_seek_due_msec:
		_seg_seek_pending = false
		if not _start_gpu_stream_at(_seg_seek_target):
			_fail_gpu_stream("GPU 流式跳转失败")
		return
	if now - _seg_poll_msec < 100:
		return
	_seg_poll_msec = now
	_parse_segment_csv()

	if _seg_pid > 0 and not OS.is_process_running(_seg_pid):
		_seg_pid = -1
		_seg_eof = true
		_parse_segment_csv()
		if _seg_list.is_empty():
			if _seg_use_cuda:
				_seg_use_cuda = false
				if not _start_gpu_stream_at(_seg_base_sec):
					_fail_gpu_stream("GPU 流式解码失败")
				return
			_fail_gpu_stream("GPU 流式解码失败")
			return

	if _seg_waiting and not _seg_seek_pending:
		var next_idx := _seg_index + 1
		if next_idx < _seg_list.size():
			_play_segment(next_idx, 0.0)
		elif _seg_eof:
			if is_loop:
				_start_gpu_stream_at(0.0)
			else:
				_seg_waiting = false
				_set_stream_status("")
				playback_state_changed.emit(PLAYBACK_STATE.STOPPED)


func _play_segment(idx: int, local_offset: float = 0.0) -> void:
	if idx < 0 or idx >= _seg_list.size():
		return
	var seg_path := str(_seg_list[idx].path)
	var muted: bool = is_muted()
	if not _load_video(seg_path):
		if _seg_use_cuda:
			_seg_use_cuda = false
			_start_gpu_stream_at(_seg_base_sec)
		else:
			_fail_gpu_stream("GPU 分段加载失败")
		return
	if muted:
		player.volume = 0
	else:
		player.volume_db = volume_db
	if local_offset > 0.05:
		player.stream_position = local_offset
	if _seg_paused_before_buffer:
		player.paused = true
		playback_state_changed.emit(PLAYBACK_STATE.PAUSED)

	_seg_index = idx
	_seg_waiting = false
	if _seg_initial_open:
		_seg_initial_open = false
		print("CV10 Player: GPU stream opened (%d × %d @ %s)" % [_seg_target_size.x, _seg_target_size.y, "CUDA" if _seg_use_cuda else "SW"])
		checkpoint()

	set_stereo(_is_stereo)
	projection.show()
	_set_stream_status("")

	var prune_before := _seg_index - GPU_STREAM_KEEP_PAST_SEGS
	for i in range(0, maxi(0, prune_before)):
		var old_path := str(_seg_list[i].path)
		if not old_path.is_empty() and FileAccess.file_exists(old_path):
			DirAccess.remove_absolute(old_path)
