import json
import shutil
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path


class UnitySourceTests(unittest.TestCase):
    def test_sync_repairs_drift_and_check_is_read_only(self):
        root = Path(__file__).resolve().parents[1]
        with tempfile.TemporaryDirectory() as scratch:
            work = Path(scratch)
            shutil.copyfile(root / "LICENSE", work / "LICENSE")
            for name in ("SA.Motion", "SA.Animation", "SA.Animation.Content", "SA.Shape", "SA.Humanoid", "SA.Balance"):
                shutil.copytree(root / "src" / name, work / "src" / name, ignore=shutil.ignore_patterns("bin", "obj"))
            script = work / "eng/sync_unity.py"
            script.parent.mkdir()
            shutil.copyfile(root / "eng/sync_unity.py", script)
            bridge = Path("packages/com.sa.motion.unity")
            fixture = bridge / "Tests/Resources/SA.Motion/PackageSmoke.json"
            (work / fixture).parent.mkdir(parents=True)
            shutil.copyfile(root / fixture, work / fixture)

            def run(*args):
                return subprocess.run([sys.executable, str(script), *args], cwd=work, capture_output=True, text=True)

            self.assertEqual(0, run().returncode)
            runtime = work / bridge / "Runtime"
            content = runtime / "SA.Animation.Content/SA.Animation.Content.asmdef"
            definition = json.loads(content.read_bytes())
            self.assertEqual(["SA.Animation", "SA.Motion", "SA.Shape"], definition["references"])
            self.assertTrue(definition["noEngineReferences"])
            self.assertEqual([], definition["precompiledReferences"])
            target = runtime / "SA.Motion"
            source = Path("Numerics/Float3.cs")
            actual = target / source
            meta = target / "SA.Motion.asmdef.meta"
            guid = meta.read_bytes()
            extra = target / "Stale.cs"
            plugin = target.parent / "Plugins/SA.Motion.dll"
            plugin.parent.mkdir(exist_ok=True)
            plugin.write_bytes(b"legacy")
            self.assertIn("Remove legacy portable plugin", run("--check").stderr)
            plugin.unlink()
            actual.write_bytes(b"drift")
            extra.touch()
            meta.unlink()
            result = run("--check")
            self.assertNotEqual(0, result.returncode)
            for path in (actual, meta, extra):
                self.assertIn(str(path.relative_to(work)), result.stderr)
            self.assertEqual(b"drift", actual.read_bytes())
            self.assertTrue(extra.exists())
            self.assertFalse(meta.exists())
            self.assertEqual(0, run().returncode)
            self.assertEqual((root / "src/SA.Motion" / source).read_bytes(), actual.read_bytes())
            self.assertEqual(guid, meta.read_bytes())
            self.assertFalse(extra.exists())
            self.assertEqual(0, run("--check").returncode)


if __name__ == "__main__":
    unittest.main()
