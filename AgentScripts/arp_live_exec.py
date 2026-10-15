"""Execute inside the RUNNING Blender GUI session.

Serves one Python snippet at a time over a localhost socket so an external agent can inspect and
drive the live session - the only way to see unsaved scene state.

WHY A SOCKET. The MCP Blender addon (uvx blender-mcp) has its own command queue drained by a Blender
timer, and scripts/BlenderMcp.ps1 records that it never drains headlessly. A plain socket is the
minimum mechanism that works with the GUI already open, and it leaves no addon to uninstall.

SAFETY. The listener is bound to 127.0.0.1 only, accepts one connection at a time, and executes
whatever code it is handed - it is a development tool, not a hardened service. It is removed from
the session when the calling script asks it to stop, and it dies with Blender.

Usage: blender -b --python arp_live_exec.py -- <stop|port> [seconds]
  <stop>      remove a running listener and exit
  <port>      install the listener (default 51999) and pump it for N seconds (0 = until Blender exits)
"""
import io
import json
import socket
import sys
import threading
import time
import traceback

import bpy

# bpy.app is a frozen type - it has no __dict__, so custom attributes raise AttributeError.
# A module-level registry is the supported place for this.
_LISTENERS = {}


def _handle_client(conn):
    """Read one JSON request, exec its code, write one JSON reply."""
    buffer = bytearray()
    try:
        while True:
            block = conn.recv(65536)
            if not block:
                break
            buffer.extend(block)
        request = json.loads(buffer.decode("utf-8"))
        code = request["code"]

        out, err = io.StringIO(), io.StringIO()
        result = None
        old_out, old_err = sys.stdout, sys.stderr
        sys.stdout, sys.stderr = out, err
        try:
            namespace = {"__name__": "__arp_live__", "bpy": bpy}
            exec(compile(code, "<arp_live>", "exec"), namespace)
            result = namespace.get("RESULT")
            if result is not None and not isinstance(result, (str, int, float, bool, list, dict)):
                result = repr(result)
        except Exception:
            err.write(traceback.format_exc())
        finally:
            sys.stdout, sys.stderr = old_out, old_err

        reply = json.dumps({"stdout": out.getvalue(), "stderr": err.getvalue(), "result": result})
        conn.sendall(reply.encode("utf-8"))
    except Exception:
        try:
            conn.sendall(json.dumps({"stdout": "", "stderr": traceback.format_exc()}).encode("utf-8"))
        except Exception:
            pass
    finally:
        conn.close()


def install(port):
    stop()
    server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    server.bind(("127.0.0.1", port))
    server.listen(4)
    server.settimeout(0.5)

    state = {"running": True, "server": server}
    _LISTENERS[port] = state

    def pump():
        while state["running"]:
            try:
                conn, _addr = server.accept()
            except socket.timeout:
                continue
            except OSError:
                break
            _handle_client(conn)
        try:
            server.close()
        except Exception:
            pass

    threading.Thread(target=pump, daemon=True).start()
    print("ARP_LIVE_LISTENER_INSTALLED port=%d" % port)
    return state


def stop():
    if not _LISTENERS:
        print("ARP_LIVE_LISTENER_NOT_RUNNING")
        return
    for port in list(_LISTENERS):
        state = _LISTENERS.pop(port)
        state["running"] = False
        try:
            state["server"].close()
        except Exception:
            pass
    print("ARP_LIVE_LISTENER_STOPPED")


def main():
    argv = sys.argv
    args = argv[argv.index("--") + 1:] if "--" in argv else []
    if not args or args[0] == "stop":
        stop()
        return

    port = int(args[0])
    seconds = float(args[1]) if len(args) > 1 else 3600.0
    install(port)
    if seconds <= 0:
        return
    # Keep the operator alive; the accept loop runs on its own daemon thread.
    deadline = time.time() + seconds
    while time.time() < deadline:
        time.sleep(0.25)
    print("ARP_LIVE_EXEC_TIMEOUT_EXIT")


main()
