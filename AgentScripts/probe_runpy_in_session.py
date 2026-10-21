"""Can an addon drive the existing scripts in the OPEN session, without rewriting them?

THE QUESTION. Every pipeline script here is written to be launched by Blender with its own arguments
(`blender --background file --python script.py -- --flag value`), and reads them from `sys.argv`. An addon
runs inside a session that is already open, with no command line of its own. If those scripts can only be
re-run as separate processes, an addon is just a launcher for subprocesses - which is still useful, but it
cannot touch the file the user has open, and that file is the whole point.

The cheap answer is `runpy.run_path` with a synthetic `sys.argv`: the script executes in-process, so `bpy.data`
is the live scene rather than a freshly opened file. This probe checks that claim rather than assuming it, on
a script that reads `bpy.data` and writes nothing.

  blender --background <file.blend> --python AgentScripts/probe_runpy_in_session.py -- --objects "Swat Boots"
"""

import runpy
import sys

argv = sys.argv
inner = argv[argv.index("--") + 1:] if "--" in argv else []

target = r"A:\Zombera\AgentScripts\probe_edge_rings.py"
print("RUNPY target %s" % target)
print("RUNPY inner args %s" % inner)

# What the script expects to see: its own name, then the separator, then its flags.
saved = sys.argv[:]
sys.argv = ["blender", "--"] + inner
try:
    runpy.run_path(target, run_name="__main__")
finally:
    # Restore it: a script that leaves sys.argv rewritten would corrupt every later call in the same session,
    # and in an addon the session outlives the operator.
    sys.argv = saved
    print("RUNPY argv restored: %s" % sys.argv)
print("DONE_RUNPY_IN_SESSION")
