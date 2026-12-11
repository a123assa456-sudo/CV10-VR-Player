extends RefCounted
class_name MediaProbe

const BUNDLED_VIDEO_CODECS := ["h263", "h264", "mpeg4", "vp8", "vp9"]
const BUNDLED_DEMUXERS := ["avi", "flv", "matroska", "webm", "mov", "mp4", "m4a", "3gp", "3g2", "mj2"]
const UNSUPPORTED_EXTS := ["wmv", "asf", "ogv", "ogg", "mpg", "mpeg", "m2ts", "ts", "mts", "rm", "rmvb", "vob", "mod", "h264"]
const TRANSCODE_CACHE := "user://transcode_cache"

enum Layout { UNKNOWN = -1, MONO, SIDE_BY_SIDE, TOP_BOTTOM }
enum ProjectionMode { UNKNOWN = -1, PLANE, HALF_SPHERE, SPHERE, EAC_SPHERE }

static var _cached_h264_encoder := ""
static var _cached_sw_h264_encoder := ""
static var _cached_cuda_stream := -1

var layout := Layout.UNKNOWN
var projection := ProjectionMode.UNKNOWN
var swap_eyes := false
var codec := ""
var pix_fmt := ""
var format_name := ""
var dimensions := Vector2i.ZERO
var duration := 0.0
var supported := true
var needs_transcode := false
var needs_gpu_stream := false
var remux_only := false
var transcode_reason := ""
var unsupported_reason := ""


static func tool(name: String) -> String:
	var exe_dir := OS.get_executable_path().get_base_dir()
	var candidates := PackedStringArray([
		exe_dir.path_join(name + ".exe"),
		exe_dir.path_join("addons/ffmpeg/win64/" + name + ".exe"),
		exe_dir.path_join("addons/ffmpeg/tools/" + name + ".exe"),
		ProjectSettings.globalize_path("res://addons/ffmpeg/win64/" + name + ".exe"),
		ProjectSettings.globalize_path("res://addons/ffmpeg/tools/" + name + ".exe"),
	])
	for candidate in candidates:
		if FileAccess.file_exists(candidate):
			return candidate
	return ProjectSettings.globalize_path("res://addons/ffmpeg/tools/" + name + ".exe")


static func uses_bundled_minimal_ffmpeg() -> bool:
	var exe_dir := OS.get_executable_path().get_base_dir()
	var candidates := PackedStringArray([
		exe_dir.path_join("avcodec-60.dll"),
		exe_dir.path_join("addons/ffmpeg/win64/avcodec-60.dll"),
		ProjectSettings.globalize_path("res://addons/ffmpeg/win64/avcodec-60.dll"),
	])
	for dll_path in candidates:
		if FileAccess.file_exists(dll_path):
			var f := FileAccess.open(dll_path, FileAccess.READ)
			if f:
				var size := f.get_length()
				f.close()
				return size < 15_000_000
	return true


static func format_summary(proj: int, lay: int) -> String:
	var proj_label := ""
	match proj:
		ProjectionMode.HALF_SPHERE:
			proj_label = "180°"
		ProjectionMode.SPHERE:
			proj_label = "360°"
		ProjectionMode.EAC_SPHERE:
			proj_label = "360° EAC"
	match lay:
		Layout.SIDE_BY_SIDE:
			return ("%s 左右双目" % proj_label) if not proj_label.is_empty() else "3D 左右双目"
		Layout.TOP_BOTTOM:
			return ("%s 上下双目" % proj_label) if not proj_label.is_empty() else "3D 上下双目"
		_:
			match proj:
				ProjectionMode.HALF_SPHERE:
					return "180° 单目"
				ProjectionMode.SPHERE:
					return "360° 全景"
				ProjectionMode.EAC_SPHERE:
					return "360° EAC"
				_:
					return ""


static func codec_display_name(codec_name: String) -> String:
	match codec_name.to_lower():
		"hevc", "h265":
			return "HEVC/H.265"
		"h264":
			return "H.264"
		"av1":
			return "AV1"
		"mpeg2video":
			return "MPEG-2"
		"mpeg1video":
			return "MPEG-1"
		"mpeg4":
			return "MPEG-4"
		"wmv1", "wmv2", "wmv3":
			return codec_name.to_upper()
		"vc1":
			return "VC-1"
		"flv1":
			return "FLV1"
		"mjpeg":
			return "MJPEG"
		"theora":
			return "Theora"
		"prores":
			return "ProRes"
		"":
			return ""
		_:
			return codec_name.to_upper()


static func from_ffprobe_json(json_text: String, path: String) -> MediaProbe:
	var result := MediaProbe.new()
	var parsed = JSON.parse_string(json_text)
	var fmt_tags := {}
	if parsed is Dictionary:
		var fmt = parsed.get("format", {})
		if fmt is Dictionary:
			result.format_name = str(fmt.get("format_name", ""))
			result.duration = float(fmt.get("duration", 0.0))
			var tags = fmt.get("tags", {})
			if tags is Dictionary:
				fmt_tags = tags
		var streams = parsed.get("streams", [])
		if streams is Array and not streams.is_empty():
			result.read_metadata(streams[0])
	if not fmt_tags.is_empty():
		result.read_format_tags(fmt_tags)
	result.read_file_name(path.get_file().get_basename())
	if result.projection == ProjectionMode.UNKNOWN or result.layout == Layout.UNKNOWN:
		var parent_name := path.get_base_dir().get_file()
		if not parent_name.is_empty():
			result.read_file_name(parent_name, false)
	result.evaluate_support(path)
	return result


static func detect(path: String) -> MediaProbe:
	var probe := tool("ffprobe")
	if FileAccess.file_exists(probe):
		var output := []
		var args := PackedStringArray(["-v", "error", "-protocol_whitelist", "file", "-select_streams", "V:0",
			"-probesize", "3000000", "-analyzeduration", "1000000", "-show_format", "-show_streams", "-of", "json", "-i", path])
		if OS.execute(probe, args, output) == 0 and not output.is_empty():
			var result := from_ffprobe_json(output[0], path)
			if result.supported and (result.layout == Layout.UNKNOWN or result.projection == ProjectionMode.UNKNOWN):
				result._analyze_visual_and_geometry(path)
			return result
		var failed := MediaProbe.new()
		failed.read_file_name(path.get_file().get_basename())
		failed.evaluate_support(path)
		return failed
	var result := MediaProbe.new()
	result.read_file_name(path.get_file().get_basename())
	if uses_bundled_minimal_ffmpeg() and path.get_extension().to_lower() in UNSUPPORTED_EXTS:
		if not FileAccess.file_exists(tool("ffmpeg")):
			result.supported = false
			result.unsupported_reason = "封装 %s" % path.get_extension().to_upper()
			return result
		result.needs_transcode = true
		result.transcode_reason = "封装 " + path.get_extension().to_upper()
	if result.layout == Layout.UNKNOWN or result.projection == ProjectionMode.UNKNOWN:
		result._analyze_visual_and_geometry(path)
	return result


func evaluate_support(path: String) -> void:
	needs_transcode = false
	needs_gpu_stream = false
	remux_only = false
	transcode_reason = ""
	if not uses_bundled_minimal_ffmpeg():
		if codec.is_empty():
			supported = false
			unsupported_reason = "无有效视频轨道" if not format_name.is_empty() else "无法识别视频流"
		else:
			supported = true
			unsupported_reason = ""
			_evaluate_gpu_stream()
		return
	if codec.is_empty():
		supported = false
		unsupported_reason = "无有效视频轨道" if not format_name.is_empty() else "无法识别视频流"
		return
	var demuxer_ok := false
	for token in format_name.to_lower().split(",", false):
		if token.strip_edges() in BUNDLED_DEMUXERS:
			demuxer_ok = true
			break
	var codec_ok := codec.to_lower() in BUNDLED_VIDEO_CODECS
	if demuxer_ok and codec_ok:
		supported = true
		unsupported_reason = ""
		_evaluate_gpu_stream()
		return
	var reason := codec_display_name(codec) if not codec_ok else ("封装 " + path.get_extension().to_upper())
	if reason == "封装 ":
		reason = "封装 " + format_name
	if FileAccess.file_exists(tool("ffmpeg")):
		supported = true
		needs_transcode = true
		remux_only = codec_ok
		transcode_reason = reason
		unsupported_reason = ""
	else:
		supported = false
		unsupported_reason = reason


static func transcode_cache_path(path: String) -> String:
	var cache_dir := ProjectSettings.globalize_path(TRANSCODE_CACHE)
	DirAccess.make_dir_recursive_absolute(cache_dir)
	var key := ("%s:%d" % [path, FileAccess.get_modified_time(path)]).sha256_text()
	return cache_dir.path_join(key + ".mp4")


static func has_transcode_cache(path: String) -> bool:
	var cache := transcode_cache_path(path)
	if not FileAccess.file_exists(cache):
		return false
	var f := FileAccess.open(cache, FileAccess.READ)
	if f == null:
		return false
	var length := f.get_length()
	f.close()
	return length > 1024


static func prune_transcode_cache(max_bytes: int = 4_294_967_296) -> void:
	var cache_dir := ProjectSettings.globalize_path(TRANSCODE_CACHE)
	var dir := DirAccess.open(cache_dir)
	if dir == null:
		return
	var items: Array[Dictionary] = []
	var total := 0
	for file_name in dir.get_files():
		if not file_name.to_lower().ends_with(".mp4"):
			continue
		var full := cache_dir.path_join(file_name)
		var f := FileAccess.open(full, FileAccess.READ)
		var sz := f.get_length() if f else 0
		if f:
			f.close()
		total += sz
		items.append({"path": full, "size": sz, "mtime": FileAccess.get_modified_time(full)})
	if total <= max_bytes:
		return
	items.sort_custom(func(a: Dictionary, b: Dictionary) -> bool: return int(a.mtime) < int(b.mtime))
	for item in items:
		if total <= max_bytes:
			break
		if DirAccess.remove_absolute(str(item.path)) == OK:
			total -= int(item.size)


static func _pick_first_working_encoder(candidates: PackedStringArray, fallback: String) -> String:
	var ffmpeg := tool("ffmpeg")
	if not FileAccess.file_exists(ffmpeg):
		return fallback
	var tmp_dir := ProjectSettings.globalize_path("user://probe_tmp")
	DirAccess.make_dir_recursive_absolute(tmp_dir)
	for enc in candidates:
		var tmp_mp4 := tmp_dir.path_join("enc_test_%s.mp4" % enc)
		var args := PackedStringArray([
			"-nostdin", "-y", "-v", "error", "-f", "lavfi", "-i", "testsrc2=s=256x256:d=0.1",
			"-c:v", enc, "-pix_fmt", "yuv420p", tmp_mp4
		])
		var code := OS.execute(ffmpeg, args, [])
		var ok := code == 0 and FileAccess.file_exists(tmp_mp4)
		if ok:
			var f := FileAccess.open(tmp_mp4, FileAccess.READ)
			ok = f != null and f.get_length() > 0
			if f:
				f.close()
		if FileAccess.file_exists(tmp_mp4):
			DirAccess.remove_absolute(tmp_mp4)
		if ok:
			return enc
	return fallback


static func pick_sw_h264_encoder() -> String:
	if not _cached_sw_h264_encoder.is_empty():
		return _cached_sw_h264_encoder
	_cached_sw_h264_encoder = _pick_first_working_encoder(PackedStringArray(["libx264", "libopenh264"]), "libopenh264")
	return _cached_sw_h264_encoder


static func pick_h264_encoder() -> String:
	if not _cached_h264_encoder.is_empty():
		return _cached_h264_encoder
	_cached_h264_encoder = _pick_first_working_encoder(
		PackedStringArray(["h264_nvenc", "h264_qsv", "h264_amf", "h264_mf", "libx264", "libopenh264"]),
		"libopenh264"
	)
	return _cached_h264_encoder


func _evaluate_gpu_stream() -> void:
	var is_over_4k := dimensions.x > 4096 or dimensions.y > 4096
	var is_high_bitdepth_4k := (dimensions.x >= 3840 or dimensions.y >= 2160) and ("10" in pix_fmt or "12" in pix_fmt or "16" in pix_fmt)
	if (is_over_4k or is_high_bitdepth_4k) and FileAccess.file_exists(tool("ffmpeg")):
		needs_gpu_stream = true


static func supports_cuda_stream() -> bool:
	if _cached_cuda_stream != -1:
		return _cached_cuda_stream == 1
	var ffmpeg := tool("ffmpeg")
	if not FileAccess.file_exists(ffmpeg):
		_cached_cuda_stream = 0
		return false
	var args := PackedStringArray([
		"-nostdin", "-y", "-v", "error",
		"-init_hw_device", "cuda=cu", "-filter_hw_device", "cu",
		"-f", "lavfi", "-i", "testsrc2=s=256x256:d=0.1",
		"-vf", "format=nv12,hwupload,scale_cuda=256:256:format=nv12",
		"-c:v", "h264_nvenc", "-preset", "p1", "-f", "null", "-"
	])
	var ok := OS.execute(ffmpeg, args, []) == 0
	_cached_cuda_stream = 1 if ok else 0
	return ok


static func gpu_stream_target_size(dims: Vector2i, max_dim: int = 4096) -> Vector2i:
	if dims.x <= 0 or dims.y <= 0:
		return Vector2i(4096, 2048)
	var scale := minf(1.0, float(max_dim) / float(maxi(dims.x, dims.y)))
	var w := maxi(2, int(floor(float(dims.x) * scale / 2.0)) * 2)
	var h := maxi(2, int(floor(float(dims.y) * scale / 2.0)) * 2)
	return Vector2i(w, h)


static func _append_h264_encoder_args(args: PackedStringArray, encoder: String, realtime: bool = false) -> void:
	match encoder:
		"h264_nvenc":
			if realtime:
				args.append_array(["-c:v", "h264_nvenc", "-preset", "p1", "-rc", "vbr", "-cq", "23", "-maxrate", "25M", "-bufsize", "50M"])
			else:
				args.append_array(["-c:v", "h264_nvenc", "-preset", "p4", "-cq", "22"])
		"h264_qsv":
			args.append_array(["-c:v", "h264_qsv", "-global_quality", "22"])
		"h264_amf":
			args.append_array(["-c:v", "h264_amf", "-quality", "speed"])
		"h264_mf":
			args.append_array(["-c:v", "h264_mf"])
		"libx264":
			args.append_array(["-c:v", "libx264", "-preset", "ultrafast" if realtime else "veryfast", "-crf", "23" if realtime else "22"])
		_:
			args.append_array(["-c:v", "libopenh264", "-b:v", "8M"])


static func build_gpu_stream_args(src: String, seg_pattern: String, list_csv: String, start_sec: float, target_size: Vector2i, seg_time: int = 8, use_cuda: bool = true) -> PackedStringArray:
	var args := PackedStringArray(["-nostdin", "-v", "error", "-protocol_whitelist", "file"])
	if use_cuda:
		args.append_array(["-hwaccel", "cuda", "-hwaccel_output_format", "cuda"])
	if start_sec > 0.05:
		args.append_array(["-ss", "%.3f" % start_sec])
	args.append_array(["-i", src, "-map", "0:v:0", "-map", "0:a:0?"])
	if use_cuda:
		args.append_array(["-vf", "scale_cuda=%d:%d:format=nv12" % [target_size.x, target_size.y]])
		_append_h264_encoder_args(args, "h264_nvenc", true)
	else:
		args.append_array(["-vf", "scale=%d:%d" % [target_size.x, target_size.y], "-pix_fmt", "yuv420p"])
		_append_h264_encoder_args(args, pick_h264_encoder(), true)
	args.append_array([
		"-g", "60",
		"-force_key_frames", "expr:gte(t,n_forced*%d)" % seg_time,
		"-c:a", "aac", "-b:a", "192k",
		"-f", "segment", "-segment_time", str(seg_time),
		"-segment_format", "mp4",
		"-reset_timestamps", "1",
		"-segment_list", list_csv, "-segment_list_type", "csv",
		"-y", seg_pattern
	])
	return args


static func build_transcode_args(src: String, dst: String, remux: bool, encoder: String, progress_file: String = "") -> PackedStringArray:
	var args := PackedStringArray(["-nostdin", "-v", "error", "-protocol_whitelist", "file"])
	if not progress_file.is_empty():
		args.append_array(["-progress", progress_file, "-nostats"])
	args.append_array(["-i", src, "-map", "0:v:0", "-map", "0:a:0?"])
	if remux:
		args.append_array(["-c:v", "copy", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", "-y", dst])
		return args
	var max_dim := 3072 if encoder == "libopenh264" else 4096
	var scale_filter := "scale=min(%d\\,iw):min(%d\\,ih):force_original_aspect_ratio=decrease,scale=trunc(iw/2)*2:trunc(ih/2)*2" % [max_dim, max_dim]
	args.append_array(["-vf", scale_filter, "-pix_fmt", "yuv420p"])
	_append_h264_encoder_args(args, encoder, false)
	args.append_array(["-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart", "-y", dst])
	return args


static func transcode_sync(path: String, info: MediaProbe) -> String:
	if has_transcode_cache(path):
		return transcode_cache_path(path)
	var ffmpeg := tool("ffmpeg")
	if not FileAccess.file_exists(ffmpeg):
		return ""
	var cache_path := transcode_cache_path(path)
	var part_path := cache_path + ".part.mp4"
	if FileAccess.file_exists(part_path):
		DirAccess.remove_absolute(part_path)
	var encoder := pick_h264_encoder()
	var code := OS.execute(ffmpeg, build_transcode_args(path, part_path, info.remux_only, encoder), [])
	var ok := code == 0 and FileAccess.file_exists(part_path)
	if ok:
		var f := FileAccess.open(part_path, FileAccess.READ)
		ok = f != null and f.get_length() > 1024
		if f:
			f.close()
	var sw_enc := pick_sw_h264_encoder()
	if not ok and (info.remux_only or encoder != sw_enc):
		if FileAccess.file_exists(part_path):
			DirAccess.remove_absolute(part_path)
		code = OS.execute(ffmpeg, build_transcode_args(path, part_path, false, sw_enc), [])
		ok = code == 0 and FileAccess.file_exists(part_path)
		if ok:
			var f2 := FileAccess.open(part_path, FileAccess.READ)
			ok = f2 != null and f2.get_length() > 1024
			if f2:
				f2.close()
	if ok:
		DirAccess.rename_absolute(part_path, cache_path)
		prune_transcode_cache()
		return cache_path
	if FileAccess.file_exists(part_path):
		DirAccess.remove_absolute(part_path)
	return ""


func read_metadata(stream: Dictionary) -> void:
	codec = stream.get("codec_name", "")
	pix_fmt = str(stream.get("pix_fmt", "")).to_lower()
	dimensions = Vector2i(stream.get("width", 0), stream.get("height", 0))
	for data in stream.get("side_data_list", []):
		match data.get("side_data_type", ""):
			"Stereo 3D":
				_read_layout(data.get("type", ""))
				if layout in [Layout.SIDE_BY_SIDE, Layout.TOP_BOTTOM]:
					swap_eyes = bool(data.get("inverted", 0))
			"Spherical Mapping":
				match data.get("projection", ""):
					"equirectangular":
						projection = ProjectionMode.SPHERE
					"tiled equirectangular":
						var left := int(data.get("bound_left", 0))
						var right := int(data.get("bound_right", 0))
						var symmetric := absi(left - right) <= dimensions.x * 0.03
						var half_sphere := absi(left + right - dimensions.x) <= dimensions.x * 0.06
						if dimensions.x > 0 and symmetric and half_sphere:
							projection = ProjectionMode.HALF_SPHERE
	if layout == Layout.UNKNOWN:
		var stream_tags = stream.get("tags", {})
		if stream_tags is Dictionary:
			_read_layout(str(stream_tags.get("stereo_mode", "")))
			if layout == Layout.UNKNOWN:
				_read_layout(str(stream_tags.get("st3d", "")))


func read_format_tags(tags: Dictionary) -> void:
	var lower_tags := {}
	for k in tags.keys():
		lower_tags[str(k).to_lower()] = str(tags[k])
	if layout == Layout.UNKNOWN:
		for key in ["stereo_mode", "st3d", "stereoscopic"]:
			if lower_tags.has(key):
				_read_layout(lower_tags[key])
				if layout != Layout.UNKNOWN:
					break
	if projection == ProjectionMode.UNKNOWN:
		var proj_tag := ""
		for key in ["projection", "projection_type", "spherical_projection"]:
			if lower_tags.has(key):
				proj_tag = lower_tags[key].to_lower()
				break
		if not proj_tag.is_empty():
			if "eac" in proj_tag:
				projection = ProjectionMode.EAC_SPHERE
			elif "180" in proj_tag or "half" in proj_tag or "fisheye" in proj_tag:
				projection = ProjectionMode.HALF_SPHERE
			elif "equirectangular" in proj_tag or "360" in proj_tag or "sphere" in proj_tag:
				projection = ProjectionMode.SPHERE
		elif lower_tags.get("spherical", "").to_lower() in ["true", "1", "yes"]:
			projection = ProjectionMode.SPHERE
	if (projection == ProjectionMode.UNKNOWN or layout == Layout.UNKNOWN) and lower_tags.has("title"):
		read_file_name(lower_tags["title"], false)


func _read_layout(tag: String) -> void:
	var norm := tag.to_lower().replace("_", " ").replace("-", " ").strip_edges()
	match norm:
		"side by side", "left right", "sbs", "hsbs", "fsbs", "lr", "block lr", "side by side lr", "left right 3d":
			layout = Layout.SIDE_BY_SIDE
		"right left", "rl", "block rl", "side by side rl":
			layout = Layout.SIDE_BY_SIDE
			swap_eyes = true
		"top and bottom", "top bottom", "tb", "tab", "ou", "over under", "hou", "fou", "top bottom 3d":
			layout = Layout.TOP_BOTTOM
		"bottom top", "bt":
			layout = Layout.TOP_BOTTOM
			swap_eyes = true
		"2d", "mono":
			layout = Layout.MONO


func read_file_name(name: String, allow_mono: bool = true) -> void:
	var label := name.to_lower()
	var separator := RegEx.create_from_string("[^a-z0-9]+")
	var tokens := " " + separator.sub(label, " ", true) + " "
	if projection == ProjectionMode.UNKNOWN:
		if _matches(tokens, [
			"vr180", "vr 180", "180", "180vr", "180x180", "180sbs", "180tb", "180ou", "180lr",
			"sbs180", "lr180", "tb180", "ou180", "f180", "mkx200", "fisheye180", "fisheye", "rf52",
			"180 3d", "3d 180", "180 lr", "lr 180", "180 sbs", "sbs 180", "180 tb", "tb 180", "180 ou", "ou 180"
		]) or "180度" in label or "半全景" in label:
			projection = ProjectionMode.HALF_SPHERE
		elif _matches(tokens, ["eac", "360eac", "eac360", "360 eac", "eac 360"]):
			projection = ProjectionMode.EAC_SPHERE
		elif _matches(tokens, [
			"vr360", "vr 360", "360", "360vr", "360x180", "360sbs", "360tb", "360ou", "360lr",
			"sbs360", "lr360", "tb360", "ou360", "equirectangular",
			"360 3d", "3d 360", "360 lr", "lr 360", "360 sbs", "sbs 360", "360 tb", "tb 360", "360 ou", "ou 360"
		]) or "360度" in label or "全景" in label:
			projection = ProjectionMode.SPHERE
	if layout == Layout.UNKNOWN:
		if _matches(tokens, [
			"sbs", "hsbs", "fsbs", "half sbs", "full sbs", "lr", "rl", "left right", "right left",
			"side by side", "3dh", "3dlr", "180sbs", "360sbs", "sbs180", "sbs360", "180lr", "360lr", "lr180", "lr360"
		]) or "左右" in label:
			layout = Layout.SIDE_BY_SIDE
			swap_eyes = _matches(tokens, ["rl", "right left"])
		elif _matches(tokens, [
			"tb", "tab", "ou", "hou", "fou", "half ou", "full ou", "half tb", "full tb", "bt",
			"top bottom", "topbottom", "over under", "overunder", "3dv",
			"180tb", "360tb", "180ou", "360ou", "tb180", "tb360", "ou180", "ou360"
		]) or "上下" in label:
			layout = Layout.TOP_BOTTOM
			swap_eyes = _matches(tokens, ["bt", "bottom top"])
		elif allow_mono and _matches(tokens, ["mono", "2d"]):
			layout = Layout.MONO


func _matches(tokens: String, labels: Array) -> bool:
	for label in labels:
		if " " + label + " " in tokens:
			return true
	return false


func _analyze_visual_and_geometry(path: String) -> void:
	const PROBE_W := 160
	const PROBE_H := 90
	var need_mono_360_check := (
		projection == ProjectionMode.UNKNOWN
		and dimensions.x >= 2048
		and dimensions.y > 0
		and absf(float(dimensions.x) / float(dimensions.y) - 2.0) <= 0.04
	)
	var lum := PackedFloat32Array()
	if layout == Layout.UNKNOWN or need_mono_360_check:
		lum = _extract_probe_luminance(path, PROBE_W, PROBE_H)

	if layout == Layout.UNKNOWN:
		if not lum.is_empty() and _frame_stddev(lum) >= 0.035:
			var sbs := _compare_halves_sbs(lum, PROBE_W, PROBE_H)
			var tb := _compare_halves_tb(lum, PROBE_W, PROBE_H)
			var sbs_corr: float = sbs.x
			var sbs_mad: float = sbs.y
			var sbs_mirror: float = sbs.z
			var tb_corr: float = tb.x
			var tb_mad: float = tb.y
			var tb_mirror: float = tb.z
			var sbs_score := sbs_corr - sbs_mad * 1.2
			var tb_score := tb_corr - tb_mad * 1.2
			var sbs_valid := sbs_corr >= 0.72 and sbs_mad <= 0.16 and (sbs_corr - sbs_mirror >= 0.08 or sbs_corr >= 0.90)
			var tb_valid := tb_corr >= 0.72 and tb_mad <= 0.16 and (tb_corr - tb_mirror >= 0.08 or tb_corr >= 0.90)
			if sbs_valid and (not tb_valid or sbs_score >= tb_score + 0.08):
				layout = Layout.SIDE_BY_SIDE
			elif tb_valid and (not sbs_valid or tb_score >= sbs_score + 0.08):
				layout = Layout.TOP_BOTTOM
			else:
				layout = Layout.MONO
		else:
			layout = Layout.MONO

	if projection == ProjectionMode.UNKNOWN:
		if dimensions.x > 0 and dimensions.y > 0:
			var aspect := float(dimensions.x) / float(dimensions.y)
			if layout == Layout.SIDE_BY_SIDE:
				if aspect >= 1.85 and aspect <= 2.15:
					projection = ProjectionMode.HALF_SPHERE
				elif aspect >= 3.60 and aspect <= 4.40:
					projection = ProjectionMode.SPHERE
				else:
					projection = ProjectionMode.PLANE
			elif layout == Layout.TOP_BOTTOM:
				if aspect >= 0.90 and aspect <= 1.12:
					projection = ProjectionMode.SPHERE
				elif aspect >= 0.44 and aspect <= 0.56:
					projection = ProjectionMode.HALF_SPHERE
				else:
					projection = ProjectionMode.PLANE
			elif need_mono_360_check and not lum.is_empty() and _has_equirectangular_seam(lum, PROBE_W, PROBE_H):
				projection = ProjectionMode.SPHERE
			else:
				projection = ProjectionMode.PLANE
		else:
			projection = ProjectionMode.PLANE


func _extract_probe_luminance(path: String, width: int, height: int) -> PackedFloat32Array:
	var ffmpeg := tool("ffmpeg")
	if not FileAccess.file_exists(ffmpeg):
		return PackedFloat32Array()
	var tmp_dir := ProjectSettings.globalize_path("user://probe_tmp")
	DirAccess.make_dir_recursive_absolute(tmp_dir)
	var seek_sec := minf(duration * 0.15, 12.0) if duration >= 4.0 else -1.0
	var lum := _decode_frame_luminance(ffmpeg, path, width, height, seek_sec, tmp_dir)
	if seek_sec > 0.0 and (lum.is_empty() or _frame_stddev(lum) < 0.035):
		lum = _decode_frame_luminance(ffmpeg, path, width, height, -1.0, tmp_dir)
	return lum


func _decode_frame_luminance(ffmpeg: String, path: String, width: int, height: int, seek_sec: float, tmp_dir: String) -> PackedFloat32Array:
	var tmp_png := tmp_dir.path_join("vr_detect_%d.png" % Time.get_ticks_usec())
	var args := PackedStringArray(["-nostdin", "-v", "error", "-protocol_whitelist", "file"])
	if seek_sec > 0.0:
		args.append("-ss")
		args.append("%.2f" % seek_sec)
	args.append_array([
		"-threads", "1", "-i", path, "-map", "0:V:0", "-frames:v", "1",
		"-vf", "scale=%d:%d:flags=area" % [width, height], "-y", tmp_png
	])
	var code := OS.execute(ffmpeg, args, [])
	var lum := PackedFloat32Array()
	if code == 0 and FileAccess.file_exists(tmp_png):
		var img := Image.load_from_file(tmp_png)
		if img and not img.is_empty() and img.get_width() == width and img.get_height() == height:
			lum.resize(width * height)
			for y in height:
				var row_offset := y * width
				for x in width:
					var c := img.get_pixel(x, y)
					lum[row_offset + x] = 0.299 * c.r + 0.587 * c.g + 0.114 * c.b
	if FileAccess.file_exists(tmp_png):
		DirAccess.remove_absolute(tmp_png)
	return lum


func _frame_stddev(lum: PackedFloat32Array) -> float:
	if lum.is_empty():
		return 0.0
	var n := float(lum.size())
	var sum := 0.0
	var sum_sq := 0.0
	for v in lum:
		sum += v
		sum_sq += v * v
	var mean := sum / n
	return sqrt(maxf(0.0, sum_sq / n - mean * mean))


func _pair_metrics(a: PackedFloat32Array, b: PackedFloat32Array) -> Vector2:
	var count := a.size()
	if count < 16 or b.size() != count:
		return Vector2(0.0, 1.0)
	var n := float(count)
	var sum_a := 0.0
	var sum_b := 0.0
	var mad := 0.0
	for i in count:
		var va := a[i]
		var vb := b[i]
		sum_a += va
		sum_b += vb
		mad += absf(va - vb)
	var mean_a := sum_a / n
	var mean_b := sum_b / n
	var cov := 0.0
	var var_a := 0.0
	var var_b := 0.0
	for i in count:
		var da := a[i] - mean_a
		var db := b[i] - mean_b
		cov += da * db
		var_a += da * da
		var_b += db * db
	var denom := sqrt(var_a * var_b)
	var corr := (cov / denom) if denom > 1e-6 else 0.0
	return Vector2(corr, mad / n)


func _compare_halves_sbs(lum: PackedFloat32Array, width: int, height: int) -> Vector3:
	@warning_ignore("integer_division")
	var hw := width / 2
	var best_corr := -1.0
	var best_mad := 1.0
	var best_score := -10.0
	for dx: int in [-4, -2, 0, 2, 4]:
		var a := PackedFloat32Array()
		var b := PackedFloat32Array()
		for y in range(6, height - 6, 2):
			var row := y * width
			for x in range(6, hw - 6, 2):
				var rx: int = hw + x + dx
				if rx >= hw and rx < width:
					a.append(lum[row + x])
					b.append(lum[row + rx])
		var m := _pair_metrics(a, b)
		var score := m.x - m.y * 1.2
		if score > best_score:
			best_score = score
			best_corr = m.x
			best_mad = m.y
	var ma := PackedFloat32Array()
	var mb := PackedFloat32Array()
	for y in range(6, height - 6, 2):
		var row := y * width
		for x in range(6, hw - 6, 2):
			ma.append(lum[row + x])
			mb.append(lum[row + (width - 1 - x)])
	var mirror := _pair_metrics(ma, mb)
	return Vector3(best_corr, best_mad, mirror.x)


func _compare_halves_tb(lum: PackedFloat32Array, width: int, height: int) -> Vector3:
	@warning_ignore("integer_division")
	var hh := height / 2
	var best_corr := -1.0
	var best_mad := 1.0
	var best_score := -10.0
	for dx: int in [-4, -2, 0, 2, 4]:
		var a := PackedFloat32Array()
		var b := PackedFloat32Array()
		for y in range(4, hh - 4, 2):
			var row_a := y * width
			var row_b := (hh + y) * width
			for x in range(8, width - 8, 2):
				var bx: int = x + dx
				if bx >= 0 and bx < width:
					a.append(lum[row_a + x])
					b.append(lum[row_b + bx])
		var m := _pair_metrics(a, b)
		var score := m.x - m.y * 1.2
		if score > best_score:
			best_score = score
			best_corr = m.x
			best_mad = m.y
	var ma := PackedFloat32Array()
	var mb := PackedFloat32Array()
	for y in range(4, hh - 4, 2):
		var row_a := y * width
		var row_b := (height - 1 - y) * width
		for x in range(8, width - 8, 2):
			ma.append(lum[row_a + x])
			mb.append(lum[row_b + x])
	var mirror := _pair_metrics(ma, mb)
	return Vector3(best_corr, best_mad, mirror.x)


func _has_equirectangular_seam(lum: PackedFloat32Array, width: int, height: int) -> bool:
	var left_edge := PackedFloat32Array()
	var right_edge := PackedFloat32Array()
	for y in range(6, height - 6):
		var row := y * width
		left_edge.append((lum[row] + lum[row + 1]) * 0.5)
		right_edge.append((lum[row + width - 2] + lum[row + width - 1]) * 0.5)
	if _frame_stddev(left_edge) < 0.03:
		return false
	var m := _pair_metrics(left_edge, right_edge)
	return m.x >= 0.78 and m.y <= 0.12
