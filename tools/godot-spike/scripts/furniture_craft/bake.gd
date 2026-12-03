extends SceneTree

# Convert the offline mesh recipes into engine-native, compressed ArrayMesh resources.
func field(input: FileAccess) -> PackedByteArray:
    return input.get_buffer(input.get_32())

func _initialize() -> void:
    var args := OS.get_cmdline_user_args()
    var input_dir := args[0]
    var label := Image.load_from_file(input_dir.path_join("product_labels.png"))
    label.generate_mipmaps()
    if ResourceSaver.save(ImageTexture.create_from_image(label), args[1].path_join("product_labels.res"), ResourceSaver.FLAG_COMPRESS) != OK:
        quit(1)
        return
    for file in DirAccess.get_files_at(input_dir):
        if not file.ends_with(".buf"):
            continue
        var input := FileAccess.open(input_dir.path_join(file), FileAccess.READ)
        var arrays := []
        arrays.resize(Mesh.ARRAY_MAX)
        arrays[Mesh.ARRAY_VERTEX] = field(input).to_vector3_array()
        arrays[Mesh.ARRAY_NORMAL] = field(input).to_vector3_array()
        arrays[Mesh.ARRAY_TEX_UV] = field(input).to_vector2_array()
        arrays[Mesh.ARRAY_TEX_UV2] = field(input).to_vector2_array()
        arrays[Mesh.ARRAY_COLOR] = field(input).to_color_array()
        arrays[Mesh.ARRAY_INDEX] = field(input).to_int32_array()
        var raw := ArrayMesh.new()
        raw.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays)
        var surface := SurfaceTool.new()
        surface.create_from(raw, 0)
        surface.generate_tangents()
        var mesh := surface.commit()
        var output: String = args[1].path_join(file.get_basename() + ".res")
        if ResourceSaver.save(mesh, output, ResourceSaver.FLAG_COMPRESS) != OK:
            push_error("Saving furniture mesh failed: " + output)
            quit(1)
            return
    quit(0)
