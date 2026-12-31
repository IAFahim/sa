import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[1]

RECORDER = r"""#!/usr/bin/env python3
import json
import os
from pathlib import Path
import re
import sys

args = sys.argv[1:]
project = Path(os.environ["SA_PROJECT"])
mode = os.environ["SA_DEMO_TEST_MODE"]
calls = Path(os.environ["SA_DEMO_TEST_CALLS"])
state_path = Path(os.environ["SA_DEMO_TEST_STATE"])
state = json.loads(state_path.read_text())
prefix = ["command", "--caller", "plugin", "--skill", "unity-cli", "--project-path",
          str(project), "--result-only"]
if args[:len(prefix)] != prefix or len(args) < len(prefix) + 3:
    sys.exit(70)
timeout = args[len(prefix)]
tail = args[len(prefix) + 1:]
if timeout not in ("--timeout=120", "--timeout=240") or Path.cwd() != project:
    sys.exit(71)

def record(kind, **extra):
    with calls.open("a", encoding="utf-8") as stream:
        stream.write(json.dumps({"args": args, "kind": kind, **extra}) + "\n")

def fail(code, message):
    print(message, file=sys.stderr)
    sys.exit(code)

def save():
    state_path.write_text(json.dumps(state), encoding="utf-8")

def telemetry():
    file = project / "Temp/sa/demo_telemetry.csv"
    file.parent.mkdir(parents=True, exist_ok=True)
    file.write_text(
        "time,mode,strength,pelvis_y,head_y,head_x,head_z,event,decision,feet,margin,distL,distR,jump,blend\n"
        "3,Standing,1,1,1.5,0,0,,0,2,0,0,0,0,0\n"
        "4,Standing,1,1,1.5,0,0,,0,2,0,0,0,0,0\n"
        "5.5,Standing,0.5,1,1.5,0.1,0,,0,2,0,0,0,0,0\n"
        "22,Limp,0.5,0.2,0.3,0.1,0,,0,0,0,0,0,0,0\n"
        "26.5,Standing,1,1,1.5,0,0,,0,2,0,0,0,2,1\n"
        "29.5,Standing,1,1,1.5,0,0,,0,2,0,0,0,0,0\n",
        encoding="utf-8")

if tail[:2] == ["scene", "open"]:
    record("scene")
    if timeout != "--timeout=120" or tail != ["scene", "open", "--path", "Assets/Scene With Spaces.unity"]:
        fail(72, "wrong scene arguments")
    state["opens"] += 1
    save()
    if state["opens"] == 1 and mode == "disconnected":
        fail(12, "Editor unavailable")
    if state["opens"] == 2 and mode == "reopen-failed":
        fail(6, "scene reopen failed")
    if state["playing"]:
        fail(6, "cannot open a scene while playing")
    print("{}")
elif tail[:2] == ["script", "eval_file"]:
    record("obsolete")
    fail(13, "unknown script eval_file")
elif tail[:2] == ["script", "eval"]:
    if len(tail) != 4 or tail[2] != "--file":
        fail(73, "expected script eval --file")
    path = Path(tail[3])
    if not path.is_absolute() or not path.is_file() or not path.is_relative_to(Path(os.environ["TMPDIR"])):
        fail(73, "expected owned temporary script file")
    code = path.read_text(encoding="utf-8")
    if "StopAfterSeconds" in code:
        record("configure", file=str(path))
        if timeout != "--timeout=120" or "30.0f" not in code or 'return "stop configured";' not in code:
            fail(73, "wrong stop time")
        if mode == "configure-failed":
            fail(6, "COMPILATION_ERROR")
        if mode == "no-demo":
            print(json.dumps("no ReactionsDemo in the open scene"))
        else:
            print(json.dumps("stop configured"))
    elif "isPaused = true" in code:
        record("pause", file=str(path))
        if timeout != "--timeout=240" or not state["playing"]:
            fail(73, "pause outside play")
        state["pauses"] += 1
        save()
        if mode == "pause-failed":
            fail(6, "RUNTIME_EXCEPTION")
        if mode == "pause-invalid":
            print(json.dumps({"result": "not paused"}))
        elif state["pauses"] == 1 and mode == "stepped":
            print(json.dumps({"result": "waiting"}))
        else:
            print(json.dumps("paused"))
    elif "world.SetTime" in code:
        match = re.search(r"i < (\d+); i\+\+", code)
        if not match or timeout != "--timeout=240" or not state["playing"]:
            fail(73, "invalid step")
        frames = int(match.group(1))
        record("step", file=str(path), frames=frames)
        state["frames"] += frames
        save()
        if mode == "step-timeout":
            fail(14, "step timed out after it may have run")
        if mode == "cleanup-failed":
            fail(6, "step runtime failure")
        if mode == "step-invalid":
            print(json.dumps({"result": "stepped=0"}))
        else:
            print(json.dumps({"result": f"stepped={frames}"}))
    else:
        fail(73, "unrecognized script file")
elif tail == ["editor.playmode", "start"]:
    record("start")
    if timeout != "--timeout=120" or state["playing"] or (project / "Temp/sa/demo_telemetry.csv").exists():
        fail(73, "start state or stale telemetry")
    state["playing"] = True
    save()
    if mode == "start-timeout":
        fail(14, "start timed out after it may have run")
    if mode in ("throttled", "configure-failed", "no-demo", "stop-failed", "reopen-failed"):
        state["playing"] = False
        save()
        telemetry()
    print("{}")
elif tail == ["editor.playmode", "stop"]:
    record("stop")
    if timeout != "--timeout=120":
        fail(73, "wrong stop timeout")
    if mode in ("stop-failed", "cleanup-failed"):
        fail(14, "stop timed out")
    state["playing"] = False
    save()
    telemetry()
    print("{}")
else:
    record("unexpected")
    fail(73, "unexpected Unity call")
"""


@unittest.skipUnless(sys.platform.startswith("linux"), "Requires Linux Unity wrapper command shape")
class DemoCheckTests(unittest.TestCase):
    def run_demo(self, mode, stepped=False):
        with tempfile.TemporaryDirectory(prefix="sa demo wrapper ") as tmp:
            root = Path(tmp).resolve()
            project = root / "mock project"
            commands = root / "commands"
            scratch = root / "scratch scripts"
            for directory in (project, commands, scratch):
                directory.mkdir()
            telemetry = project / "Temp/sa/demo_telemetry.csv"
            telemetry.parent.mkdir(parents=True)
            telemetry.write_text("stale telemetry\n", encoding="utf-8")
            calls = root / "calls.jsonl"
            state_path = root / "state.json"
            state_path.write_text(json.dumps({"playing": False, "opens": 0, "pauses": 0, "frames": 0}), encoding="utf-8")
            unity = commands / "unity"
            unity.write_text(RECORDER, encoding="utf-8")
            unity.chmod(0o700)
            (commands / "python3").symlink_to(Path(sys.executable).resolve())
            env = {
                "PATH": str(commands),
                "HOME": str(root),
                "TMPDIR": str(scratch),
                "SA_PROJECT": str(project),
                "SA_DEMO_TEST_MODE": mode,
                "SA_DEMO_TEST_CALLS": str(calls),
                "SA_DEMO_TEST_STATE": str(state_path),
            }
            if "LD_LIBRARY_PATH" in os.environ:
                env["LD_LIBRARY_PATH"] = os.environ["LD_LIBRARY_PATH"]
            self.assertEqual(shutil.which("unity", path=env["PATH"]), str(unity))
            argv = [sys.executable, "-I", "-B", str(ROOT / "eng/demo_check.py"), "30", "Assets/Scene With Spaces.unity"]
            if stepped:
                argv.append("--stepped")
            result = subprocess.run(argv, env=env, capture_output=True, text=True, timeout=15)
            recorded = [json.loads(line) for line in calls.read_text(encoding="utf-8").splitlines()]
            for call in recorded:
                if "file" in call:
                    self.assertFalse(Path(call["file"]).exists(), "temporary script was not removed")
                    self.assertEqual(call["args"][-4:-1], ["script", "eval", "--file"])
            return result, recorded, json.loads(state_path.read_text())

    def assert_success(self, result):
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(sum(line.startswith("pass ") for line in result.stdout.splitlines()), 8)
        self.assertNotIn("FAIL ", result.stdout)

    def assert_failed(self, result, code=None):
        self.assertNotEqual(result.returncode, 0, result.stdout + result.stderr)
        if code is not None:
            self.assertEqual(result.returncode, code, result.stdout + result.stderr)
        self.assertNotIn("rows ", result.stdout)

    def test_throttled_uses_file_eval_and_preserves_eight_checks(self):
        result, calls, state = self.run_demo("throttled")
        self.assertEqual([c["kind"] for c in calls], ["scene", "configure", "start", "stop", "scene"])
        self.assert_success(result)
        self.assertFalse(state["playing"])

    def test_stepped_uses_file_eval_waits_only_for_valid_pause_and_steps_all_frames(self):
        result, calls, state = self.run_demo("stepped", stepped=True)
        self.assertEqual([c["kind"] for c in calls], ["scene", "start", "pause", "pause", "step", "step", "step", "stop", "scene"])
        self.assertEqual([c["frames"] for c in calls if c["kind"] == "step"], [600, 600, 600])
        self.assertEqual(state["frames"], 1800)
        self.assertFalse(state["playing"])
        self.assert_success(result)

    def test_disconnected_editor_and_config_failure_do_not_start_play(self):
        for mode, code, expected in (("disconnected", 12, ["scene"]),
                                     ("configure-failed", 6, ["scene", "configure"]),
                                     ("no-demo", 1, ["scene", "configure"])):
            with self.subTest(mode=mode):
                result, calls, state = self.run_demo(mode)
                self.assertEqual([c["kind"] for c in calls], expected)
                self.assert_failed(result, code)
                self.assertFalse(state["playing"])

    def test_start_timeout_is_not_retried_or_treated_as_owned_play(self):
        result, calls, state = self.run_demo("start-timeout", stepped=True)
        self.assertEqual([c["kind"] for c in calls], ["scene", "start"])
        self.assert_failed(result, 14)
        self.assertIn("Play may have started", result.stderr)
        self.assertTrue(state["playing"])

    def test_failed_pause_or_step_stops_once_without_advancing_or_reopening(self):
        for mode, code, expected in (("pause-failed", 6, ["scene", "start", "pause", "stop"]),
                                     ("pause-invalid", 1, ["scene", "start", "pause", "stop"]),
                                     ("step-timeout", 14, ["scene", "start", "pause", "step", "stop"]),
                                     ("step-invalid", 1, ["scene", "start", "pause", "step", "stop"])):
            with self.subTest(mode=mode):
                result, calls, state = self.run_demo(mode, stepped=True)
                self.assertEqual([c["kind"] for c in calls], expected)
                self.assert_failed(result, code)
                self.assertFalse(state["playing"])

    def test_cleanup_failure_preserves_primary_failure_and_does_not_retry(self):
        result, calls, state = self.run_demo("cleanup-failed", stepped=True)
        self.assertEqual([c["kind"] for c in calls], ["scene", "start", "pause", "step", "stop"])
        self.assert_failed(result, 6)
        self.assertIn("step runtime failure", result.stderr)
        self.assertIn("stop timed out", result.stderr)
        self.assertIn("Play state is unconfirmed", result.stderr)
        self.assertTrue(state["playing"])

    def test_stop_or_reopen_failure_does_not_report_telemetry_success(self):
        for mode, code, expected in (("stop-failed", 14, ["scene", "configure", "start", "stop"]),
                                     ("reopen-failed", 6, ["scene", "configure", "start", "stop", "scene"])):
            with self.subTest(mode=mode):
                result, calls, state = self.run_demo(mode)
                self.assertEqual([c["kind"] for c in calls], expected)
                self.assert_failed(result, code)


if __name__ == "__main__":
    unittest.main()
