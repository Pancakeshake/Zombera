#!/usr/bin/env python
"""Minimal client for the blender-mcp addon socket (default 127.0.0.1:9876).

The DSH session has no `mcp__blender__*` tools registered, so this speaks the
addon's JSON-over-TCP protocol directly.

Usage:
    python blender_mcp_client.py ping
    python blender_mcp_client.py scene_info
    python blender_mcp_client.py exec --file path/to/code.py
    python blender_mcp_client.py exec --code "print('hi')"
"""

import argparse
import json
import socket
import sys

HOST = "127.0.0.1"
PORT = 9876


def send_command(command, host=HOST, port=PORT, timeout=600):
    """Send one JSON command, return the decoded JSON response."""
    payload = json.dumps(command).encode("utf-8")
    with socket.create_connection((host, port), timeout=timeout) as sock:
        sock.sendall(payload)
        sock.settimeout(timeout)
        chunks = []
        while True:
            data = sock.recv(1 << 16)
            if not data:
                break
            chunks.append(data)
            blob = b"".join(chunks)
            try:
                return json.loads(blob.decode("utf-8"))
            except (json.JSONDecodeError, UnicodeDecodeError):
                continue
    blob = b"".join(chunks)
    if not blob:
        raise RuntimeError("empty response from Blender (socket closed)")
    return json.loads(blob.decode("utf-8", errors="replace"))


def execute(code, host=HOST, port=PORT):
    return send_command({"type": "execute_code", "params": {"code": code}},
                        host=host, port=port)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--host", default=HOST)
    ap.add_argument("--port", type=int, default=PORT)
    sub = ap.add_subparsers(dest="cmd", required=True)

    sub.add_parser("ping")
    sub.add_parser("scene_info")
    sub.add_parser("object_info").add_argument("name")

    p_exec = sub.add_parser("exec")
    g = p_exec.add_mutually_exclusive_group(required=True)
    g.add_argument("--file")
    g.add_argument("--code")

    args = ap.parse_args()

    if args.cmd == "ping":
        cmd = {"type": "get_scene_info", "params": {}}
    elif args.cmd == "scene_info":
        cmd = {"type": "get_scene_info", "params": {}}
    elif args.cmd == "object_info":
        cmd = {"type": "get_object_info", "params": {"object_name": args.name}}
    else:
        code = args.code
        if args.file:
            with open(args.file, "r", encoding="utf-8") as fh:
                code = fh.read()
        cmd = {"type": "execute_code", "params": {"code": code}}

    try:
        resp = send_command(cmd, host=args.host, port=args.port)
    except Exception as exc:  # noqa: BLE001 - surface any transport failure plainly
        print("CONNECT-FAIL: %s: %s" % (type(exc).__name__, exc), file=sys.stderr)
        return 2

    print(json.dumps(resp, indent=2, ensure_ascii=False, default=str))
    return 0 if resp.get("status") == "success" else 1


if __name__ == "__main__":
    sys.exit(main())
