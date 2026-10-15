"""Test: can a VIEW_3D area be synthesized in background Blender?

ARP's Smart wrappers hard-require bpy.context.area with a VIEW_3D space. If a temporary area can be
added, the real operator sequence can be driven headlessly. If not, the GUI route is required.
"""
import bpy

print("BACKGROUND", bpy.app.background)
print("WINDOW_MANAGER", bpy.context.window_manager)
windows = list(bpy.context.window_manager.windows)
print("WINDOWS", windows)
for w in windows:
    print("  window", w, "screen", w.screen, "areas", [a.type for a in w.screen.areas])

print("CONTEXT_AREA", bpy.context.area)
print("CONTEXT_WINDOW", bpy.context.window)

# Attempt 1: add an area to the existing screen.
try:
    screen = windows[0].screen if windows else None
    print("SCREEN", screen)
    if screen:
        print("AREAS_BEFORE", [a.type for a in screen.areas])
        new_area = screen.areas.new("VIEW_3D")
        print("ADDED_AREA", new_area, new_area.type if new_area else None)
        print("AREAS_AFTER", [a.type for a in screen.areas])
except Exception as exc:  # noqa: BLE001
    print("ADD_AREA_FAIL %s: %s" % (type(exc).__name__, exc))

# Attempt 2: a temp_override carrying an area, if any exists.
if bpy.context.window and bpy.context.window.screen.areas:
    area = next((a for a in bpy.context.window.screen.areas if a.type == "VIEW_3D"), None)
    print("FOUND_VIEW3D", area)
    if area:
        with bpy.context.temp_override(area=area):
            print("OVERRIDE_AREA_OK", bpy.context.area.type)
else:
    print("NO_AREAS_AVAILABLE")

# Does a new window help?
try:
    win = bpy.context.window_manager.windows.new()
    print("NEW_WINDOW", win, "screen", win.screen)
except Exception as exc:  # noqa: BLE001
    print("NEW_WINDOW_FAIL %s: %s" % (type(exc).__name__, exc))

print("DONE_AREA_TEST")
