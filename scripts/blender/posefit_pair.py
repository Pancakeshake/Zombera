"""Stack the qr row of the first sheet over chosen candidate rows of probe_pose_fit sheets.

python -I posefit_pair.py OUT.png SHEET.png ROW_INDEX [SHEET.png ROW_INDEX ...]   (rows are 360 px; row 0 is qr)
"""
import sys

from PIL import Image

ROW = 360


def stack(picks):
    first = picks[0][0]
    out = Image.new(first.mode, (first.width, (len(picks) + 1) * ROW))
    out.paste(first.crop((0, 0, first.width, ROW)), (0, 0))
    for slot, (sheet, index) in enumerate(picks, 1):
        assert sheet.height % ROW == 0 and 0 < index < sheet.height // ROW, (sheet.size, index)
        out.paste(sheet.crop((0, index * ROW, sheet.width, (index + 1) * ROW)), (0, slot * ROW))
    return out


if __name__ == "__main__":
    args = sys.argv[2:]
    stack([(Image.open(args[i]), int(args[i + 1])) for i in range(0, len(args), 2)]).save(sys.argv[1])
