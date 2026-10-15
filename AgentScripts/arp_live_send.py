"""Send a Python snippet to the RUNNING Blender GUI and print the reply.

Why a socket and not `blender --background`: the user has Weapons.blend open in a GUI session.
Running a second headless Blender against the same file would not see unsaved state (the zombies
collection may only exist in memory), and saving from a second process would clobber the user's work.
Executing inside the live session is the only way to observe the real scene.

Usage: python arp_live_send.py <snippet.py> [port]
"""
import json
import os
import socket
import sys
import time

PORT = int(sys.argv[2]) if len(sys.argv) > 2 else 51999


def main():
    snippet_path = sys.argv[1]
    with open(snippet_path, "r", encoding="utf-8") as handle:
        code = handle.read()

    sock = socket.create_connection(("127.0.0.1", PORT), timeout=300)
    sock.settimeout(300)
    sock.sendall(json.dumps({"code": code}).encode("utf-8"))
    sock.shutdown(socket.SHUT_WR)

    chunks = []
    while True:
        block = sock.recv(65536)
        if not block:
            break
        chunks.append(block)
    sock.close()

    raw = b"".join(chunks).decode("utf-8", errors="replace")
    try:
        payload = json.loads(raw)
    except json.JSONDecodeError:
        print("RAW_REPLY", raw[:4000])
        return

    print("--- STDOUT ---")
    print(payload.get("stdout", ""))
    if payload.get("stderr"):
        print("--- STDERR ---")
        print(payload["stderr"])
    print("--- RESULT ---", payload.get("result"))


main()
