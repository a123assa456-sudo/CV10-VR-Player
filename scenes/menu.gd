extends Control

signal recenter_requested
signal home_requested
signal quit_requested
signal playback_started
signal pc_privacy_toggled(enabled: bool)
signal desktop_mode_requested
signal resume_desktop_requested

@export var video_node: Node3D = null
@export var desktop_viewer: Node3D = null

enum PROJECTION {
	FLAT,
	VR180,
	VR360,
	VR360_EAC,
}


var _pause_icon = preload("res://thirdparty/material-symbols/pause_white_24dp.svg")
var _play_icon = preload("res://thirdparty/material-symbols/play_arrow_white_24dp.svg")

var volume_icon = preload("res://thirdparty/material-symbols/volume_up_white_24dp.svg")
var volume_icon_quiet = preload("res://thirdparty/material-symbols/volume_down_white_24dp.svg")
var volume_icon_muted = preload("res://thirdparty/material-symbols/volume_off_white_24dp.svg")
var library = preload("res://scenes/library_browser.tscn").instantiate()
var desktop_panel = preload("res://scenes/desktop_panel.tscn").instantiate()

@onready var volume_button = $VBoxContainer/HBoxContainer3/VolumeIcon
@onready var start_button = $VBoxContainer/HBoxContainer/StartButton
@onready var progress_slider = $VBoxContainer/ProgressSlider
@onready var progress_label = $VBoxContainer/HBoxContainer2/ProgressLabel
@onready var volume_control = $VBoxContainer/HBoxContainer3/VolumeSlider
@onready var media_status: Label = $VBoxContainer/MediaStatus

# for video progress
var _duration = 0
var _progress = 0
var _picking_folder := false
var _pending_library_path := ""

enum PLAYBACK_STATE {STOPPED, PLAYING, PAUSED}
func set_playstate(p):
	if p == PLAYBACK_STATE.PLAYING:
		start_button.icon = _pause_icon
	else:
		start_button.icon = _play_icon

func _ready():
	video_node.playback_state_changed.connect(set_playstate)
	video_node.media_opened.connect(_on_media_opened)
	video_node.media_failed.connect(_on_media_failed)
	library.video_node = video_node
	add_child(library)
	library.file_chosen.connect(_on_library_video_chosen)
	library.folder_dialog_requested.connect(_open_folder_dialog)
	library.desktop_mode_requested.connect(func(): desktop_mode_requested.emit())
	library.recenter_requested.connect(func(): recenter_requested.emit())
	library.quit_requested.connect(func(): quit_requested.emit())
	library.pc_privacy_toggled.connect(func(enabled: bool): pc_privacy_toggled.emit(enabled))
	library.visibility_changed.connect(_sync_controls_visibility)
	add_child(desktop_panel)
	desktop_panel.bind_viewer(desktop_viewer)
	desktop_panel.resume_requested.connect(func(): resume_desktop_requested.emit())
	desktop_panel.recenter_requested.connect(func(): recenter_requested.emit())
	desktop_panel.home_requested.connect(func(): home_requested.emit())
	desktop_panel.quit_requested.connect(func(): quit_requested.emit())
	$FolderDialog.visibility_changed.connect(_on_folder_dialog_visibility_changed)
	var movies := OS.get_system_dir(OS.SYSTEM_DIR_MOVIES)
	if DirAccess.dir_exists_absolute(movies):
		$FolderDialog.current_dir = movies

func update_progress_bar(pos: float, duration: float):
	_progress = pos
	_duration = duration
	var value
	if duration == 0:
		value = 0
		pos = 0
	else:
		value = int(progress_slider.max_value * pos / duration)
	if progress_slider.value != value:
		progress_slider.set_value_no_signal(value)
		progress_label.text = _sec_to_str(int(pos)) + " / " + _sec_to_str(int(duration))

func set_volume(volume_db: float):
	video_node.volume_db = int(volume_db)
	if volume_db > -12:
		volume_button.icon = volume_icon
	else:
		volume_button.icon = volume_icon_quiet
	
	if volume_control.value != volume_db:
		volume_control.value = volume_db

func set_muted(muted: bool = true):
	video_node.set_mute(muted)
	if video_node.is_muted():
		if volume_button.icon != volume_icon_muted:
			volume_button.icon = volume_icon_muted
	else:
		set_volume(video_node.volume_db)

func _sec_to_str(seconds: int):
	var text = ""
	@warning_ignore("integer_division")
	var hours = int(seconds/3600)
	@warning_ignore("integer_division")
	var minutes = int(seconds/60) % 60
	if hours > 0:
		text += "%d:" % hours
		text += "%02d:" % minutes
	else:
		text += "%d:" % minutes
	text += "%02d" % (int(seconds) % 60)
	return text


func update_ui():
	if(video_node.player):
		update_progress_bar(video_node.get_playback_position(), video_node.get_playback_length())
		set_muted(video_node.is_muted())
		if !video_node.is_muted():
			set_volume(video_node.volume_db)

func _process(_delta):
	update_ui()


func is_picking_folder() -> bool:
	return _picking_folder or $FolderDialog.visible


func sync_surface() -> void:
	_sync_controls_visibility()


func _sync_controls_visibility() -> void:
	var library_or_dialog: bool = library.visible or _picking_folder or $FolderDialog.visible
	var desktop_active: bool = (not library_or_dialog) and desktop_viewer != null and desktop_viewer.is_active()
	var controls_visible: bool = (not library_or_dialog) and (not desktop_active)
	if desktop_panel:
		desktop_panel.visible = desktop_active
		if desktop_active:
			desktop_panel.sync_from_viewer()
	$ColorRect.visible = controls_visible
	$VBoxContainer.visible = controls_visible
	set_process(controls_visible)


func _open_folder_dialog() -> void:
	_picking_folder = true
	library.hide()
	_sync_controls_visibility()
	var folder: String = video_node.get_library_folder()
	if DirAccess.dir_exists_absolute(folder):
		$FolderDialog.current_dir = folder
	$FolderDialog.popup_centered(Vector2i(760, 490))


func _on_FolderDialog_dir_selected(dir: String) -> void:
	_picking_folder = false
	library.import_folder(dir)
	_sync_controls_visibility()


func _on_FolderDialog_canceled() -> void:
	_picking_folder = false
	library.reopen_current()
	_sync_controls_visibility()


func _on_folder_dialog_visibility_changed() -> void:
	if not $FolderDialog.visible and _picking_folder:
		_picking_folder = false
		library.reopen_current()
		_sync_controls_visibility()


func _on_LoopCheckButton_toggled(button_pressed):
	video_node.is_loop = button_pressed

func _on_VolumeSlider_value_changed(value):
	set_volume(value)

func _on_ProgressSlider_value_changed(value):
	var p = _duration * value / progress_slider.max_value
	video_node.set_video_position(p)

func _on_HomeButton_pressed():
	home_requested.emit()


# simple signal forwarding

func _on_library_video_chosen(path: String, resume: bool) -> void:
	_pending_library_path = path
	if video_node.load_media_file(path, resume):
		_pending_library_path = ""
		library.hide()
		_sync_controls_visibility()
		playback_started.emit()

func _on_StartButton_pressed():
	video_node.toggle_pause()

func _on_PrevButton_pressed():
	video_node.load_prev_file()

func _on_SkipBackButton_pressed():
	video_node.skip_backward()

func _on_Skip_forwardButton_pressed():
	video_node.skip_forward()

func _on_NextButton_pressed():
	video_node.load_next_file()

func _on_RecenterButton_pressed():
	recenter_requested.emit()

func _on_ZoomOutButton_pressed():
	video_node.zoom_out()

func _on_ZoomInButton_pressed():
	video_node.zoom_in()

func _on_SwapEyesCheckButton_toggled(button_pressed):
	video_node.set_swap_eyes(button_pressed)


func _on_projection_flat_pressed():
	video_node.load_surface(PROJECTION.FLAT)
func _on_projection_180_pressed():
	video_node.load_surface(PROJECTION.VR180)
func _on_projection_360_pressed():
	video_node.load_surface(PROJECTION.VR360)
func _on_projection_360eac_pressed():
	video_node.load_surface(PROJECTION.VR360_EAC)


func _on_mono_pressed():
	video_node.set_stereo(false)
func _on_stereo_pressed():
	video_node.set_stereo_layout(false)


func _on_stereo_top_bottom_pressed():
	video_node.set_stereo_layout(true)


func _on_media_opened(file_name: String) -> void:
	var fmt_tag := MediaProbe.format_summary(video_node.get_projection_format(), video_node.get_layout())
	media_status.text = file_name if fmt_tag.is_empty() else "%s  [%s]" % [file_name, fmt_tag]
	media_status.add_theme_color_override("font_color", Color(0.85, 0.92, 0.98, 1))
	var projection_buttons := $VBoxContainer/GridContainer/ProjectionOptions.get_children()
	var stereo_buttons := $VBoxContainer/GridContainer/StereoOptions.get_children()
	for i in projection_buttons.size():
		projection_buttons[i].set_pressed_no_signal(i == video_node.get_projection_format())
	for i in stereo_buttons.size():
		stereo_buttons[i].set_pressed_no_signal(i == video_node.get_layout())
	$VBoxContainer/GridContainer/SwapEyesCheckButton.set_pressed_no_signal(video_node.are_eyes_swapped())


func _on_media_failed(file_name: String, reason: String) -> void:
	var format := "（%s）" % reason if not reason.is_empty() else ""
	media_status.text = "解码不支持：%s%s" % [file_name, format]
	media_status.add_theme_color_override("font_color", Color(1.0, 0.45, 0.42, 1))
	if library.visible:
		library.mark_path_unsupported(_pending_library_path, reason)
		library.show_unsupported_error(file_name, reason)


func _on_volume_icon_pressed():
	set_muted(!video_node.is_muted())
