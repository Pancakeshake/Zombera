extends Node3D

@onready var camera: Camera3D = $Camera3D
var _pointer := Vector2.ZERO
var _cut_requested := false
var _yaw := 0.76
var _pitch := 0.43
var _distance := 2.8
const AIM := Vector3(0.0, 0.22, 0.04)

func _ready() -> void:
	_pointer = get_viewport().get_mouse_position()
	_update_camera()

func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventMouseMotion:
		_pointer = event.position
		if event.button_mask & MOUSE_BUTTON_MASK_RIGHT:
			_yaw -= event.relative.x * 0.006
			_pitch = clampf(_pitch + event.relative.y * 0.004, 0.12, 1.15)
			_update_camera()
	elif event is InputEventMouseButton and event.pressed:
		if event.button_index == MOUSE_BUTTON_WHEEL_UP or event.button_index == MOUSE_BUTTON_WHEEL_DOWN:
			_distance = clampf(_distance * (0.9 if event.button_index == MOUSE_BUTTON_WHEEL_UP else 1.1), 1.4, 5.0)
			_update_camera()
	elif event is InputEventKey and event.pressed and not event.echo:
		if event.keycode == KEY_E:
			_cut_requested = true
			get_viewport().set_input_as_handled()

func _physics_process(_delta: float) -> void:
	if not _cut_requested:
		return
	_cut_requested = false
	var clump = get_tree().get_first_node_in_group("cuttable_grass")
	if clump != null:
		clump.cut_at_pointer(camera, _pointer, $InteractionOrigin.global_position)

func _update_camera() -> void:
	var flat := cos(_pitch) * _distance
	camera.position = AIM + Vector3(sin(_yaw) * flat, sin(_pitch) * _distance, -cos(_yaw) * flat)
	camera.look_at(AIM)
