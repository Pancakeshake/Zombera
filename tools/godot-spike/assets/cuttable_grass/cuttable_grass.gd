extends Area3D

@export var cut_mesh: Mesh
@export var cut_lod: Mesh

var is_cut := false

func try_cut() -> bool:
	if is_cut or cut_mesh == null or cut_lod == null:
		return false
	$Near.mesh = cut_mesh
	$Far.mesh = cut_lod
	is_cut = true
	collision_layer = 0
	return true

# Shared by the game interact key and the standalone patch preview.
func cut_at_pointer(camera: Camera3D, screen: Vector2, actor_position: Vector3) -> bool:
	if not is_instance_valid(camera):
		return false
	var origin := camera.project_ray_origin(screen)
	var ray := PhysicsRayQueryParameters3D.create(origin, origin + camera.project_ray_normal(screen) * 500.0, 1048576)
	ray.collide_with_areas = true
	ray.collide_with_bodies = false
	var space := camera.get_world_3d().direct_space_state
	var hit := space.intersect_ray(ray)
	var target = hit.get("collider")
	if not is_instance_valid(target) or not target.is_in_group("cuttable_grass") or not target.is_visible_in_tree():
		return false
	if actor_position.distance_squared_to(target.global_position) > 2.5 * 2.5:
		return false
	var obstruction := PhysicsRayQueryParameters3D.create(origin, hit.position)
	if not space.intersect_ray(obstruction).is_empty():
		return false
	return target.try_cut()
