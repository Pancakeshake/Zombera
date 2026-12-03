extends SceneTree

# Render the legacy catalog mesh and its replacement from a matching distance in Forward+.
var stage := Node3D.new()
var camera := Camera3D.new()
var destination := ""
var old_directory := ""
var material: ShaderMaterial
const REVIEW := {
    "bed": "furniture-beds-bed04",
    "sofa": "furniture-seating-trackarmsofa",
    "grocer": "supermarket-storage-baggedgoodsshelf",
    "checkout": "furniture-tables-cornerofficedesk"
}

func _initialize() -> void:
    call_deferred("review")

func review() -> void:
    var args := OS.get_cmdline_user_args()
    if args.size() != 2:
        quit(1)
        return
    destination = args[0]
    old_directory = args[1]
    DirAccess.make_dir_recursive_absolute(destination)
    get_root().add_child(stage)
    stage.add_child(camera)
    camera.projection = Camera3D.PROJECTION_ORTHOGONAL
    camera.current = true
    var environment := Environment.new()
    environment.background_mode = Environment.BG_COLOR
    environment.background_color = Color("#343c40")
    environment.ambient_light_source = Environment.AMBIENT_SOURCE_COLOR
    environment.ambient_light_color = Color("#cbd1d6")
    environment.ambient_light_energy = .68
    var setting := WorldEnvironment.new()
    setting.environment = environment
    stage.add_child(setting)
    var light := DirectionalLight3D.new()
    light.rotation_degrees = Vector3(-54, -37, 0)
    light.light_energy = 1.6
    light.shadow_enabled = true
    stage.add_child(light)
    material = load("res://assets/furniture_craft/furniture.tres")
    for kind in REVIEW:
        var id: String = REVIEW[kind]
        var modern := MeshInstance3D.new()
        modern.mesh = load("res://assets/furniture_craft/%s.res" % id)
        modern.material_override = material
        var bounds := modern.mesh.get_aabb()
        var target := bounds.get_center()
        camera.size = max(bounds.size.y * 1.45, max(bounds.size.x, bounds.size.z) * 1.35)
        camera.position = target + Vector3(-3.6, 2.35, 4.65)
        camera.look_at(target)
        var gltf := GLTFDocument.new()
        var state := GLTFState.new()
        if gltf.append_from_file(old_directory.path_join(id + ".glb"), state) != OK:
            quit(1)
            return
        var old := gltf.generate_scene(state)
        stage.add_child(old)
        await save_picture(kind + "-before")
        stage.remove_child(old)
        old.free()
        stage.add_child(modern)
        await save_picture(kind + "-after")
        stage.remove_child(modern)
        modern.free()
    quit(0)

func save_picture(file: String) -> void:
    await process_frame
    await process_frame
    await RenderingServer.frame_post_draw
    var image := get_root().get_texture().get_image()
    if image.save_png(destination.path_join(file + ".png")) != OK:
        push_error("Unable to save " + file)
        quit(1)
