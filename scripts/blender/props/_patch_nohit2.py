p = "pb_bake.py"
s = open(p).read()
old = '''    if img is None or low.data.attributes.get("pb_kind") is None:
        return {}
    from pb_proxy import KIND_NAMES'''
new = '''    if img is None:
        return {}
    from pb_proxy import KIND_NAMES'''
assert old in s
s = s.replace(old, new)
old2 = '''    ids = np.empty(len(low.data.polygons), dtype=np.int32)
    low.data.attributes["pb_kind"].data.foreach_get("value", ids)'''
new2 = '''    ids = np.zeros(len(low.data.polygons), dtype=np.int32)
    attr = low.data.attributes.get("pb_kind")
    if attr is not None:
        attr.data.foreach_get("value", ids)'''
assert old2 in s
s = s.replace(old2, new2)
open(p, "w").write(s)
