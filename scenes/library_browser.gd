extends Window

signal file_chosen(path: String, resume: bool)
signal folder_dialog_requested
signal desktop_mode_requested
signal recenter_requested
signal quit_requested
signal pc_privacy_toggled(enabled: bool)

const COLUMNS := 4
const TILE_SIZE := Vector2(206, 118)
const SCROLL_STEP := 126.0
const THUMBNAILS := "user://thumbnails"
const PROBE_TEMP := "user://probe_tmp"
const DOUBLE_CLICK_MS := 500

var video_node: VideoNode
var _directory := ""
var _active_root := ""
var _roots_view := false
var _entries: PackedStringArray
var _folders: PackedStringArray
var _videos: PackedStringArray
var _folder_count := 0
var _folder_mode := false
var _selected_video := ""
var _selected_button: Button
var _last_click_video := ""
var _last_click_msec := 0
var _last_play_msec := 0
var _drives: PackedStringArray

var _card_style_normal: StyleBoxFlat
var _card_style_selected: StyleBoxFlat
var _card_style_recent: StyleBoxFlat
var _recent_pill_style: StyleBoxFlat
var _recent_progress_bg: StyleBoxFlat
var _recent_progress_fill: StyleBoxFlat
var _chip_style_active: StyleBoxFlat
var _privacy_style_active: StyleBoxFlat
var _privacy_style_hover: StyleBoxFlat

var _probe_cache: Dictionary = {}
var _probe_queue: Array[Dictionary] = []
var _probe_pid := -1
var _probe_job: Dictionary
var _probe_started := 0
var _probe_seq := 0

var _thumb_queue: Array[Dictionary] = []
var _thumb_pid := -1
var _thumb_job: Dictionary
var _thumb_started := 0

var _transcode_pid := -1
var _transcode_job: Dictionary
var _transcode_poll_msec := 0


func _ready() -> void:
	set_process(false)
	close_requested.connect(func(): quit_requested.emit())
	visibility_changed.connect(_on_visibility_changed)
	%Films.pressed.connect(_set_folder_mode.bind(false))
	%Folders.pressed.connect(_set_folder_mode.bind(true))
	%VirtualDesktop.pressed.connect(func(): desktop_mode_requested.emit())
	%Parent.pressed.connect(_go_up)
	%Drive.item_selected.connect(_select_drive)
	%ImportCurrentDir.pressed.connect(_import_current_browse_dir)
	%AllRoots.pressed.connect(_show_roots_view)
	%LibraryUp.pressed.connect(_library_go_up)
	%RecenterView.pressed.connect(func(): recenter_requested.emit())
	%PrivacyToggle.toggled.connect(_on_privacy_toggled)
	%ImportFolder.pressed.connect(_request_folder_dialog)
	%EmptyImportBtn.pressed.connect(_request_folder_dialog)
	%TranscodeCancel.pressed.connect(_cancel_transcode)
	%QuitApp.pressed.connect(func(): quit_requested.emit())

	_card_style_normal = StyleBoxFlat.new()
	_card_style_normal.content_margin_left = 8
	_card_style_normal.content_margin_right = 8
	_card_style_normal.bg_color = Color(0.091, 0.153, 0.225, 1)
	_card_style_normal.set_corner_radius_all(6)

	_card_style_selected = StyleBoxFlat.new()
	_card_style_selected.content_margin_left = 8
	_card_style_selected.content_margin_right = 8
	_card_style_selected.bg_color = Color(0.118, 0.245, 0.34, 1)
	_card_style_selected.set_border_width_all(2)
	_card_style_selected.border_color = Color(0.42, 0.88, 0.96, 1)
	_card_style_selected.set_corner_radius_all(6)

	_card_style_recent = StyleBoxFlat.new()
	_card_style_recent.content_margin_left = 8
	_card_style_recent.content_margin_right = 8
	_card_style_recent.bg_color = Color(0.085, 0.185, 0.255, 1)
	_card_style_recent.set_border_width_all(1)
	_card_style_recent.border_color = Color(0.36, 0.82, 0.9, 0.9)
	_card_style_recent.set_corner_radius_all(6)

	_recent_pill_style = StyleBoxFlat.new()
	_recent_pill_style.content_margin_left = 6
	_recent_pill_style.content_margin_right = 6
	_recent_pill_style.content_margin_top = 1
	_recent_pill_style.content_margin_bottom = 1
	_recent_pill_style.bg_color = Color(0.06, 0.42, 0.54, 0.92)
	_recent_pill_style.set_corner_radius_all(4)

	_recent_progress_bg = StyleBoxFlat.new()
	_recent_progress_bg.bg_color = Color(0.14, 0.22, 0.31, 0.9)
	_recent_progress_bg.set_corner_radius_all(2)

	_recent_progress_fill = StyleBoxFlat.new()
	_recent_progress_fill.bg_color = Color(0.36, 0.85, 0.92, 1)
	_recent_progress_fill.set_corner_radius_all(2)

	_chip_style_active = StyleBoxFlat.new()
	_chip_style_active.content_margin_left = 10
	_chip_style_active.content_margin_right = 10
	_chip_style_active.bg_color = Color(0.14, 0.34, 0.45, 1)
	_chip_style_active.set_border_width_all(1)
	_chip_style_active.border_color = Color(0.42, 0.88, 0.96, 1)
	_chip_style_active.set_corner_radius_all(6)

	_privacy_style_active = StyleBoxFlat.new()
	_privacy_style_active.content_margin_left = 12
	_privacy_style_active.content_margin_right = 12
	_privacy_style_active.bg_color = Color(0.13, 0.36, 0.31, 1)
	_privacy_style_active.set_border_width_all(1)
	_privacy_style_active.border_color = Color(0.38, 0.92, 0.72, 1)
	_privacy_style_active.set_corner_radius_all(6)

	_privacy_style_hover = StyleBoxFlat.new()
	_privacy_style_hover.content_margin_left = 12
	_privacy_style_hover.content_margin_right = 12
	_privacy_style_hover.bg_color = Color(0.17, 0.44, 0.38, 1)
	_privacy_style_hover.set_border_width_all(1)
	_privacy_style_hover.border_color = Color(0.56, 0.98, 0.82, 1)
	_privacy_style_hover.set_corner_radius_all(6)

	for i in DirAccess.get_drive_count():
		var drive := DirAccess.get_drive_name(i)
		_drives.append(drive)
		%Drive.add_item(drive)
	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(THUMBNAILS))
	DirAccess.make_dir_recursive_absolute(ProjectSettings.globalize_path(PROBE_TEMP))


func show_library() -> void:
	video_node.checkpoint()
	%AlertBar.hide()
	set_pc_privacy_state(video_node.get_pc_privacy_mode())
	_folder_mode = false
	%Films.set_pressed_no_signal(true)
	_sync_mode_bars()
	var roots := video_node.get_imported_folders()
	if roots.size() > 1:
		_show_roots_view()
	elif roots.size() == 1:
		_roots_view = false
		_active_root = roots[0]
		_open_directory(video_node.get_library_folder())
	else:
		_roots_view = true
		_active_root = ""
		_folders.clear()
		_videos.clear()
		_rebuild_entries()
	_refresh_folder_chips()
	popup_centered(Vector2i(984, 540))


func reopen_current() -> void:
	%AlertBar.hide()
	set_pc_privacy_state(video_node.get_pc_privacy_mode())
	_sync_mode_bars()
	_refresh_folder_chips()
	if _folder_mode or not _roots_view:
		if not _directory.is_empty() and DirAccess.dir_exists_absolute(_directory):
			_open_directory(_directory)
		else:
			_rebuild_entries()
	else:
		_rebuild_entries()
	popup_centered(Vector2i(984, 540))


func import_folder(path: String) -> void:
	%AlertBar.hide()
	video_node.add_imported_folder(path)
	_folder_mode = false
	%Films.set_pressed_no_signal(true)
	_roots_view = false
	_active_root = video_node._normalize_folder(path)
	_selected_video = ""
	_sync_mode_bars()
	_open_directory(_active_root)
	_refresh_folder_chips()
	popup_centered(Vector2i(984, 540))


func _import_current_browse_dir() -> void:
	if not _directory.is_empty():
		import_folder(_directory)


func _show_roots_view() -> void:
	%AlertBar.hide()
	_folder_mode = false
	%Films.set_pressed_no_signal(true)
	_roots_view = true
	_active_root = ""
	_selected_video = ""
	_sync_mode_bars()
	_refresh_folder_chips()
	_rebuild_entries()


func _open_root_folder(root_path: String) -> void:
	%AlertBar.hide()
	_folder_mode = false
	%Films.set_pressed_no_signal(true)
	_roots_view = false
	_active_root = video_node._normalize_folder(root_path)
	_selected_video = ""
	_sync_mode_bars()
	_open_directory(_active_root)
	_refresh_folder_chips()


func _library_go_up() -> void:
	if _roots_view:
		return
	var norm_dir := video_node._normalize_folder(_directory)
	if not _active_root.is_empty() and norm_dir.to_lower() == _active_root.to_lower():
		_show_roots_view()
		return
	var parent := _parent_directory()
	if parent == _directory:
		_show_roots_view()
	else:
		_open_directory(parent)


func _sync_mode_bars() -> void:
	%Navigation.visible = _folder_mode
	%LibraryBar.visible = not _folder_mode
	%Path.visible = not _folder_mode


func _refresh_folder_chips() -> void:
	for child in %FolderChips.get_children():
		%FolderChips.remove_child(child)
		child.queue_free()
	var roots := video_node.get_imported_folders()
	%AllRoots.visible = not roots.is_empty()
	%LibraryUp.visible = not _roots_view and not roots.is_empty()
	var shown := mini(roots.size(), 4)
	for i in shown:
		var root_path := roots[i]
		var chip := Button.new()
		chip.custom_minimum_size = Vector2(0, 34)
		var label := root_path.get_file()
		if label.is_empty():
			label = root_path
		chip.text = label
		chip.tooltip_text = root_path
		var is_active := not _roots_view and (
			root_path.to_lower() == _active_root.to_lower()
			or _directory.to_lower().begins_with(root_path.to_lower())
		)
		if is_active:
			chip.add_theme_stylebox_override("normal", _chip_style_active)
		chip.pressed.connect(_open_root_folder.bind(root_path))
		%FolderChips.add_child(chip)
	if roots.size() > 4:
		var more := Label.new()
		more.text = "+%d" % (roots.size() - 4)
		more.theme_type_variation = &"Label"
		%FolderChips.add_child(more)

	if _roots_view:
		%CurrentPathLabel.text = "已导入 %d 个文件夹" % roots.size()
	else:
		%CurrentPathLabel.text = _directory
		%CurrentPathLabel.tooltip_text = _directory


func _open_directory(path: String) -> void:
	var dir := DirAccess.open(path)
	if dir == null:
		%Status.text = "无法打开此目录"
		return
	_roots_view = false
	_directory = video_node._normalize_folder(dir.get_current_dir())
	if not _folder_mode:
		video_node.remember_library_folder(_directory)
		if _active_root.is_empty():
			for root_path in video_node.get_imported_folders():
				if _directory.to_lower().begins_with(root_path.to_lower()):
					_active_root = root_path
					break
	%Path.text = _directory.get_file() if not _directory.get_file().is_empty() else _directory
	%Path.tooltip_text = _directory
	%BrowsePath.text = _directory
	%BrowsePath.tooltip_text = _directory
	%Parent.disabled = _parent_directory() == _directory
	var drive := dir.get_current_drive()
	if drive >= 0 and drive < _drives.size():
		%Drive.select(drive)
	_folders = dir.get_directories()
	_videos.clear()
	for file in dir.get_files():
		if file.get_extension().to_lower() in VideoNode.VIDEO_FILE_EXTS:
			_videos.append(file)
	_selected_video = ""
	_last_click_video = ""
	_last_click_msec = 0
	%AlertBar.hide()
	_refresh_folder_chips()
	_rebuild_entries()


func _set_folder_mode(enabled: bool) -> void:
	if _folder_mode == enabled:
		return
	_folder_mode = enabled
	_sync_mode_bars()
	if enabled:
		if _directory.is_empty() or not DirAccess.dir_exists_absolute(_directory):
			_open_directory(video_node.get_library_folder())
		else:
			_open_directory(_directory)
	else:
		var roots := video_node.get_imported_folders()
		if roots.is_empty():
			_show_roots_view()
		elif not _directory.is_empty() and DirAccess.dir_exists_absolute(_directory):
			_roots_view = false
			_open_directory(_directory)
		else:
			_show_roots_view()


func _rebuild_entries() -> void:
	if not _folder_mode and _roots_view:
		_entries = video_node.get_imported_folders()
		_folder_count = _entries.size()
		%ShelfTitle.text = "已导入文件夹"
		%Path.text = ""
	else:
		_entries = _folders.duplicate()
		_folder_count = _entries.size()
		_entries.append_array(_videos)
		%ShelfTitle.text = "当前目录" if _folder_mode else "文件夹与影片"
	_populate_grid()


func _parent_directory() -> String:
	var parent := _directory.get_base_dir()
	return video_node._normalize_folder(parent) if DirAccess.dir_exists_absolute(parent) else _directory


func _go_up() -> void:
	_open_directory(_parent_directory())


func _select_drive(index: int) -> void:
	_open_directory(_drives[index])


func _populate_grid() -> void:
	_cancel_background_jobs()
	_selected_button = null
	for child in %Items.get_children():
		%Items.remove_child(child)
		child.queue_free()
	%Scroll.scroll_vertical = 0

	var recent_path := ""
	if not _folder_mode:
		var last := video_node.get_last_video()
		if not last.is_empty():
			recent_path = last

	var card_count := 0
	if not recent_path.is_empty():
		_add_video_card(recent_path, recent_path.get_file(), true)
		card_count += 1

	for i in _entries.size():
		var is_folder := i < _folder_count
		if is_folder:
			var full_path := _entries[i] if (_roots_view and not _folder_mode) else _directory.path_join(_entries[i])
			var display_name := _entries[i].get_file() if (_roots_view and not _folder_mode) else _entries[i]
			if display_name.is_empty():
				display_name = _entries[i]
			_add_folder_card(full_path, display_name, _roots_view and not _folder_mode)
			card_count += 1
		else:
			var full_path := _directory.path_join(_entries[i])
			if not recent_path.is_empty() and full_path.to_lower() == recent_path.to_lower():
				continue
			_add_video_card(full_path, _entries[i], false)
			card_count += 1

	if card_count == 0:
		%Scroll.hide()
		%EmptyState.show()
		if not _folder_mode and _roots_view:
			%EmptyMessage.text = "还没有导入任何影片文件夹，点击下方按钮选择本地视频目录"
			%EmptyImportBtn.visible = true
		else:
			%EmptyMessage.text = "此文件夹内没有子文件夹或视频文件"
			%EmptyImportBtn.visible = false
	else:
		%EmptyState.hide()
		%Scroll.show()
		# Keep the same 4-column widths when total cards < COLUMNS.
		if card_count < COLUMNS:
			for _j in (COLUMNS - card_count):
				var spacer := Control.new()
				spacer.custom_minimum_size.x = TILE_SIZE.x
				spacer.size_flags_horizontal = Control.SIZE_EXPAND_FILL
				spacer.mouse_filter = Control.MOUSE_FILTER_IGNORE
				%Items.add_child(spacer)

	if not _folder_mode and _roots_view:
		%Status.text = "%d 个已导入文件夹" % _folder_count
		if not recent_path.is_empty():
			%Status.text += " · 含最近观看"
	else:
		%Status.text = "%d 个文件夹 · %d 个视频" % [_folder_count, _videos.size()]
	if card_count > COLUMNS * 3:
		%Status.text += " · 滚轮翻看全部"
	set_process(visible and (not _probe_queue.is_empty() or not _thumb_queue.is_empty()))


func _format_time(seconds: float) -> String:
	var time := maxi(0, int(seconds))
	@warning_ignore("integer_division")
	var minutes := time / 60
	if minutes < 60:
		return "%d:%02d" % [minutes, time % 60]
	@warning_ignore("integer_division")
	return "%d:%02d:%02d" % [minutes / 60, minutes % 60, time % 60]


func _count_folder_contents(path: String) -> String:
	var dir := DirAccess.open(path)
	if dir == null:
		return "无法访问"
	var sub_count := dir.get_directories().size()
	var vid_count := 0
	for file in dir.get_files():
		if file.get_extension().to_lower() in VideoNode.VIDEO_FILE_EXTS:
			vid_count += 1
	if sub_count > 0 and vid_count > 0:
		return "%d 文件夹 · %d 视频" % [sub_count, vid_count]
	if sub_count > 0:
		return "%d 个子文件夹" % sub_count
	if vid_count > 0:
		return "%d 个视频" % vid_count
	return "空文件夹"


func _add_folder_card(path: String, label: String, removable_root: bool) -> void:
	var button := Button.new()
	button.custom_minimum_size = TILE_SIZE
	button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	button.tooltip_text = path if removable_root else label
	button.add_theme_stylebox_override("normal", _card_style_normal)
	%Items.add_child(button)

	var box := VBoxContainer.new()
	box.mouse_filter = Control.MOUSE_FILTER_IGNORE
	box.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	box.offset_left = 12
	box.offset_right = -12
	box.offset_top = 8
	box.offset_bottom = -8
	box.alignment = BoxContainer.ALIGNMENT_CENTER
	box.add_theme_constant_override("separation", 4)
	button.add_child(box)

	var top_row := HBoxContainer.new()
	top_row.mouse_filter = Control.MOUSE_FILTER_IGNORE
	box.add_child(top_row)

	var tag := Label.new()
	tag.text = "📁 文件夹"
	tag.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	tag.add_theme_color_override("font_color", Color(0.55, 0.87, 0.96, 1))
	tag.add_theme_font_size_override("font_size", 13)
	tag.mouse_filter = Control.MOUSE_FILTER_IGNORE
	top_row.add_child(tag)

	var folder_name := Label.new()
	folder_name.text = label
	folder_name.add_theme_font_size_override("font_size", 17)
	folder_name.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	folder_name.mouse_filter = Control.MOUSE_FILTER_IGNORE
	box.add_child(folder_name)

	var summary := Label.new()
	summary.text = _count_folder_contents(path)
	summary.add_theme_color_override("font_color", Color(0.64, 0.77, 0.86, 1))
	summary.add_theme_font_size_override("font_size", 12)
	summary.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	summary.mouse_filter = Control.MOUSE_FILTER_IGNORE
	box.add_child(summary)

	if removable_root:
		var remove_btn := Button.new()
		remove_btn.text = "×"
		remove_btn.tooltip_text = "从片库移除（不删除磁盘文件）"
		remove_btn.custom_minimum_size = Vector2(24, 24)
		remove_btn.set_anchors_and_offsets_preset(Control.PRESET_TOP_RIGHT)
		remove_btn.offset_left = -30
		remove_btn.offset_top = 6
		remove_btn.offset_right = -6
		remove_btn.offset_bottom = 30
		remove_btn.pressed.connect(_remove_root_folder.bind(path))
		button.add_child(remove_btn)

	button.pressed.connect(_on_folder_card_pressed.bind(path))


func _add_video_card(path: String, label: String, is_recent: bool = false) -> void:
	var button := Button.new()
	button.custom_minimum_size = TILE_SIZE
	button.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	button.tooltip_text = ("最近观看: " + path) if is_recent else label
	var base_style := _card_style_recent if is_recent else _card_style_normal
	if path == _selected_video:
		base_style = _card_style_selected
		_selected_button = button
	button.add_theme_stylebox_override("normal", base_style)
	%Items.add_child(button)

	button.set_meta("video_path", path)
	button.set_meta("is_recent", is_recent)
	button.pressed.connect(_on_video_card_pressed.bind(path, button))
	button.gui_input.connect(_on_video_card_gui_input.bind(path, button))

	var contents := VBoxContainer.new()
	contents.mouse_filter = Control.MOUSE_FILTER_IGNORE
	button.add_child(contents)
	contents.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	contents.offset_left = 6
	contents.offset_right = -6
	contents.offset_top = 6
	contents.offset_bottom = -4

	var thumbnail := TextureRect.new()
	thumbnail.custom_minimum_size = Vector2(0, 76)
	thumbnail.size_flags_vertical = Control.SIZE_EXPAND_FILL
	thumbnail.expand_mode = TextureRect.EXPAND_IGNORE_SIZE
	thumbnail.stretch_mode = TextureRect.STRETCH_KEEP_ASPECT_COVERED
	thumbnail.mouse_filter = Control.MOUSE_FILTER_IGNORE
	contents.add_child(thumbnail)

	var kind := Label.new()
	kind.text = path.get_extension().to_upper()
	kind.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	kind.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	kind.mouse_filter = Control.MOUSE_FILTER_IGNORE
	kind.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	thumbnail.add_child(kind)

	if is_recent:
		var recent_pill := PanelContainer.new()
		recent_pill.mouse_filter = Control.MOUSE_FILTER_IGNORE
		recent_pill.add_theme_stylebox_override("panel", _recent_pill_style)
		recent_pill.set_anchors_and_offsets_preset(Control.PRESET_TOP_LEFT)
		recent_pill.offset_left = 4
		recent_pill.offset_top = 4
		thumbnail.add_child(recent_pill)

		var recent_lbl := Label.new()
		recent_lbl.text = "最近观看"
		recent_lbl.add_theme_color_override("font_color", Color(0.88, 0.99, 1, 1))
		recent_lbl.add_theme_font_size_override("font_size", 11)
		recent_lbl.mouse_filter = Control.MOUSE_FILTER_IGNORE
		recent_pill.add_child(recent_lbl)

		var dur := video_node.get_last_duration()
		var pos := video_node.get_last_position()
		if dur > 0.0:
			var time_bg := ColorRect.new()
			time_bg.color = Color(0.03, 0.07, 0.12, 0.78)
			time_bg.mouse_filter = Control.MOUSE_FILTER_IGNORE
			time_bg.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_RIGHT)
			time_bg.offset_left = -64
			time_bg.offset_top = -22
			time_bg.offset_right = -4
			time_bg.offset_bottom = -6
			thumbnail.add_child(time_bg)

			var time_lbl := Label.new()
			time_lbl.text = _format_time(pos)
			time_lbl.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
			time_lbl.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
			time_lbl.add_theme_color_override("font_color", Color(0.85, 0.96, 1, 1))
			time_lbl.add_theme_font_size_override("font_size", 11)
			time_lbl.mouse_filter = Control.MOUSE_FILTER_IGNORE
			time_lbl.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
			time_bg.add_child(time_lbl)

			var bar := ProgressBar.new()
			bar.min_value = 0.0
			bar.max_value = 1.0
			bar.value = clampf(pos / dur, 0.0, 1.0)
			bar.show_percentage = false
			bar.mouse_filter = Control.MOUSE_FILTER_IGNORE
			bar.add_theme_stylebox_override("background", _recent_progress_bg)
			bar.add_theme_stylebox_override("fill", _recent_progress_fill)
			bar.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_WIDE)
			bar.offset_top = -4
			thumbnail.add_child(bar)

	var unsupported_banner := ColorRect.new()
	unsupported_banner.name = "UnsupportedBanner"
	unsupported_banner.visible = false
	unsupported_banner.color = Color(0.58, 0.09, 0.12, 0.9)
	unsupported_banner.mouse_filter = Control.MOUSE_FILTER_IGNORE
	unsupported_banner.set_anchors_and_offsets_preset(Control.PRESET_BOTTOM_WIDE)
	unsupported_banner.offset_top = -22
	thumbnail.add_child(unsupported_banner)

	var unsupported_label := Label.new()
	unsupported_label.name = "UnsupportedText"
	unsupported_label.horizontal_alignment = HORIZONTAL_ALIGNMENT_CENTER
	unsupported_label.vertical_alignment = VERTICAL_ALIGNMENT_CENTER
	unsupported_label.add_theme_color_override("font_color", Color(1, 0.9, 0.9, 1))
	unsupported_label.add_theme_font_size_override("font_size", 11)
	unsupported_label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	unsupported_label.set_anchors_and_offsets_preset(Control.PRESET_FULL_RECT)
	unsupported_banner.add_child(unsupported_label)

	var footer := HBoxContainer.new()
	footer.mouse_filter = Control.MOUSE_FILTER_IGNORE
	contents.add_child(footer)
	var title := Label.new()
	title.text = label.get_basename()
	title.size_flags_horizontal = Control.SIZE_EXPAND_FILL
	title.text_overrun_behavior = TextServer.OVERRUN_TRIM_ELLIPSIS
	title.add_theme_font_size_override("font_size", 13)
	title.mouse_filter = Control.MOUSE_FILTER_IGNORE
	footer.add_child(title)
	var format := MediaProbe.new()
	format.read_file_name(label)
	if format.projection in [MediaProbe.ProjectionMode.HALF_SPHERE, MediaProbe.ProjectionMode.SPHERE, MediaProbe.ProjectionMode.EAC_SPHERE]:
		var badge := Label.new()
		badge.text = "180°" if format.projection == MediaProbe.ProjectionMode.HALF_SPHERE else "360°"
		badge.add_theme_color_override("font_color", Color(0.61, 0.88, 0.94))
		badge.add_theme_font_size_override("font_size", 12)
		badge.mouse_filter = Control.MOUSE_FILTER_IGNORE
		footer.add_child(badge)

	button.set_meta("thumbnail", thumbnail)
	button.set_meta("unsupported_banner", unsupported_banner)
	button.set_meta("unsupported_label", unsupported_label)

	var key := _thumbnail_key(path)
	var cached := _thumbnail_path(key)
	if not _apply_thumbnail(cached, thumbnail, kind):
		_thumb_queue.append({"video": path, "cache": cached, "image": thumbnail, "label": kind, "size": "224:126", "card": button})

	if _probe_cache.has(key):
		var cached_probe: Dictionary = _probe_cache[key]
		if not bool(cached_probe.get("supported", true)):
			_apply_unsupported_badge(button, str(cached_probe.get("reason", "编码不支持")))
		elif bool(cached_probe.get("needs_transcode", false)):
			var tc_reason := str(cached_probe.get("transcode_reason", ""))
			button.tooltip_text = "%s\n播放时自动兼容转换 (%s)" % [button.tooltip_text.split("\n")[0], tc_reason]
		elif bool(cached_probe.get("needs_gpu_stream", false)):
			button.tooltip_text = "%s\n8K/高规格 · 播放时自动 RTX GPU 实时流畅解码" % button.tooltip_text.split("\n")[0]
	else:
		_probe_queue.append({"video": path, "key": key, "card": button})


func _apply_unsupported_badge(card: Button, reason: String) -> void:
	if not is_instance_valid(card):
		return
	var banner := card.get_meta("unsupported_banner", null) as ColorRect
	var lbl := card.get_meta("unsupported_label", null) as Label
	var thumb := card.get_meta("thumbnail", null) as TextureRect
	if banner and lbl:
		lbl.text = "解码不支持" if reason.is_empty() else "解码不支持 (%s)" % reason
		banner.visible = true
	if thumb:
		thumb.modulate = Color(0.7, 0.55, 0.55, 0.85)
	card.tooltip_text = "%s\n解码不支持: %s" % [card.tooltip_text.split("\n")[0], reason]


func _on_folder_card_pressed(path: String) -> void:
	_open_directory(path)


func _remove_root_folder(path: String) -> void:
	video_node.remove_imported_folder(path)
	_refresh_folder_chips()
	_rebuild_entries()


func _select_video_card(path: String, card: Button) -> void:
	if is_instance_valid(_selected_button):
		var prev_recent := bool(_selected_button.get_meta("is_recent", false))
		_selected_button.add_theme_stylebox_override("normal", _card_style_recent if prev_recent else _card_style_normal)
	_selected_video = path
	_selected_button = card
	if is_instance_valid(card):
		card.add_theme_stylebox_override("normal", _card_style_selected)
	%AlertBar.hide()


func _on_video_card_pressed(path: String, card: Button) -> void:
	var now := Time.get_ticks_msec()
	var is_double := _last_click_video == path and (now - _last_click_msec) <= DOUBLE_CLICK_MS
	_select_video_card(path, card)
	if is_double:
		_last_click_msec = 0
		_last_click_video = ""
		_try_play_video(path, bool(card.get_meta("is_recent", false)))
	else:
		_last_click_video = path
		_last_click_msec = now


func _on_video_card_gui_input(event: InputEvent, path: String, card: Button) -> void:
	if event is InputEventMouseButton and event.button_index == MOUSE_BUTTON_LEFT and event.pressed and event.double_click:
		_select_video_card(path, card)
		_last_click_msec = 0
		_last_click_video = ""
		_try_play_video(path, bool(card.get_meta("is_recent", false)))


func scroll_by(down: bool, factor: float = 1.0) -> void:
	if not %Scroll.visible:
		return
	var vbar: VScrollBar = (%Scroll as ScrollContainer).get_v_scroll_bar()
	var max_y := maxi(0, int(ceil(vbar.max_value - vbar.page)))
	if max_y == 0:
		max_y = maxi(0, int(ceil(%Items.get_combined_minimum_size().y - %Scroll.size.y)))
	var delta := (SCROLL_STEP if down else -SCROLL_STEP) * maxf(0.25, factor)
	%Scroll.scroll_vertical = clampi(int(round(float(%Scroll.scroll_vertical) + delta)), 0, max_y)
	set_process(visible and (_transcode_pid > 0 or not _probe_queue.is_empty() or not _thumb_queue.is_empty()))


func _try_play_video(path: String, resume: bool) -> void:
	var now := Time.get_ticks_msec()
	if now - _last_play_msec < 300:
		return
	_last_play_msec = now
	var info: Dictionary = _probe_cache.get(_thumbnail_key(path), {})
	if not info.is_empty() and not bool(info.get("supported", true)):
		show_unsupported_error(path.get_file(), str(info.get("reason", "编码不支持")))
		return
	if bool(info.get("needs_transcode", false)) and not MediaProbe.has_transcode_cache(path):
		_start_async_transcode(path, resume, info)
		return
	_choose(path, resume)


func _start_async_transcode(path: String, resume: bool, info: Dictionary, fallback_sw: bool = false) -> void:
	_cancel_transcode()
	var ffmpeg := MediaProbe.tool("ffmpeg")
	if not FileAccess.file_exists(ffmpeg):
		show_unsupported_error(path.get_file(), str(info.get("transcode_reason", "编码不支持")))
		return
	var cache_path := MediaProbe.transcode_cache_path(path)
	var part_path := cache_path + ".part.mp4"
	if FileAccess.file_exists(part_path):
		DirAccess.remove_absolute(part_path)
	var progress_path := ProjectSettings.globalize_path(PROBE_TEMP.path_join("tc_%d.txt" % Time.get_ticks_usec()))
	var remux := bool(info.get("remux_only", false)) and not fallback_sw
	var encoder := MediaProbe.pick_sw_h264_encoder() if fallback_sw else MediaProbe.pick_h264_encoder()
	var args := MediaProbe.build_transcode_args(path, part_path, remux, encoder, progress_path)
	var pid := OS.create_process(ffmpeg, args)
	if pid <= 0:
		show_unsupported_error(path.get_file(), str(info.get("transcode_reason", "转码启动失败")))
		return
	_transcode_pid = pid
	_transcode_poll_msec = 0
	_transcode_job = {
		"path": path,
		"resume": resume,
		"info": info,
		"cache_path": cache_path,
		"part_path": part_path,
		"progress_path": progress_path,
		"remux": remux,
		"encoder": encoder,
		"fallback_sw": fallback_sw,
		"duration": float(info.get("duration", 0.0)),
	}
	var reason := str(info.get("transcode_reason", ""))
	%AlertBar.hide()
	%TranscodeLabel.text = "正在兼容转换：%s%s…" % [path.get_file(), ("（%s）" % reason) if not reason.is_empty() else ""]
	%TranscodeBar.visible = true
	set_process(true)


func _last_progress_value(text: String, key: String) -> String:
	var prefix := key + "="
	var idx := text.rfind("\n" + prefix)
	if idx != -1:
		idx += 1
	elif text.begins_with(prefix):
		idx = 0
	else:
		return ""
	var start := idx + prefix.length()
	var line_end := text.find("\n", start)
	return (text.substr(start, line_end - start) if line_end != -1 else text.substr(start)).strip_edges()


func _update_transcode_progress() -> void:
	var progress_path := String(_transcode_job.get("progress_path", ""))
	var duration := float(_transcode_job.get("duration", 0.0))
	var path := String(_transcode_job.get("path", ""))
	var info: Dictionary = _transcode_job.get("info", {})
	var reason := str(info.get("transcode_reason", ""))
	if progress_path.is_empty() or not FileAccess.file_exists(progress_path) or duration <= 0.0:
		return
	var text := FileAccess.get_file_as_string(progress_path)
	var out_us_str := _last_progress_value(text, "out_time_us")
	var frame_str := _last_progress_value(text, "frame")
	var fps_str := _last_progress_value(text, "fps")
	var speed_str := _last_progress_value(text, "speed")
	var detail := ("（%s）" % reason) if not reason.is_empty() else ""
	var rate_suffix := ""
	if fps_str.is_valid_float() and float(fps_str) > 0.0:
		rate_suffix = " · %.0f fps" % float(fps_str)
	elif not speed_str.is_empty() and speed_str != "N/A":
		rate_suffix = " · %s" % speed_str
	if out_us_str.is_empty() or out_us_str == "N/A" or not out_us_str.is_valid_float():
		if frame_str.is_valid_int() and int(frame_str) > 0:
			%TranscodeLabel.text = "正在兼容转换：%s%s 第 %d 帧%s" % [path.get_file(), detail, int(frame_str), rate_suffix]
		else:
			%TranscodeLabel.text = "正在兼容转换：%s%s 准备编码…" % [path.get_file(), detail]
		return
	var sec := float(out_us_str) / 1_000_000.0
	var pct_f := clampf(sec / duration * 100.0, 0.0, 99.9)
	var pct_text := ("%.1f%%" % pct_f) if pct_f < 10.0 else ("%d%%" % int(round(pct_f)))
	%TranscodeLabel.text = "正在兼容转换：%s%s %s%s" % [path.get_file(), detail, pct_text, rate_suffix]


func _finish_transcode() -> void:
	_transcode_pid = -1
	var job := _transcode_job.duplicate()
	_transcode_job.clear()
	var progress_path := String(job.get("progress_path", ""))
	if not progress_path.is_empty() and FileAccess.file_exists(progress_path):
		DirAccess.remove_absolute(progress_path)
	var part_path := String(job.get("part_path", ""))
	var cache_path := String(job.get("cache_path", ""))
	var path := String(job.get("path", ""))
	var resume := bool(job.get("resume", false))
	var info: Dictionary = job.get("info", {})
	var remux := bool(job.get("remux", false))
	var encoder := String(job.get("encoder", ""))
	var fallback_sw := bool(job.get("fallback_sw", false))

	var ok := false
	if not part_path.is_empty() and FileAccess.file_exists(part_path):
		var f := FileAccess.open(part_path, FileAccess.READ)
		ok = f != null and f.get_length() > 1024
		if f:
			f.close()
	if ok:
		DirAccess.rename_absolute(part_path, cache_path)
		MediaProbe.prune_transcode_cache()
		%TranscodeBar.hide()
		_choose(path, resume)
		return
	if not part_path.is_empty() and FileAccess.file_exists(part_path):
		DirAccess.remove_absolute(part_path)
	if not fallback_sw and (remux or encoder != MediaProbe.pick_sw_h264_encoder()):
		_start_async_transcode(path, resume, info, true)
		return
	%TranscodeBar.hide()
	var reason := str(info.get("transcode_reason", "解码不支持"))
	mark_path_unsupported(path, reason)
	show_unsupported_error(path.get_file(), reason)


func _cancel_transcode() -> void:
	if _transcode_pid > 0:
		if OS.is_process_running(_transcode_pid):
			OS.kill(_transcode_pid)
		_transcode_pid = -1
	if not _transcode_job.is_empty():
		var part_path := String(_transcode_job.get("part_path", ""))
		if not part_path.is_empty() and FileAccess.file_exists(part_path):
			DirAccess.remove_absolute(part_path)
		var progress_path := String(_transcode_job.get("progress_path", ""))
		if not progress_path.is_empty() and FileAccess.file_exists(progress_path):
			DirAccess.remove_absolute(progress_path)
	_transcode_job.clear()
	if has_node("%TranscodeBar"):
		%TranscodeBar.hide()


func show_unsupported_error(file_name: String, reason: String) -> void:
	var detail := "（%s）" % reason if not reason.is_empty() else ""
	if MediaProbe.uses_bundled_minimal_ffmpeg():
		%AlertLabel.text = "解码不支持：%s%s  —  当前精简解码器支持 H.264 / VP8 / VP9 / MPEG-4" % [file_name, detail]
	else:
		%AlertLabel.text = "解码不支持：%s%s  —  该文件编码不受支持或已损坏" % [file_name, detail]
	%AlertBar.visible = true


func mark_path_unsupported(path: String, reason: String) -> void:
	if path.is_empty():
		return
	var key := _thumbnail_key(path)
	_probe_cache[key] = {"supported": false, "reason": reason, "codec": ""}
	for child in %Items.get_children():
		if child is Button and str(child.get_meta("video_path", "")) == path:
			_apply_unsupported_badge(child, reason)


func _thumbnail_key(path: String) -> String:
	return ("%s:%d" % [path, FileAccess.get_modified_time(path)]).sha256_text()


func _thumbnail_path(key: String) -> String:
	return ProjectSettings.globalize_path(THUMBNAILS.path_join(key + ".jpg"))


func _apply_thumbnail(path: String, target: TextureRect, label: Label = null) -> bool:
	if not FileAccess.file_exists(path):
		return false
	var source := Image.load_from_file(path)
	if source == null or source.is_empty():
		return false
	target.texture = ImageTexture.create_from_image(source)
	if label != null:
		label.hide()
	return true


func _on_visibility_changed() -> void:
	set_process(visible and (_transcode_pid > 0 or not _probe_queue.is_empty() or not _thumb_queue.is_empty()))
	if not visible:
		_cancel_background_jobs()


func _pop_prioritized_job(queue: Array[Dictionary]) -> Dictionary:
	while not queue.is_empty():
		var scroll_y := float(%Scroll.scroll_vertical)
		var view_h := maxf(%Scroll.size.y, 380.0)
		var top := scroll_y - 120.0
		var bottom := scroll_y + view_h + 240.0
		var i := 0
		while i < queue.size():
			var job := queue[i]
			var card = job.get("card", null)
			if card != null and not is_instance_valid(card):
				queue.remove_at(i)
				continue
			if card is Control and (card as Control).size.y > 0.0:
				var cy := (card as Control).position.y
				var ch := (card as Control).size.y
				if cy + ch >= top and cy <= bottom:
					queue.remove_at(i)
					return job
			i += 1
		if not queue.is_empty():
			return queue.pop_front()
	return {}


func _process(_delta: float) -> void:
	if _transcode_pid > 0:
		if OS.is_process_running(_transcode_pid):
			var now := Time.get_ticks_msec()
			if now - _transcode_poll_msec >= 200:
				_transcode_poll_msec = now
				_update_transcode_progress()
			return
		_finish_transcode()
		if _transcode_pid > 0 or not visible:
			return

	if _probe_pid > 0:
		if OS.is_process_running(_probe_pid):
			if Time.get_ticks_msec() - _probe_started > 3500:
				OS.kill(_probe_pid)
			return
		_finish_probe()

	if _thumb_pid > 0:
		if OS.is_process_running(_thumb_pid):
			if Time.get_ticks_msec() - _thumb_started > 6500:
				OS.kill(_thumb_pid)
			return
		_finish_thumbnail()

	if not _probe_queue.is_empty():
		var ffprobe := MediaProbe.tool("ffprobe")
		if not FileAccess.file_exists(ffprobe):
			_probe_queue.clear()
		else:
			_probe_job = _pop_prioritized_job(_probe_queue)
			if _probe_job.is_empty():
				return
			_probe_seq += 1
			var out_json := ProjectSettings.globalize_path(PROBE_TEMP.path_join("probe_%d.json" % _probe_seq))
			_probe_job["out_json"] = out_json
			var probe_args := PackedStringArray([
				"-v", "error", "-protocol_whitelist", "file", "-select_streams", "V:0",
				"-probesize", "3000000", "-analyzeduration", "1000000",
				"-show_format", "-show_streams", "-of", "json", "-o", out_json, "-i", _probe_job.video
			])
			_probe_pid = OS.create_process(ffprobe, probe_args)
			_probe_started = Time.get_ticks_msec()
			if _probe_pid <= 0:
				_probe_job.clear()
			return

	if _thumb_queue.is_empty():
		set_process(false)
		return
	var ffmpeg := MediaProbe.tool("ffmpeg")
	if not FileAccess.file_exists(ffmpeg):
		_thumb_queue.clear()
		set_process(false)
		return
	_thumb_job = _pop_prioritized_job(_thumb_queue)
	if _thumb_job.is_empty():
		set_process(false)
		return
	var temp := String(_thumb_job.cache) + ".part.jpg"
	var args := PackedStringArray(["-nostdin", "-v", "error", "-protocol_whitelist", "file",
		"-threads", "1", "-i", _thumb_job.video, "-map", "0:V:0", "-frames:v", "1",
		"-filter_threads", "1", "-vf", "scale=%s:force_original_aspect_ratio=decrease" % _thumb_job.size,
		"-q:v", "5", "-threads", "1", "-y", temp])
	_thumb_pid = OS.create_process(ffmpeg, args)
	_thumb_started = Time.get_ticks_msec()
	if _thumb_pid <= 0:
		_thumb_job.clear()


func _finish_probe() -> void:
	_probe_pid = -1
	var out_json := String(_probe_job.get("out_json", ""))
	var video_path := String(_probe_job.get("video", ""))
	var key := String(_probe_job.get("key", ""))
	var card = _probe_job.get("card", null)
	if not out_json.is_empty() and FileAccess.file_exists(out_json):
		var text := FileAccess.get_file_as_string(out_json)
		DirAccess.remove_absolute(out_json)
		var probe := MediaProbe.from_ffprobe_json(text, video_path)
		_probe_cache[key] = {
			"supported": probe.supported,
			"reason": probe.unsupported_reason,
			"codec": probe.codec,
			"needs_transcode": probe.needs_transcode,
			"needs_gpu_stream": probe.needs_gpu_stream,
			"remux_only": probe.remux_only,
			"transcode_reason": probe.transcode_reason,
			"duration": probe.duration,
		}
		if not probe.supported:
			_apply_unsupported_badge(card, probe.unsupported_reason)
		elif probe.needs_transcode and is_instance_valid(card):
			card.tooltip_text = "%s\n播放时自动兼容转换 (%s)" % [card.tooltip_text.split("\n")[0], probe.transcode_reason]
		elif probe.needs_gpu_stream and is_instance_valid(card):
			card.tooltip_text = "%s\n8K/高规格 · 播放时自动 RTX GPU 实时流畅解码" % card.tooltip_text.split("\n")[0]
	_probe_job.clear()


func _finish_thumbnail() -> void:
	_thumb_pid = -1
	var path := String(_thumb_job.cache) + ".part.jpg"
	var img = _thumb_job.get("image", null)
	var lbl = _thumb_job.get("label", null)
	if is_instance_valid(img) and _apply_thumbnail(path, img, lbl if is_instance_valid(lbl) else null):
		DirAccess.rename_absolute(path, _thumb_job.cache)
	elif FileAccess.file_exists(path):
		DirAccess.remove_absolute(path)
	_thumb_job.clear()


func cancel_background_jobs() -> void:
	_cancel_background_jobs()


func _cancel_background_jobs() -> void:
	_cancel_transcode()
	if _probe_pid > 0:
		if OS.is_process_running(_probe_pid):
			OS.kill(_probe_pid)
		_probe_pid = -1
	if not _probe_job.is_empty():
		var out_json := String(_probe_job.get("out_json", ""))
		if not out_json.is_empty() and FileAccess.file_exists(out_json):
			DirAccess.remove_absolute(out_json)
	_probe_job.clear()
	_probe_queue.clear()

	if _thumb_pid > 0:
		if OS.is_process_running(_thumb_pid):
			OS.kill(_thumb_pid)
		_thumb_pid = -1
	if not _thumb_job.is_empty():
		var path := String(_thumb_job.cache) + ".part.jpg"
		if FileAccess.file_exists(path):
			DirAccess.remove_absolute(path)
	_thumb_job.clear()
	_thumb_queue.clear()


func _exit_tree() -> void:
	_cancel_background_jobs()


func _choose(path: String, resume: bool) -> void:
	file_chosen.emit(path, resume)


func set_pc_privacy_state(enabled: bool) -> void:
	%PrivacyToggle.set_pressed_no_signal(enabled)
	%PrivacyToggle.text = "PC画面已隐藏" if enabled else "隐藏PC画面"
	if enabled:
		%PrivacyToggle.add_theme_stylebox_override("normal", _privacy_style_active)
		%PrivacyToggle.add_theme_stylebox_override("pressed", _privacy_style_active)
		%PrivacyToggle.add_theme_stylebox_override("hover", _privacy_style_hover)
		%PrivacyToggle.add_theme_color_override("font_color", Color(0.84, 1.0, 0.92, 1))
	else:
		%PrivacyToggle.remove_theme_stylebox_override("normal")
		%PrivacyToggle.remove_theme_stylebox_override("pressed")
		%PrivacyToggle.remove_theme_stylebox_override("hover")
		%PrivacyToggle.remove_theme_color_override("font_color")


func _on_privacy_toggled(enabled: bool) -> void:
	video_node.set_pc_privacy_mode(enabled)
	set_pc_privacy_state(enabled)
	pc_privacy_toggled.emit(enabled)


func _request_folder_dialog() -> void:
	folder_dialog_requested.emit()
