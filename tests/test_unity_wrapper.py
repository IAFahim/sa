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
    sys.exit(4 if mode in ("unreachable", "eval-unreachable") else 0)
if tail == ["console", "clear"]:
    sys.exit(5 if mode == "clear-failed" else 0)
if mode.startswith("eval-"):
    if len(tail) != 6 or tail[:5] != ["--timeout", "300", "script", "eval", "--file"]:
        print("Unknown script command or arguments", file=sys.stderr)
        sys.exit(13)
    path = Path(tail[5])
    if path.read_text(encoding="utf-8") != 'return "offline recorder";\n':
        sys.exit(72)
    failure = {"eval-failed": (6, "COMPILATION_ERROR"), "eval-timeout": (14, "TIMEOUT"),
               "eval-unknown": (13, "Unknown command")}.get(mode)
    if failure is not None:
        print(failure[1], file=sys.stderr)
        sys.exit(failure[0])
    if mode != "eval-pass":
        sys.exit(73)
    print(json.dumps({"result": "offline recorder"}))
    sys.exit(0)
if "--filter_type" in tail:
    print("Unrecognized command or argument '--filter_type'.", file=sys.stderr)
    sys.exit(2)
if tail[:6] != ["--timeout", "540", "test", "run", "--mode", "EditMode"] or tail[8:10] != ["--filter-type", "assembly"]:
    sys.exit(71)
layout = mode.startswith("list-")
case = mode[5:] if layout else mode
if case == "cli-failed":
    print("CLI test command failed", file=sys.stderr)
    sys.exit(9)
if case == "truncated":
    print("[{" if layout else "{")
    sys.exit(0)
if case in ("bad-prefix", "banner-malformed", "unknown-label", "nonobject-then-pass"):
    if case == "banner-malformed":
        print("[info] CLI banner:")
    if case == "unknown-label":
        print("[unrecognized]")
    elif case == "nonobject-then-pass":
        print("[1]")
    else:
        print("[{ invalid")
    print('[{"fullName":"Later","status":"Passed","duration":1,"message":null,"stackTrace":null}]')
    sys.exit(0)
status = {"failed": "Failed", "skipped": "Skipped", "unknown": "UnrecognizedFutureStatus",
          "wrong-case": "passed"}.get(case, "Passed")
message = "one\ntwo" if status == "Failed" else "not supported" if status == "Skipped" else None
legacy_row = {"Status": status, "FullName": "SA.Tests.Example", "Message": message}
new_row = {"fullName": "SA.Tests.Example", "status": status, "duration": 0.125,
           "message": message, "stackTrace": None}
row = new_row if layout else legacy_row
results = [] if case in ("zero", "empty-mismatch") else [row]
if case == "mixed":
    results = [row, dict(row, fullName="SA.Tests.Skip", status="Skipped", message="not supported") if layout
               else dict(row, FullName="SA.Tests.Skip", Status="Skipped", Message="not supported")]
if case == "missing-status":
    del row["status" if layout else "Status"]
if case == "status-not-string":
    row["status" if layout else "Status"] = 1
if case == "empty-name":
    row["fullName" if layout else "FullName"] = ""
if case == "missing-message":
    del row["message" if layout else "Message"]
if case == "bad-message":
    row["message" if layout else "Message"] = {}
if case == "bad-duration":
    row["duration"] = "unknown"
if case == "nan-duration":
    row["duration"] = float("nan")
if case == "negative-duration":
    row["duration"] = -1
if case == "pass-message":
    row["message"] = "contradictory diagnostic"
if case == "pass-stack-trace":
    row["stackTrace"] = "contradictory stack trace"
if case == "missing-stack-trace":
    del row["stackTrace"]
if case == "old-fields":
    results = [legacy_row]
if case == "nonobject":
    results = [1]
payload = results if layout else {"Summary": {"Total": len(results)}, "Results": results}
if not layout:
    if case == "bad-results":
        payload["Results"] = {}
    if case == "empty-mismatch":
        payload["Summary"]["Total"] = 1
    if case == "total-bool":
        payload["Summary"]["Total"] = True
    if case == "missing-summary":
        del payload["Summary"]
    if case == "consistent-counters":
        payload["Summary"].update({"Passed": 1, "Failed": 0, "Skipped": 0})
    if case == "contradictory-summary":
        payload["Summary"].update({"Passed": 0, "Failed": 1, "Skipped": 0})
    if case == "summary-bool-counter":
        payload["Summary"]["Passed"] = True
if case == "banner":
    print("[info] CLI result:")
if case == "malformed-first-marker":
    print("CLI result: null")
if case == "malformed-first-next-line":
    print("[INFO] CLI result:\nnull")
if case == "marker-hint-before":
    print("[info] CLI result:\nCLI hint: preparing output\n[debug] waiting for test result")
if not layout or case == "pass-hint":
    print("CLI result:")
encoded = json.dumps(payload)
if case == "duplicate-status":
    key = "status" if layout else "Status"
    encoded = encoded.replace(json.dumps(key) + ': "Passed"', json.dumps(key) + ': "Failed", ' + json.dumps(key) + ': "Passed"', 1)
if case == "duplicate-total":
    encoded = encoded.replace('"Total": 1', '"Total": 0, "Total": 1', 1)
if case == "duplicate-results":
    encoded = encoded.replace('"Results":', '"Results": [{"Status":"Failed","FullName":"Earlier","Message":"failure"}], "Results":', 1)
if case in ("same-line-second", "same-line-empty-marker"):
    print(encoded, end=" ")
else:
    print(encoded)
if case in ("inline-second", "tagged-inline-second", "same-line-second", "inline-cross-frame"):
    other_layout = not layout if case == "inline-cross-frame" else layout
    failed_row = dict(new_row, status="Failed", message="second failure") if other_layout else dict(legacy_row, Status="Failed", Message="second failure")
    second = [failed_row] if other_layout else {"Summary": {"Total": 1}, "Results": [failed_row]}
    prefix = "[error] CLI result: " if case == "tagged-inline-second" else "CLI result: "
    print(prefix + json.dumps(second, indent=2 if case == "inline-cross-frame" else None))
if case == "inline-truncated":
    print("CLI result: " + ("[{" if layout else '{"Summary":'))
marked = {
    "empty-marker": "CLI result: []",
    "null-row-marker": "[ERROR] CLI result: [null]",
    "scalar-marker": "CLI result: null",
    "malformed-marker": "CLI result: [oops",
    "blank-marker": "CLI result:",
    "mixed-case-marker": "[WaRn] ClI ReSuLt : [1]",
    "same-line-empty-marker": "CLI result: []",
}
if case in marked:
    print(marked[case])
if case == "marker-hint-after":
    print("CLI hint: optional items []")
    print('[INFO] CLI hint: example CLI result: [null] or ["flag"]')
if case == "ordinary-bracket-hint":
    print("CLI hint: pass [--timeout 5] or {name} [1]")
    print('[INFO] CLI hint: use {name} ["flag"] {"example":"value"}')
if case == "pass-hint":
    print("CLI hint: finished")
if case == "hint-label":
    print("[INFO] CLI hint: finished")
if case == "hint-before-second":
    print("CLI hint: finished")
if case in ("second-payload", "hint-before-second"):
    print(json.dumps([dict(row, status="Failed", message="second failure")] if layout
                     else {"Summary": {"Total": 1}, "Results": [dict(row, Status="Failed", Message="second failure")]}))
if case == "second-truncated":
    print("[{")
sys.exit(9 if case == "cli-failed-json" else 0)
"""


@unittest.skipUnless(sys.platform.startswith("linux"), "Requires Linux Bash and flock")
class UnityWrapperTests(unittest.TestCase):
    def run_wrapper(self, mode, *extra, eval_path=None, absolute=False):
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
            if eval_path is None:
                operation = ["test", "SA.Tests", *extra]
            else:
                script = project / eval_path
                script.parent.mkdir(parents=True)
                script.write_text('return "offline recorder";\n', encoding="utf-8")
                operation = ["eval", str(script) if absolute else eval_path]
            result = subprocess.run(
                [str(Path(bash).resolve()), str(ROOT / "eng/unity.sh"), *operation],
                env=env, capture_output=True, text=True, timeout=10,
            )
            recorded = [json.loads(line) for line in calls.read_text(encoding="utf-8").splitlines()]
            prefix = ["command", "--caller", "plugin", "--skill", "unity-cli", "--project-path",
                      str(project), "--result-only"]
            expected = [prefix + ["console", "get", "--tail", "1"]]
            if eval_path is None:
                expected.extend([
                    prefix + ["console", "clear"],
                    prefix + ["--timeout", "540", "test", "run", "--mode", "EditMode",
                              "--filter", "SA.Tests", "--filter-type", "assembly", *extra],
                ])
            else:
                expected.append(prefix + ["--timeout", "300", "script", "eval", "--file", operation[1]])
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

    def test_pipeline_list_pass_and_hint_preserve_args(self):
        for mode in ("list-pass", "list-pass-hint", "pass-hint", "consistent-counters"):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(mode, "--include_explicit", "true")
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertEqual(recorded, expected)
                self.assertIn("'Total': 1", result.stdout)

    def test_bracketed_cli_text_preserves_both_result_frames(self):
        for mode in ("banner", "list-banner", "hint-label", "list-hint-label"):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(mode)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertEqual(recorded, expected)
                self.assertIn("'Total': 1", result.stdout)
        for mode in ("hint-before-second", "list-hint-before-second", "list-banner-malformed",
                     "list-unknown-label", "list-nonobject-then-pass"):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(mode)
                self.assertNotEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertEqual(recorded, expected)

    def test_new_skip_label_remains_strict_and_legacy_label_unchanged(self):
        for mode, label in (("skipped", "FAIL"), ("list-skipped", "SKIP")):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(mode)
                self.assertEqual(result.returncode, 1)
                self.assertEqual(recorded, expected)
                self.assertIn(label + " SA.Tests.Example :: not supported", result.stdout)
                if mode.startswith("list-"):
                    self.assertNotIn("FAIL SA.Tests.Example", result.stdout)

    def test_pipeline_list_non_passing_statuses_remain_failure(self):
        for mode, status in (("list-failed", "Failed"), ("list-skipped", "Skipped"),
                             ("list-unknown", "UnrecognizedFutureStatus"), ("list-wrong-case", "passed"),
                             ("unknown", "UnrecognizedFutureStatus"), ("wrong-case", "passed")):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(mode)
                self.assertEqual(result.returncode, 1)
                self.assertEqual(recorded, expected)
                label = "SKIP" if mode.startswith("list-") and status == "Skipped" else "FAIL"
                self.assertIn(label + " SA.Tests.Example ::", result.stdout)
                if mode.startswith("list-"):
                    self.assertIn(status, result.stdout)
                    self.assertIn("'Skipped': " + str(int(status == "Skipped")), result.stdout)
                    self.assertIn("'Failed': " + str(int(status == "Failed")), result.stdout)
                    self.assertIn("'OtherNonPassed': " + str(int(status not in ("Skipped", "Failed"))), result.stdout)
                    self.assertIn("'NonPassed': 1", result.stdout)

    def test_pipeline_mixed_pass_and_skip_is_not_success(self):
        for mode in ("mixed", "list-mixed"):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(mode)
                self.assertEqual(result.returncode, 1)
                self.assertEqual(recorded, expected)
                self.assertIn("'Total': 2", result.stdout)
                label = "SKIP" if mode.startswith("list-") else "FAIL"
                self.assertIn(label + " SA.Tests.Skip :: not supported", result.stdout)
                if mode.startswith("list-"):
                    self.assertIn("'Passed': 1", result.stdout)
                    self.assertIn("'Skipped': 1", result.stdout)
                    self.assertIn("'Failed': 0", result.stdout)
                    self.assertIn("'OtherNonPassed': 0", result.stdout)
                    self.assertIn("'NonPassed': 1", result.stdout)

    def test_pipeline_list_zero_tests_is_not_success(self):
        result, recorded, expected = self.run_wrapper("list-zero")
        self.assertEqual(result.returncode, 1)
        self.assertEqual(recorded, expected)
        self.assertIn("'Total': 0", result.stdout)

    def test_invalid_or_incomplete_results_remain_failure(self):
        for mode in (
            "truncated", "bad-results", "empty-mismatch", "total-bool", "missing-summary",
            "missing-status", "status-not-string", "empty-name", "missing-message", "bad-message", "nonobject",
            "list-truncated", "list-bad-prefix", "list-missing-status", "list-status-not-string",
            "list-empty-name", "list-missing-message", "list-bad-message", "list-bad-duration",
            "list-nan-duration", "list-missing-stack-trace", "list-old-fields", "list-nonobject",
        ):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(mode)
                self.assertNotEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertEqual(recorded, expected)

    def test_ambiguous_or_contradictory_success_is_rejected(self):
        for mode in ("list-negative-duration", "list-pass-message", "list-pass-stack-trace",
                     "list-second-payload", "second-payload", "list-second-truncated",
                     "contradictory-summary", "summary-bool-counter"):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(mode)
                self.assertNotEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertEqual(recorded, expected)

    def test_inline_secondary_results_are_not_success(self):
        for mode in (
            "inline-second", "list-inline-second",
            "tagged-inline-second", "list-tagged-inline-second",
            "same-line-second", "list-same-line-second",
            "inline-cross-frame", "list-inline-cross-frame",
            "inline-truncated", "list-inline-truncated",
        ):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(mode)
                self.assertEqual(recorded, expected)
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                self.assertIn("Invalid Unity test result:", result.stderr)
                self.assertNotIn("'Total':", result.stdout)

    def test_explicit_secondary_markers_are_not_success(self):
        for layout in ("", "list-"):
            for case in ("empty-marker", "null-row-marker", "scalar-marker",
                         "malformed-marker", "blank-marker", "mixed-case-marker",
                         "same-line-empty-marker"):
                with self.subTest(mode=layout + case):
                    result, recorded, expected = self.run_wrapper(layout + case)
                    self.assertEqual(recorded, expected)
                    self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                    self.assertIn("Invalid Unity test result:", result.stderr)
                    self.assertNotIn("'Total':", result.stdout)

    def test_malformed_first_result_marker_is_not_skipped(self):
        for layout in ("", "list-"):
            for case in ("malformed-first-marker", "malformed-first-next-line"):
                with self.subTest(mode=layout + case):
                    result, recorded, expected = self.run_wrapper(layout + case)
                    self.assertEqual(recorded, expected)
                    self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                    self.assertIn("Invalid Unity test result:", result.stderr)
                    self.assertNotIn("'Total':", result.stdout)

    def test_result_marker_words_in_hints_remain_success(self):
        for layout in ("", "list-"):
            for case in ("marker-hint-before", "marker-hint-after"):
                with self.subTest(mode=layout + case):
                    result, recorded, expected = self.run_wrapper(layout + case)
                    self.assertEqual(recorded, expected)
                    self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                    self.assertIn("'Total': 1", result.stdout)

    def test_duplicate_result_members_are_rejected(self):
        for mode in ("duplicate-status", "list-duplicate-status",
                     "duplicate-total", "duplicate-results"):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(mode)
                self.assertEqual(recorded, expected)
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                self.assertIn("Invalid Unity test result:", result.stderr)
                self.assertNotIn("'Total':", result.stdout)

    def test_ordinary_inline_hint_brackets_remain_success(self):
        for mode in ("ordinary-bracket-hint", "list-ordinary-bracket-hint"):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(mode)
                self.assertEqual(recorded, expected)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertIn("'Total': 1", result.stdout)

    def test_pipeline_list_nonzero_cli_exit_is_not_success(self):
        result, recorded, expected = self.run_wrapper("list-cli-failed-json")
        self.assertEqual(result.returncode, 9)
        self.assertEqual(recorded, expected)
        self.assertIn("'Total': 1", result.stdout)
        result, recorded, expected = self.run_wrapper("list-cli-failed")
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(recorded, expected)
        self.assertIn("CLI test command failed", result.stderr)

    def test_eval_uses_pipeline_file_command_without_changing_path_or_result(self):
        for absolute in (False, True):
            with self.subTest(absolute=absolute):
                result, recorded, expected = self.run_wrapper(
                    "eval-pass", eval_path="Agent Scripts/probe [one].cs", absolute=absolute)
                self.assertEqual(recorded, expected)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertEqual(json.loads(result.stdout), {"result": "offline recorder"})

    def test_eval_failures_are_not_retried(self):
        for mode, code, diagnostic in (("eval-failed", 6, "COMPILATION_ERROR"),
                                        ("eval-timeout", 14, "TIMEOUT"),
                                        ("eval-unknown", 13, "Unknown command")):
            with self.subTest(mode=mode):
                result, recorded, expected = self.run_wrapper(
                    mode, eval_path="Agent Scripts/probe [one].cs")
                self.assertEqual(recorded, expected)
                self.assertEqual(result.returncode, code, result.stdout + result.stderr)
                self.assertIn(diagnostic, result.stderr)

    def test_unreachable_editor_stops_before_eval(self):
        result, recorded, expected = self.run_wrapper(
            "eval-unreachable", eval_path="Agent Scripts/probe [one].cs")
        self.assertEqual(recorded, expected[:1])
        self.assertEqual(result.returncode, 3)
        self.assertIn("Unity Editor is not running", result.stderr)


if __name__ == "__main__":
    unittest.main()
