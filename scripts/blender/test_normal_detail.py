"""Regression test for normal_detail's island filter. Needs numpy, not a mesh.

Measured on Plaid_Jacket (build 236): covered texels came out exactly (255,128,128) and (0,128,128), which render as black shards.
Two neighbouring islands whose padded blur boxes overlap: the later island's result must not wipe the earlier island's low-frequency
normal, and a texel with no low-frequency normal must stay flat rather than become a sideways axis.

Run: blender --background --factory-startup --python scripts/blender/test_normal_detail.py
"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import normal_detail as nd


def encode(n):
    return np.round((n + 1.0) * 0.5 * 255).astype(int)


def sideways(n, where):
    rgb = encode(n)[where]
    return int((((rgb[:, 0] >= 254) | (rgb[:, 0] <= 1)) & (np.abs(rgb[:, 1] - 128) <= 1) & (np.abs(rgb[:, 2] - 128) <= 1)).sum())


def two_islands():
    labels = np.full((64, 64), -1, dtype=np.int32)
    labels[8:56, 6:28] = 0
    labels[8:56, 36:58] = 1
    n = np.zeros((64, 64, 3), dtype=np.float32)
    n[:, :] = (0.0, 0.0, 1.0)
    # Slight relief so the rotation has something to keep.
    n[20:30, 10:20] = (0.2, 0.0, 0.98)
    n /= np.linalg.norm(n, axis=2, keepdims=True)
    return n, labels


def test_overlapping_boxes_keep_low_frequency():
    n, labels = two_islands()
    valid = labels >= 0
    low = nd.low_frequency(n, valid, labels, nd.DETAIL_RADIUS)
    missing = int((np.linalg.norm(low, axis=2)[valid] < 1e-6).sum())
    assert missing == 0, "%d valid texels lost their low-frequency normal" % missing


def test_no_sideways_axis_from_the_filter():
    n, labels = two_islands()
    valid = labels >= 0
    low = nd.low_frequency(n, valid, labels, nd.DETAIL_RADIUS)
    detail = nd.reorient_to_detail(n, low, valid)
    count = sideways(detail, valid)
    assert count == 0, "%d covered texels became a sideways axis" % count


def test_missing_low_frequency_stays_flat():
    n, labels = two_islands()
    valid = labels >= 0
    detail = nd.reorient_to_detail(n, np.zeros_like(n), valid)
    assert sideways(detail, valid) == 0, "a texel with no low-frequency normal became a sideways axis"
    assert float(detail[valid][:, 2].min()) > 0.99, "a texel with no low-frequency normal is not flat"


failed = 0
for test in (test_overlapping_boxes_keep_low_frequency, test_no_sideways_axis_from_the_filter, test_missing_low_frequency_stays_flat):
    try:
        test()
        print("PASS", test.__name__, flush=True)
    except AssertionError as error:
        failed += 1
        print("FAIL", test.__name__, error, flush=True)
print("NORMAL_DETAIL_TEST failed=%d" % failed, flush=True)
