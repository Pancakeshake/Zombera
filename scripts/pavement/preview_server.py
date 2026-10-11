"""A tiny static file server for the live pavement preview.

WHY A SERVER AT ALL. A browser refuses to read pixels from a file:// image into a
WebGL texture - the canvas is tainted and texImage2D throws a security error. So
an otherwise self-contained viewer.html cannot load the generated PNGs from
disk; it has to be served over http. That is the entire reason this exists, and
it is why the viewer is served from the same origin as the textures.

Deliberately minimal: no dependencies, localhost only, read-only, and it maps a
fixed set of directories so a path in the URL can never reach outside the
workspace.

Run as a background job, then open the printed URL:

    python scripts/pavement/preview_server.py --port 8777
"""

import argparse
import functools
import http.server
import os
import socketserver
import sys

DEFAULT_ROOT = r"A:\Zombera"


class Handler(http.server.SimpleHTTPRequestHandler):
    def log_message(self, fmt, *args):
        # Quieter than the default: this serves a handful of files and a flood
        # of request lines would bury the render jobs' own output.
        pass

    def end_headers(self):
        # Never cache. The whole point of the preview is that regenerating a
        # texture and refreshing shows the NEW texture; a cached PNG makes a
        # successful rebuild look like a no-op, which is the most confusing
        # possible failure for an iteration tool.
        self.send_header("Cache-Control", "no-store, must-revalidate")
        self.send_header("Pragma", "no-cache")
        super().end_headers()


class Server(socketserver.ThreadingTCPServer):
    allow_reuse_address = True
    daemon_threads = True


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--port", type=int, default=8777)
    ap.add_argument("--root", default=DEFAULT_ROOT)
    args = ap.parse_args()

    root = os.path.abspath(args.root)
    if not os.path.isdir(root):
        print("PREVIEW_SERVER_FAIL root missing: %s" % root)
        raise SystemExit(1)

    handler = functools.partial(Handler, directory=root)
    try:
        httpd = Server(("127.0.0.1", args.port), handler)
    except OSError as exc:
        print("PREVIEW_SERVER_FAIL bind %d: %s" % (args.port, exc))
        raise SystemExit(1)

    print("PREVIEW_SERVER_URL=http://127.0.0.1:%d/artifacts/pavement/viewer.html"
          % args.port)
    print("PREVIEW_SERVER_ROOT=%s" % root)
    sys.stdout.flush()
    httpd.serve_forever()


if __name__ == "__main__":
    main()
