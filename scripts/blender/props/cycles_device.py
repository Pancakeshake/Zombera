"""Headless Cycles device selection.

Blender runs here with --factory-startup, so `compute_device_type` is never saved and
must be set on every run.  `prefs.devices` lists every device regardless of the current
type, so matching is done on `d.type` -- never on the presence of a name.

    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    from cycles_device import select_device
    select_device(scene, 'auto')
"""
import bpy

GPU_ORDER = ('OPTIX', 'CUDA', 'HIP', 'ONEAPI')


def _prefs():
    try:
        return bpy.context.preferences.addons['cycles'].preferences
    except KeyError:
        raise RuntimeError("Cycles addon is not available")


def _devices_of(prefs, kind):
    """Set the backend and return only the devices whose own type matches it."""
    try:
        prefs.compute_device_type = kind
        prefs.get_devices()
    except (TypeError, ValueError):
        return []
    return [d for d in prefs.devices if d.type == kind]


def _use_only(prefs, chosen):
    wanted = {(d.type, d.name) for d in chosen}
    for d in prefs.devices:
        d.use = (d.type, d.name) in wanted


def _names(devices):
    return ",".join(d.name for d in devices)


def _enabled_names(prefs):
    return _names([d for d in prefs.devices if d.use])


def _cpu_devices(prefs):
    return [d for d in prefs.devices if d.type == 'CPU']


def _gpu_devices(prefs, gpu_name):
    """First backend that has a GPU; `gpu_name` keeps only matching names."""
    needle = (gpu_name or "").lower()
    for kind in GPU_ORDER:
        devices = _devices_of(prefs, kind)
        if needle:
            devices = [d for d in devices if needle in d.name.lower()]
        if devices:
            return kind, devices
    return None, []


def _apply_hiprt(prefs, hiprt):
    """Set and report `use_hiprt`; a missing property means it cannot be on."""
    if not hasattr(prefs, "use_hiprt"):
        if hiprt:
            print("WARNING HIPRT property missing", flush=True)
        print("HIPRT=off", flush=True)
        return False
    prefs.use_hiprt = bool(hiprt)
    print("HIPRT=%s" % ("on" if hiprt else "off"), flush=True)
    return bool(hiprt)


def select_device(scene, want='auto', gpu_name=None, hiprt=False):
    """Pick the fastest available Cycles device and switch the scene to it.

    want: 'auto' -> first usable GPU backend, CPU fallback
          'gpu'  -> first usable GPU backend, raise when there is none
          'cpu'  -> CPU only
    gpu_name: optional case-insensitive substring; only GPU devices whose name
          contains it are enabled, and a run that matches none raises.
    hiprt:    optional; sets Cycles `prefs.use_hiprt` when the property exists.
    Returns the chosen type ('HIP', 'CPU', ...).  Always prints `HIPRT=on|off`
    and one `DEVICE type=<...> names=<...> enabled=<...>` line.
    """
    if want not in ('auto', 'gpu', 'cpu'):
        raise ValueError("want must be auto, gpu or cpu, got %r" % (want,))
    prefs = _prefs()
    _apply_hiprt(prefs, hiprt)

    if want != 'cpu':
        kind, devices = _gpu_devices(prefs, gpu_name)
        if devices:
            _use_only(prefs, devices)
            scene.cycles.device = 'GPU'
            print("DEVICE type=%s names=%s enabled=%s" % (
                kind, _names(devices), _enabled_names(prefs)), flush=True)
            return kind
        if gpu_name:
            print("DEVICE type=NONE names=", flush=True)
            raise RuntimeError("no GPU device name contains %r" % (gpu_name,))
        if want == 'gpu':
            print("DEVICE type=NONE names=", flush=True)
            raise RuntimeError("no GPU device found for backends %s" % (GPU_ORDER,))
        print("WARNING DEVICE no GPU, baking on CPU", flush=True)

    # CPU: make sure no GPU is enabled, then use every CPU device Cycles lists.
    try:
        prefs.get_devices()
    except (TypeError, ValueError):
        pass
    cpus = _cpu_devices(prefs)
    if cpus:
        _use_only(prefs, cpus)
    scene.cycles.device = 'CPU'
    print("DEVICE type=CPU names=%s enabled=%s" % (
        _names(cpus), _enabled_names(prefs)), flush=True)
    return 'CPU'
