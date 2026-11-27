"""Unity diagnostics bridge: play-test artifacts + live editor state -> one bounded packet ->
DeepSeek -> a compact answer Claude can read cheaply. See docs/unity-diag-bridge.md.

    python scripts/agents/unity_diag.py collect [--run <runId>|latest] [--arm baseline] [--probe <name>]
    python scripts/agents/unity_diag.py analyze [--run <runId>|latest] [same options]
    python scripts/agents/unity_diag.py compare <runA[,runA2]> <runB[,runB2]> [--analyze]
    python scripts/agents/unity_diag.py player [--build] [--run] [--run-seconds 20] [--analyze]
    python scripts/agents/unity_diag.py sceneview [--capture] [--analyze]

stdout is the markdown summary (plus the analysis); the full packet is written to
artifacts/unity-diag/<runId>/ (or artifacts/unity-diag/compare-<stamp>/).
Exit codes: 0 ok, 1 analysis failed, 2 bad input / missing run, 3 live step failed.
"""

import argparse
import json
import os
import sys
from datetime import datetime

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import unity_diag_compare as compare_mod  # noqa: E402
import unity_diag_deepseek as deepseek  # noqa: E402
import unity_diag_live as live  # noqa: E402
import unity_diag_packet as packet_mod  # noqa: E402
import unity_diag_player as player_mod  # noqa: E402
import unity_diag_sceneview as sceneview_mod  # noqa: E402

DEFAULT_PROJECT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))


def out_root(project):
    path = os.path.join(project, "artifacts", "unity-diag")
    os.makedirs(path, exist_ok=True)
    return path


def write(path, text):
    with open(path, "w", encoding="utf-8") as handle:
        handle.write(text)


def live_sections(args, run_id, out_dir):
    """Everything that needs the Editor (or the machine), each degrading on its own."""
    status = live.editor_status(args.project)
    sections = {"editorStatus": status}
    if status.get("available"):
        cursor = os.path.join(out_root(args.project), "console-cursor.txt")
        sections["consoleSinceCursor"] = live.console_since_cursor(args.project, cursor)
    else:
        sections["consoleSinceCursor"] = live.unavailable("editor not running")
    sections["editorLog"] = live.editor_log_problems(run_id)
    sections["build"] = live.build_report(args.project)
    sections["lastJob"] = live.last_job(args.project)
    queued = None
    if args.probe:
        if not status.get("available"):
            raise RuntimeError("--probe needs a running editor")
        queued = live.queue_probe(args.project, args.probe, out_dir, args.probe_timeout)
    sections["probes"] = live.probes(args.project, queued)
    return sections


def collect(args):
    if args.arm:
        print("arming a {} play-test run; waiting on the filesystem...".format(args.arm), file=sys.stderr)
        run_id = live.arm_and_wait(args.project, args.arm, args.run_timeout)
    elif args.run in (None, "", "latest"):
        run_id = packet_mod.latest_run_id(args.project)
    else:
        run_id = args.run
    out_dir = os.path.join(out_root(args.project), run_id)
    os.makedirs(out_dir, exist_ok=True)
    started = None if args.no_live else live.editor_started_utc(args.project)
    packet = packet_mod.build_run_packet(args.project, run_id, started, args.top_markers)
    if not args.no_live:
        packet["live"] = live_sections(args, run_id, out_dir)
    text = json.dumps(packet, indent=1)
    write(os.path.join(out_dir, "packet.json"), text)
    markdown = packet_mod.render_markdown(packet) + render_live(packet.get("live"))
    write(os.path.join(out_dir, "packet.md"), markdown)
    print("packet {} bytes -> {}".format(len(text), out_dir), file=sys.stderr)
    return packet, markdown, out_dir


def render_live(sections):
    if not sections:
        return ""
    lines = ["", "## Live"]
    status = sections["editorStatus"]
    lines.append("editor: " + ("running " + json.dumps(status.get("instances")) if status.get("available")
                               else "unavailable (" + str(status.get("reason")) + ")"))
    console = sections["consoleSinceCursor"]
    if console.get("available"):
        lines.append("console since cursor {}->{}: {} entries, compilationFailed={}".format(
            console["cursorFrom"], console["cursorTo"], console["entries"], console.get("compilationFailed")))
        lines += ["- [{} x{}] {}".format(e["level"], e["count"], e["text"][:140]) for e in console["top"][:5]]
    log = sections["editorLog"]
    lines.append("Editor.log: " + ("{} problem lines, {} distinct ({})".format(log["problemLines"], log["distinct"], log["scope"])
                                   if log.get("available") else "unavailable (" + log["reason"] + ")"))
    build = sections["build"]
    if build.get("available"):
        lines.append("last build {}: result={} {}s errors={} warnings={}".format(
            build.get("buildId"), build.get("result"), build.get("buildSeconds"), build.get("totalErrors"), build.get("totalWarnings")))
    job = sections["lastJob"]
    if job.get("available"):
        lines.append("last job '{}': ok={} {}".format(job.get("job"), job.get("ok"), job.get("error") or ""))
    probes = sections["probes"]
    if probes.get("available"):
        lines.append("recent probes: " + ", ".join(p["probe"] for p in probes["recent"]))
        if probes.get("output"):
            lines += ["    " + line for line in probes["output"][:15]]
    return "\n".join(lines) + "\n"


def run_analysis(args, packet, markdown, out_dir, kind, context="editor"):
    print("handing the packet to DeepSeek (cap {}s)...".format(args.timeout), file=sys.stderr)
    result = deepseek.analyze(args.project, packet, out_dir, kind, args.timeout, args.permission, context)
    write(os.path.join(out_dir, "analysis.json"), json.dumps(result, indent=1))
    combined = markdown + deepseek.render_markdown(result)
    write(os.path.join(out_dir, "analysis.md"), combined)
    return result, combined


def cmd_collect(args):
    _packet, markdown, out_dir = collect(args)
    print(markdown + "\npacket: " + os.path.join(out_dir, "packet.json"))
    return 0


def cmd_analyze(args):
    packet, markdown, out_dir = collect(args)
    result, combined = run_analysis(args, packet, markdown, out_dir, "single run")
    print(combined + "\nanalysis: " + os.path.join(out_dir, "analysis.json"))
    return 0 if result.get("analysis") else 1


def cmd_compare(args):
    ids_a = [r for r in args.run_a.split(",") if r]
    ids_b = [r for r in args.run_b.split(",") if r]
    started = live.editor_started_utc(args.project)
    packets_a = [packet_mod.build_run_packet(args.project, r, started, args.top_markers) for r in ids_a]
    packets_b = [packet_mod.build_run_packet(args.project, r, started, args.top_markers) for r in ids_b]
    result = compare_mod.compare(packets_a, packets_b)
    out_dir = os.path.join(out_root(args.project), "compare-" + datetime.now().strftime("%Y%m%d-%H%M%S"))
    os.makedirs(out_dir, exist_ok=True)
    write(os.path.join(out_dir, "compare.json"), json.dumps(result, indent=1))
    markdown = compare_mod.render_markdown(result)
    write(os.path.join(out_dir, "compare.md"), markdown)
    if args.analyze:
        result, markdown = run_analysis(args, result, markdown, out_dir, "A/B comparison")
        print(markdown + "\nanalysis: " + os.path.join(out_dir, "analysis.json"))
        return 0 if result.get("analysis") else 1
    print(markdown + "\ncompare: " + os.path.join(out_dir, "compare.json"))
    return 0


def finish(args, packet, markdown, out_dir, kind, context, stem):
    write(os.path.join(out_dir, stem + ".json"), json.dumps(packet, indent=1))
    write(os.path.join(out_dir, stem + ".md"), markdown)
    if args.analyze:
        result, markdown = run_analysis(args, packet, markdown, out_dir, kind, context)
        print(markdown + "\nanalysis: " + os.path.join(out_dir, "analysis.json"))
        return 0 if result.get("analysis") else 1
    print(markdown + "\n{}: {}".format(stem, os.path.join(out_dir, stem + ".json")))
    return 0


def require_editor(project):
    status = live.editor_status(project)
    if not status.get("available"):
        raise RuntimeError("this step needs a running editor: " + str(status.get("reason")))


def cmd_player(args):
    options = {"runSeconds": args.run_seconds, "profiler": args.profiler, "probe": args.player_probe or None}
    log_path = args.log or os.path.join(args.project, "artifacts", "build", "player", "player.log")
    if args.build:
        require_editor(args.project)
        print("queueing a development build (137-212 s); do not edit .cs files until it finishes...", file=sys.stderr)
        build = player_mod.queue_build(args.project, args.build_timeout)
        print("build {} result={} {}s".format(build.get("buildId"), build.get("result"), build.get("buildSeconds")), file=sys.stderr)
        options["firstRunOfBuild"] = True
    if args.build or args.run:
        print("launching the player through Explorer for {} s of sampling...".format(args.run_seconds), file=sys.stderr)
        log_path = player_mod.run_player(args.project, args.run_seconds, args.profiler, args.player_probe, args.player_timeout)
    out_dir = player_mod.archive_log(args.project, log_path, out_root(args.project))
    packet = player_mod.build_player_packet(args.project, os.path.join(out_dir, "player.log"), options)
    return finish(args, packet, player_mod.render_markdown(packet), out_dir, "development build player run", "player", "packet")


def cmd_sceneview(args):
    require_editor(args.project)
    out_dir = os.path.join(out_root(args.project), "sceneview-" + datetime.now().strftime("%Y%m%d-%H%M%S"))
    os.makedirs(out_dir, exist_ok=True)
    packet = sceneview_mod.build_sceneview_packet(args.project, out_root(args.project), out_dir, args.capture, args.focus)
    return finish(args, packet, sceneview_mod.render_markdown(packet), out_dir, "edit-mode Scene View", "sceneview", "packet")


def add_common(parser):
    parser.add_argument("--project", default=DEFAULT_PROJECT)
    parser.add_argument("--top-markers", type=int, default=12)
    parser.add_argument("--timeout", type=int, default=420, help="DeepSeek cap, seconds")
    parser.add_argument("--permission", default="read-only",
                        choices=["read-only", "workspace-write", "danger-full-access"])


def add_collect_options(parser):
    parser.add_argument("--run", default="latest", help="runId under artifacts/playtest, or 'latest'")
    parser.add_argument("--arm", choices=["baseline", "perftrace", "deepcapture"],
                        help="arm a NEW play-test run first (check no one else is measuring)")
    parser.add_argument("--run-timeout", type=int, default=600, help="Wait-PlayTestRun cap, seconds")
    parser.add_argument("--probe", help="queue a registered WorldProbeCatalog probe and include its output")
    parser.add_argument("--probe-timeout", type=int, default=300)
    parser.add_argument("--no-live", action="store_true", help="artifacts only; never contact Unity")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)
    for name, func in (("collect", cmd_collect), ("analyze", cmd_analyze)):
        p = sub.add_parser(name)
        add_common(p)
        add_collect_options(p)
        p.set_defaults(func=func)
    p = sub.add_parser("compare")
    add_common(p)
    p.add_argument("run_a", help="A run id(s), comma-separated")
    p.add_argument("run_b", help="B run id(s), comma-separated")
    p.add_argument("--analyze", action="store_true", help="also hand the comparison to DeepSeek")
    p.set_defaults(func=cmd_compare)
    p = sub.add_parser("player", help="development build: parse, or --build/--run first")
    add_common(p)
    p.add_argument("--build", action="store_true", help="queue DevelopmentBuild first (then runs the player)")
    p.add_argument("--run", action="store_true", help="run the existing build through Run-BuiltPlayer.ps1")
    p.add_argument("--run-seconds", type=int, default=20)
    p.add_argument("--profiler", action="store_true", help="pass -profiler-enable (read ratios, not absolutes)")
    p.add_argument("--player-probe", choices=["noscene", "nosunshadow", "nodetails"])
    p.add_argument("--log", help="parse this player.log instead of artifacts/build/player/player.log")
    p.add_argument("--build-timeout", type=int, default=600)
    p.add_argument("--player-timeout", type=int, default=900)
    p.add_argument("--analyze", action="store_true")
    p.set_defaults(func=cmd_player)
    p = sub.add_parser("sceneview", help="edit-mode Scene View census, optional profiled capture")
    add_common(p)
    p.add_argument("--capture", action="store_true", help="8 s editor-profiler capture with forced repaints")
    p.add_argument("--focus", default="SceneView", help="marker substring the resident dump expands")
    p.add_argument("--analyze", action="store_true")
    p.set_defaults(func=cmd_sceneview)
    args = parser.parse_args(argv)
    try:
        return args.func(args)
    except FileNotFoundError as error:
        print("unity-diag: " + str(error), file=sys.stderr)
        return 2
    except (RuntimeError, ValueError) as error:
        print("unity-diag: " + str(error), file=sys.stderr)
        return 3


if __name__ == "__main__":
    sys.exit(main())
