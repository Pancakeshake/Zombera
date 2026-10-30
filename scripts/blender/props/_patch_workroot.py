p = "run_convert.py"
s = open(p).read()
s = s.replace('''    ap.add_argument("--pilot-list", default=os.path.join(PILOT, "pilot-list.csv"))''',
'''    ap.add_argument("--pilot-list", default=os.path.join(PILOT, "pilot-list.csv"))
    ap.add_argument("--work-root", default=os.path.join(PILOT, "work"))''')
s = s.replace('work = os.path.join(PILOT, "work", stem, strategy)', 'work = os.path.join(args.work_root, stem, strategy)')
s = s.replace('pwork = os.path.join(PILOT, "work", stem, "proxy")', 'pwork = os.path.join(args.work_root, stem, "proxy")')
open(p, "w").write(s)
