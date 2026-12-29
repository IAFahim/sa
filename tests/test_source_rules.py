import json
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[1]
READ_SETTINGS = '''
namespace SourceRules
{
    public static class SettingsAccess
    {
        public static string ReadEnvironment() => System.Environment.GetEnvironmentVariable("SA_RULE_TEST");
        public static string ReadTemporaryFile() => System.IO.File.ReadAllText("Temp/sa-rule-test");
    }
}
'''


class SourceRulesTests(unittest.TestCase):
    maxDiff = None

    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.work = Path(scratch.name)
        (self.work / "eng").mkdir()
        for script in ("check_source_rules.py", "unity_assets.py"):
            shutil.copyfile(ROOT / "eng" / script, self.work / "eng" / script)
        for folder in ("tests/SA.Motion.Tests", "tests/SA.ReactionControl.Tests",
                       "inbetween/tests/SA.Inbetween.Architecture.Tests", "inbetween/unity"):
            shutil.copytree(ROOT / folder, self.work / folder,
                            ignore=shutil.ignore_patterns("bin", "obj", "Library", "Temp"))

    def add_script(self, folder, *, assembly=None, definition=None):
        path = Path(folder) / "SettingsAccess.cs"
        (self.work / path.parent).mkdir(parents=True, exist_ok=True)
        (self.work / path).write_text(READ_SETTINGS)
        if assembly is not None:
            self.add_assembly(assembly, **(definition or {}))
        return path

    def add_assembly(self, folder, **definition):
        assembly = self.work / folder
        assembly.mkdir(parents=True, exist_ok=True)
        (assembly / f"{assembly.name}.asmdef").write_text(json.dumps({"name": assembly.name, **definition}))

    def check(self):
        return subprocess.run([sys.executable, "-B", "eng/check_source_rules.py"], cwd=self.work,
                              env=dict(os.environ, SA_PROJECT=str(self.work / "project")),
                              capture_output=True, text=True)

    def test_runtime_and_sample_scripts_cannot_read_hidden_settings(self):
        package = Path("packages/com.sa.source-rules")
        runtime = package / "SA.Rule.Runtime"
        platform = package / "SA.Rule.Platform"
        inbetween = Path("inbetween/unity/com.sa.inbetween.scope/SA.Inbetween.Scope")
        alias = package / "SA.Rule.Alias"
        scripts = (
            self.add_script(package / "Runtime/Legacy"),
            self.add_script(runtime / "Nested", assembly=runtime, definition={}),
            self.add_script(platform, assembly=platform,
                            definition={"includePlatforms": ["LinuxStandalone64"],
                                        "defineConstraints": ["!UNITY_INCLUDE_TESTS"]}),
            self.add_script(inbetween, assembly=inbetween, definition={}),
            self.add_script(package / "Samples~/Plain"),
            self.add_script(alias),
        )
        (self.work / alias / "Alias.asmref").write_text(json.dumps({"reference": "SA.Rule.Runtime"}))
        result = self.check()
        self.assertEqual(1, result.returncode, result.stderr)
        self.assertCountEqual(result.stdout.splitlines(), [
            f"{path}: hidden switch, reads {source}. Use an inspector field or a menu item"
            for path in scripts for source in ("a file in Temp/", "the environment")
        ])

    def test_editor_test_and_ignored_tooling_scripts_keep_their_exemptions(self):
        package = Path("packages/com.sa.source-rules")
        runtime = package / "SA.Rule.Runtime"
        editor = runtime / "SA.Rule.Editor"
        play_tests = package / "SA.Rule.PlayTests"
        legacy_tests = package / "Tests/SA.Rule.Tests"
        tools = package / "Tools~/SA.Rule.Tool"
        self.add_assembly(runtime)
        self.add_script(editor, assembly=editor, definition={"includePlatforms": ["Editor"]})
        self.add_script(play_tests, assembly=play_tests, definition={"defineConstraints": ["UNITY_INCLUDE_TESTS"]})
        self.add_script(legacy_tests, assembly=legacy_tests, definition={"optionalUnityReferences": ["TestAssemblies"]})
        self.add_script(tools, assembly=tools, definition={})
        self.add_script("eng")
        result = self.check()
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual("source rules: ok", result.stdout.strip())


if __name__ == "__main__":
    unittest.main()
