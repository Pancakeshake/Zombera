"""A10 rate gate from probe_pose_fit logs, read with regexes from the raw text.

python -I rate_gate.py probe-a.log [probe-b.log ...]
A candidate row passes when, in every pose, verts-inside/vert and faces-through/face are at or below the
QR row and its max depth is at most QR + 5 mm.
"""
import re
import sys

INFO = re.compile(r'ROWINFO (\S+) .*?"verts": (\d+), "faces": (\d+)')
FACES = re.compile(r"ROW (\S+)\s+(\S+)\s+faces_in=(\d+) face_max=([\d.]+)mm")
INSIDE = re.compile(r"ROW (\S+)\s+(\S+)\s+inside=(\d+) max=([\d.]+)mm .*?spread=([\d.]+)")
DEPTH_SLACK_MM = 5.0


def rows(text):
    info = {m[1]: (int(m[2]), int(m[3])) for m in INFO.finditer(text)}
    out = {}
    for m in FACES.finditer(text):
        out.setdefault(m[1], {}).setdefault(m[2], {}).update(faces=int(m[3]), face_max=float(m[4]))
    for m in INSIDE.finditer(text):
        out.setdefault(m[1], {}).setdefault(m[2], {}).update(inside=int(m[3]), inside_max=float(m[4]), spread=float(m[5]))
    for label, poses in out.items():
        verts, faces = info[label]
        for p in poses.values():
            p["inside_rate"], p["faces_rate"] = p["inside"] / verts, p["faces"] / faces
            p["depth"] = max(p["inside_max"], p["face_max"])
    return out


def gate(table):
    qr = table["qr"]
    verdict = {}
    for label, poses in table.items():
        if label in ("qr", "shipped"):
            continue
        fails = [pose for pose, p in poses.items()
                 if p["inside_rate"] > qr[pose]["inside_rate"] or p["faces_rate"] > qr[pose]["faces_rate"]
                 or p["depth"] > qr[pose]["depth"] + DEPTH_SLACK_MM]
        verdict[label] = "PASS" if not fails else "FAIL " + ",".join(fails)
    return verdict


def main():
    for path in sys.argv[1:]:
        table = rows(open(path, encoding="utf-8", errors="replace").read())
        verdict = gate(table)
        for label, poses in table.items():
            if label == "shipped":
                continue
            cells = " | ".join("%s %.3f/%.3f/%.1f x%.1f" % (pose[:6], p["inside_rate"], p["faces_rate"], p["depth"], p["spread"])
                               for pose, p in poses.items())
            print("%-22s %-6s %s %s" % (path.rsplit("/", 1)[-1][:22], label, cells, verdict.get(label, "")))


def self_check():
    log = ('ROWINFO qr {"verts": 10, "faces": 10}\nROWINFO c {"verts": 10, "faces": 10}\n'
           "ROW qr  squat  faces_in=2 face_max=10.0mm\nROW qr  squat  inside=2 max=10.0mm x spread=1.00\n"
           "ROW c   squat  faces_in=1 face_max=16.0mm\nROW c   squat  inside=1 max=9.0mm x spread=1.00\n")
    assert gate(rows(log)) == {"c": "FAIL squat"}
    assert gate(rows(log.replace("16.0", "15.0"))) == {"c": "PASS"}
    print("SELF_CHECK ok=True")


if __name__ == "__main__":
    self_check() if sys.argv[1:] == ["--self-check"] else main()
