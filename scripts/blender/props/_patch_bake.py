p = "pb_bake.py"
s = open(p).read()
s = s.replace('    _save(atlas["imgs"]["basecolor"][0],',
              '    fill_black(atlas["imgs"]["basecolor"][0])\n'
              '    _save(atlas["imgs"]["basecolor"][0],')
open(p, "w").write(s)
