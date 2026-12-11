extends MeshInstance3D
class_name MenuView

const CURSOR_SIZE := Vector2i(24, 32)
const CURSOR_OUTLINE := [
	Vector2(1, 1), Vector2(22, 22), Vector2(13, 22), Vector2(17, 29),
	Vector2(12, 31), Vector2(8, 23), Vector2(1, 29),
]
const CURSOR_FILL := [
	Vector2(3, 6), Vector2(17, 20), Vector2(10, 20), Vector2(14, 28),
	Vector2(13, 29), Vector2(8, 20), Vector2(3, 25),
]

@export var resolution := Vector2i(1024, 576)
@export var pointer: RayCast3D
@onready var viewport: SubViewport = $SubViewport
@onready var menu: Control = $SubViewport/Menu
@onready var _quad_size: Vector2 = (mesh as QuadMesh).size

var using_cursor := false
var _mouse_position := Vector2(-1, -1)
var _button_mask := 0
var _last_click_time := -500
var _last_click_position := Vector2.ZERO
var _cursor := Sprite3D.new()


func _ready() -> void:
	viewport.size = resolution
	var image := Image.create_empty(CURSOR_SIZE.x, CURSOR_SIZE.y, false, Image.FORMAT_RGBA8)
	var outline := PackedVector2Array(CURSOR_OUTLINE)
	var fill := PackedVector2Array(CURSOR_FILL)
	for y in range(CURSOR_SIZE.y):
		for x in range(CURSOR_SIZE.x):
			var point := Vector2(x, y) + Vector2(0.5, 0.5)
			if Geometry2D.is_point_in_polygon(point, outline):
				var color := Color.WHITE if Geometry2D.is_point_in_polygon(point, fill) else Color.BLACK
				image.set_pixel(x, y, color)
	_cursor.texture = ImageTexture.create_from_image(image)
	_cursor.pixel_size = _quad_size.x / float(resolution.x)
	_cursor.render_priority = 2
	_cursor.no_depth_test = true
	_cursor.hide()
	add_child(_cursor)


func set_open(open: bool) -> void:
	if not open:
		release()
	visible = open
	set_process(open)
	viewport.render_target_update_mode = SubViewport.UPDATE_WHEN_VISIBLE if open else SubViewport.UPDATE_DISABLED


func dismiss_dialog() -> bool:
	for child in menu.get_children():
		if child is Window and child.visible:
			release()
			child.hide()
			return true
	return false


func has_dialog() -> bool:
	for child in menu.get_children():
		if child is Window and child.visible:
			return true
	return false


func set_cursor_mode(active: bool) -> void:
	if using_cursor == active:
		return
	release()
	using_cursor = active
	_cursor.visible = active
	if active:
		_update_position(Vector2(resolution) / 2.0, 0.0)


func move_cursor(motion: Vector2, delta: float = 0.0) -> void:
	if not visible:
		return
	set_cursor_mode(true)
	var limit := Vector2(resolution - Vector2i.ONE)
	_update_position((_mouse_position + motion).clamp(Vector2.ZERO, limit), delta)


func update_ray() -> void:
	var position_on_mesh := Vector2(-1, -1)
	if pointer:
		pointer.force_raycast_update()
		if pointer.get_collider_rid() == $Area3D.get_rid():
			position_on_mesh = _viewport_position(pointer.get_collision_point())
	else:
		var camera := get_viewport().get_camera_3d()
		var mouse := get_viewport().get_mouse_position()
		var origin := camera.project_ray_origin(mouse)
		var query := PhysicsRayQueryParameters3D.create(origin, origin + camera.project_ray_normal(mouse) * 100)
		query.collide_with_areas = true
		query.collide_with_bodies = false
		var result := get_world_3d().direct_space_state.intersect_ray(query)
		if result.get("collider") == $Area3D:
			position_on_mesh = _viewport_position(result.position)
	_update_position(position_on_mesh, get_process_delta_time())


func _viewport_position(world_position: Vector3) -> Vector2:
	var point := to_local(world_position)
	return (Vector2(point.x, -point.y) / _quad_size + Vector2(0.5, 0.5)) * Vector2(resolution)


func _process(_delta: float) -> void:
	if not using_cursor:
		update_ray()


func _update_position(next_position: Vector2, delta: float) -> void:
	var motion := next_position - _mouse_position
	_mouse_position = next_position
	if using_cursor:
		var center := (next_position + Vector2(CURSOR_SIZE) / 2.0) / Vector2(resolution)
		_cursor.position = Vector3((center.x - 0.5) * _quad_size.x, (0.5 - center.y) * _quad_size.y, 0.008)
	if motion.is_zero_approx():
		return
	var event := InputEventMouseMotion.new()
	event.position = next_position
	event.global_position = next_position
	event.relative = motion
	if delta > 0.0:
		event.velocity = motion / delta
	event.button_mask = _button_mask
	viewport.push_input(event, true)


func press(pressed: bool) -> void:
	if pressed:
		if _mouse_position.x < 0 or _mouse_position.y < 0 or _button_mask:
			return
		_button_mask = MOUSE_BUTTON_MASK_LEFT
	else:
		if not _button_mask:
			return
		_button_mask = 0
	_send_button(MOUSE_BUTTON_LEFT, pressed)


func release() -> void:
	press(false)


func scroll(up: bool) -> void:
	if _mouse_position.x < 0 or _mouse_position.y < 0:
		return
	var button := MOUSE_BUTTON_WHEEL_UP if up else MOUSE_BUTTON_WHEEL_DOWN
	_send_button(button, true)
	_send_button(button, false)


func _send_button(button: MouseButton, pressed: bool) -> void:
	var event := InputEventMouseButton.new()
	event.position = _mouse_position
	event.global_position = _mouse_position
	event.button_index = button
	event.pressed = pressed
	event.button_mask = _button_mask
	if button == MOUSE_BUTTON_LEFT and pressed:
		var now := Time.get_ticks_msec()
		event.double_click = now - _last_click_time < 480 and _last_click_position.distance_to(_mouse_position) < 16.0
		_last_click_time = -500 if event.double_click else now
		_last_click_position = _mouse_position
	viewport.push_input(event, true)


func _unhandled_key_input(event: InputEvent) -> void:
	if visible:
		viewport.push_input(event, true)
