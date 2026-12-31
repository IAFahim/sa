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
import sys

args = sys.argv[1:]
mode = os.environ["SA_TEST_MODE"]
with open(os.environ["SA_TEST_CALLS"], "a", encoding="utf-8") as stream:
    stream.write(json.dumps(args) + "\n")
prefix = ["command", "--caller", "plugin", "--skill", "unity-cli", "--project-path",
          os.environ["SA_PROJECT"], "--result-only"]
if args[:len(prefix)] != prefix:
    sys.exit(70)
tail = args[len(prefix):]
if tail == ["console", "get", "--tail", "1"]:
    sys.exit(4 if mode == "unreachable" else 0)
if tail == ["console", "clear"]:
    sys.exit(5 if mode == "clear-failed" else 0)
if "--filter_type" in tail:
    print("Unrecognized command or argument '--filter_type'.", file=sys.stderr)
    sys.exit(2)
if tail[:6] != ["--timeout", "540", "test", "run", "--mode", "EditMode"] or tail[8:10] != ["--filter-type", "assembly"]:
    sys.exit(71)
if mode == "cli-failed":
    print("CLI test command failed", file=sys.stderr)
    sys.exit(9)
status = {"failed": "Failed", "skipped": "Skipped"}.get(mode, "Passed")
results = [] if mode == "zero" else [
    {"Status": status, "FullName": "SA.Tests.Example", "Message": "one\ntwo" if status == "Failed" else None}
]
print("CLI result:")
print(json.dumps({"Summary": {"Total": len(results)}, "Results": results}))
sys.exit(9 if mode == "cli-failed-json" else 0)
"""


@unittest.skipUnless(sys.platform.startswith("linux"), "Requires Linux Bash and flock")
class UnityWrapperTests(unittest.TestCase):
    def run_wrapper(self, mode, *extra):
        bash = shutil.which("bash")
        flock = shutil.which("flock")
        self.assertIsNotNone(bash)
        self.assertIsNotNone(flock)
        with tempfile.TemporaryDirectory(prefix="sa wrapper ") as tmp:
            root = Path(tmp).resolve()
            project = root / "mock project"
            commands = root / "commands"
            calls = root / "calls.jsonl"
            project.mkdir()
            commands.mkdir()
            unity = commands / "unity"
            unity.write_text(RECORDER, encoding="utf-8")
            unity.chmod(0o700)
            (commands / "flock").symlink_to(Path(flock).resolve())
            (commands / "python3").symlink_to(Path(sys.executable).resolve())
            env = {
                "PATH": str(commands),
                "HOME": str(root),
                "SA_PROJECT": str(project),
                "SA_UNITY_LOCK": str(root / "mock lock"),
                "SA_TEST_MODE": mode,
                "SA_TEST_CALLS": str(calls),
            }
            if "LD_LIBRARY_PATH" in os.environ:
                env["LD_LIBRARY_PATH"] = os.environ["LD_LIBRARY_PATH"]
            self.assertEqual(shutil.which("unity", path=env["PATH"]), str(unity))
            result = subprocess.run(
                [str(Path(bash).resolve()), str(ROOT / "eng/unity.sh"), "test", "SA.Tests", *extra],
                env=env, capture_output=True, text=True, timeout=10,
            )
            recorded = [json.loads(line) for line in calls.read_text(encoding="utf-8").splitlines()]
            prefix = ["command", "--caller", "plugin", "--skill", "unity-cli", "--project-path",
                      str(project), "--result-only"]
            expected = [
                prefix + ["console", "get", "--tail", "1"],
                prefix + ["console", "clear"],
                prefix + ["--timeout", "540", "test", "run", "--mode", "EditMode",
                          "--filter", "SA.Tests", "--filter-type", "assembly", *extra],
            ]
            return result, recorded, expected

    def test_forwards_hyphenated_filter_and_extra_args(self):
        result, recorded, expected = self.run_wrapper("pass", "--include_explicit", "true", "--extra", "value with spaces")
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        self.assertEqual(recorded, expected)
        self.assertIn("'Total': 1", result.stdout)

    def test_failed_result_remains_failure(self):
        result, recorded, expected = self.run_wrapper("failed")
        self.assertEqual(result.returncode, 1)
        self.assertEqual(recorded, expected)
        self.assertIn("FAIL SA.Tests.Example :: one two", result.stdout)

    def test_skipped_result_remains_failure(self):
        result, recorded, expected = self.run_wrapper("skipped")
        self.assertEqual(result.returncode, 1)
        self.assertEqual(recorded, expected)

    def test_zero_tests_remains_failure(self):
        result, recorded, expected = self.run_wrapper("zero")
        self.assertEqual(result.returncode, 1)
        self.assertEqual(recorded, expected)
        self.assertIn("'Total': 0", result.stdout)

    def test_nonzero_cli_with_success_json_remains_failure(self):
        result, recorded, expected = self.run_wrapper("cli-failed-json")
        self.assertEqual(result.returncode, 9)
        self.assertEqual(recorded, expected)
        self.assertIn("'Total': 1", result.stdout)

    def test_nonzero_cli_without_json_remains_failure(self):
        result, recorded, expected = self.run_wrapper("cli-failed")
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(recorded, expected)
        self.assertIn("CLI test command failed", result.stderr)

    def test_unreachable_editor_stops_before_test(self):
        result, recorded, expected = self.run_wrapper("unreachable")
        self.assertEqual(result.returncode, 3)
        self.assertEqual(recorded, expected[:1])
        self.assertIn("Unity Editor is not running", result.stderr)

    def test_clear_failure_stops_before_test(self):
        result, recorded, expected = self.run_wrapper("clear-failed")
        self.assertEqual(result.returncode, 5)
        self.assertEqual(recorded, expected[:2])


if __name__ == "__main__":
    unittest.main()
