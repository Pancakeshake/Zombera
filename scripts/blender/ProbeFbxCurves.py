"""
Reads a binary FBX without Blender and reports whether its animation curves move, per take.

WHY: Blender's exporter bakes by evaluating the pose, so an armature left at pose_position REST writes
every curve flat. Re-import looks fine and frame ranges read correctly; only the key values tell.

Run: python scripts/blender/ProbeFbxCurves.py <file.fbx> [--sheets <dir with _clip_*.png>]
Exit 1 when no curve moves.
"""
import struct, zlib, sys, collections
b = open(sys.argv[1], 'rb').read()
ver = struct.unpack('<I', b[23:27])[0]
wide = ver >= 7500
hdr = '<QQQB' if wide else '<IIIB'
hs = struct.calcsize(hdr)
def prop(p):
    t = chr(b[p]); p += 1
    fix = {'Y':('<h',2),'C':('<B',1),'I':('<i',4),'F':('<f',4),'D':('<d',8),'L':('<q',8)}
    if t in fix:
        f, n = fix[t]; return struct.unpack_from(f, b, p)[0], p+n
    if t in 'SR':
        n = struct.unpack_from('<I', b, p)[0]; return b[p+4:p+4+n], p+4+n
    if t in 'fdlib':
        l, e, c = struct.unpack_from('<III', b, p); p += 12
        d = b[p:p+c]; p += c
        if e: d = zlib.decompress(d)
        code = {'f':'f','d':'d','l':'q','i':'i','b':'b'}[t]
        return struct.unpack('<%d%s' % (l, code), d), p
    raise ValueError(t)
def node(p):
    end, n, plen, nl = struct.unpack_from(hdr, b, p); p += hs
    if end == 0: return None, p
    name = b[p:p+nl].decode('latin1'); p += nl
    props = []
    for _ in range(n):
        v, p = prop(p); props.append(v)
    kids = []
    while p < end:
        k, p2 = node(p)
        if k is None: p = p2; break
        kids.append(k); p = p2
    return (name, props, kids), end
p = 27
top = []
while p < len(b) - 200:
    k, p2 = node(p)
    if k is None: break
    top.append(k); p = p2
objs = next(k for k in top if k[0] == 'Objects')
curves = [o for o in objs[2] if o[0] == 'AnimationCurve']
stacks = [o for o in objs[2] if o[0] == 'AnimationStack']
layers = [o for o in objs[2] if o[0] == 'AnimationLayer']
print('stacks', [s[1][1].split(b'\x00')[0].decode() for s in stacks], 'layers', len(layers), 'curves', len(curves))
moving = 0; keys = []
for c in curves:
    v = next(k for k in c[2] if k[0] == 'KeyValueFloat')[1][0]
    keys.append(len(v))
    if max(v) - min(v) > 1e-3: moving += 1
print('curves moving', moving, 'of', len(curves), 'keycounts', collections.Counter(keys).most_common(6))
if moving == 0:
    print('FAIL: no animation curve moves')
if '--sheets' in sys.argv:
    from PIL import Image
    import glob, os
    folder = sys.argv[sys.argv.index('--sheets') + 1]
    for gait in ('Idle', 'Walk', 'Trot', 'Canter', 'Gallop'):
        frames = [Image.open(f).convert('RGB') for f in sorted(glob.glob(os.path.join(folder, '_clip_%s_*.png' % gait)))]
        if not frames:
            continue
        cell_w, cell_h = 480, int(frames[0].height * 480 / frames[0].width)
        rows = (len(frames) + 3) // 4
        sheet = Image.new('RGB', (4 * cell_w, rows * cell_h))
        for i, frame in enumerate(frames):
            sheet.paste(frame.resize((cell_w, cell_h)), ((i % 4) * cell_w, (i // 4) * cell_h))
        sheet.save(os.path.join(folder, 'sheet_%s.png' % gait))
        print('sheet', gait, 'frames', len(frames), 'distinct', len(set(f.tobytes() for f in frames)))
sys.exit(0 if moving else 1)
