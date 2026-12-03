extends SceneTree

const PREVIEW := preload("res://assets/cuttable_grass/grass_preview.tscn")
var failures := 0

func _initialize() -> void:
	call_deferred("_exercise")

func check(ok: bool, label: String) -> void:
	if not ok:
		failures += 1
	print(("PASS " if ok else "FAIL ") + label)

func press_cut(screen: Vector2) -> void:
	var point := InputEventMouseMotion.new()
	point.position = screen
	root.push_input(point, true)
	var key := InputEventKey.new()
	key.keycode = KEY_E
	key.pressed = true
	root.push_input(key, true)
	await physics_frame
	await physics_frame
	key.pressed = false
	root.push_input(key, true)

func _exercise() -> void:
	var scene := PREVIEW.instantiate()
	root.add_child(scene)
	current_scene = scene
	await process_frame
	await physics_frame
	await physics_frame
	var camera: Camera3D = scene.get_node("Camera3D")
	var anchor: Marker3D = scene.get_node("InteractionOrigin")
	var patch: Node3D = scene.get_node("GrassVergePatch")
	var original_camera := camera.transform
	var species := ["meadow_fescue", "blue_verge", "tawny_brome"]
	var leaf = load("res://assets/shared_surface_library/Foliage/foliage_grass_blade/foliage_grass_blade.tres")
	var meshes_valid := true
	for name in species:
		for suffix in ["", "_cut", "_lod1", "_cut_lod1"]:
			var mesh := load("res://assets/cuttable_grass/" + name + suffix + ".res") as ArrayMesh
			if mesh == null or mesh.get_surface_count() != 1 or mesh.surface_get_material(0) != leaf:
				meshes_valid = false
	check(meshes_valid and leaf != null, "12 meshes share the foliage library material")
	check(patch.get_child_count() == 11, "mixed patch holds 11 individually cuttable clumps")
	scene.get_node("Controls").hide()
	var capture := ""
	for arg in OS.get_cmdline_user_args():
		if arg.begins_with("--capture="):
			capture = arg.trim_prefix("--capture=")
	if not capture.is_empty():
		await snapshot(capture + "/godot-standing.png")
	camera.position = Vector3(0, 3.8, 0.01)
	camera.look_at(Vector3.ZERO, Vector3.FORWARD)
	var clumps := [patch.get_node("Fescue3"), patch.get_node("Verge1"), patch.get_node("Brome7")]
	var neighbour = patch.get_node("Brome10")
	var screen := camera.unproject_position((clumps[0] as Area3D).global_position + Vector3.UP * 0.16)
	anchor.position = Vector3(8, 0, 0)
	await press_cut(screen)
	check(not clumps[0].is_cut, "E outside reach leaves grass standing")
	anchor.position = Vector3(0, 0, -0.8)
	var blocker := StaticBody3D.new()
	var shape := CollisionShape3D.new()
	var box := BoxShape3D.new()
	box.size = Vector3(0.65, 0.1, 0.7)
	shape.shape = box
	blocker.add_child(shape)
	scene.add_child(blocker)
	blocker.position = (clumps[0] as Node3D).position + Vector3.UP
	await physics_frame
	await physics_frame
	await press_cut(screen)
	check(not clumps[0].is_cut, "solid geometry occludes the cut")
	blocker.queue_free()
	await process_frame
	await physics_frame
	for index in range(clumps.size()):
		var clump = clumps[index]
		screen = camera.unproject_position(clump.global_position + Vector3.UP * 0.16)
		await press_cut(screen)
		check(clump.is_cut and clump.get_node("Near").mesh == clump.cut_mesh and clump.get_node("Far").mesh == clump.cut_lod, "E switches both LODs for " + species[index])
		check(not clump.try_cut(), "repeat cut rejected for " + species[index])
	check(not neighbour.is_cut, "adjacent untargeted clump stays standing")
	if not capture.is_empty():
		for name in ["Verge4", "Verge5", "Fescue6", "Fescue11"]:
			var clump = patch.get_node(name)
			screen = camera.unproject_position(clump.global_position + Vector3.UP * 0.16)
			await press_cut(screen)
		camera.transform = original_camera
		await snapshot(capture + "/godot-cut.png")
	print("GODOT_GRASS_SMOKE " + ("PASS" if failures == 0 else "FAIL"))
	quit(0 if failures == 0 else 1)

func snapshot(path: String) -> void:
	for frame in range(5):
		await process_frame
	RenderingServer.force_draw(false)
	var image := root.get_texture().get_image()
	check(image != null and image.save_png(path) == OK, "captured " + path.get_file())
