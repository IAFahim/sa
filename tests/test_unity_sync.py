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
            bridge = Path("packages/com.sa.motion.unity")
            reactions = Path("packages/com.sa.unity.reactions")
            packages = {
                bridge: ["SA.Motion", "SA.Animation", "SA.Animation.Content", "SA.Shape", "SA.Soma"],
                reactions: ["SA.Humanoid", "SA.Balance", "SA.Balance.Abstractions", "SA.Balance.Arms"],
            }
            for name in packages[bridge] + packages[reactions]:
                shutil.copytree(root / "src" / name, work / "src" / name, ignore=shutil.ignore_patterns("bin", "obj"))
            script = work / "eng/sync_unity.py"
            script.parent.mkdir()
            shutil.copyfile(root / "eng/sync_unity.py", script)
            shutil.copyfile(root / "eng/unity_assets.py", work / "eng/unity_assets.py")
            fixture = bridge / "Tests/Resources/SA.Motion/PackageSmoke.json"
            (work / fixture).parent.mkdir(parents=True)
            shutil.copyfile(root / fixture, work / fixture)

            def run(*args):
                return subprocess.run([sys.executable, str(script), *args], cwd=work, capture_output=True, text=True)

            self.assertEqual(0, run().returncode)
            for package, names in packages.items():
                manifest = json.loads((work / package / "artifact.json").read_bytes())
                self.assertCountEqual(names, manifest["assemblies"])
                for name in names:
                    directory = work / package / "Runtime" / name
                    assembly = json.loads((directory / f"{name}.asmdef").read_bytes())
                    self.assertFalse(assembly["autoReferenced"])
                    self.assertTrue(assembly["noEngineReferences"])
                    self.assertTrue(assembly["overrideReferences"])
                    self.assertEqual([], assembly["precompiledReferences"])
                    source_root = work / "src" / name
                    for source_file in source_root.rglob("*.cs"):
                        mirrored = directory / source_file.relative_to(source_root)
                        self.assertEqual(source_file.read_bytes(), mirrored.read_bytes())
            extensions = {
                "SA.Soma": (bridge, ["SA.Animation", "SA.Animation.Content", "SA.Motion", "SA.Shape"]),
                "SA.Balance.Abstractions": (reactions, ["SA.Humanoid", "SA.Motion"]),
                "SA.Balance.Arms": (reactions, ["SA.Balance", "SA.Balance.Abstractions", "SA.Humanoid", "SA.Motion"]),
            }
            for name, (package, references) in extensions.items():
                path = work / package / "Runtime" / name / f"{name}.asmdef"
                assembly = json.loads(path.read_bytes())
                self.assertEqual(references, assembly["references"])
                assembly["autoReferenced"] = True
                path.write_text(json.dumps(assembly))
            drift = run("--check")
            self.assertNotEqual(0, drift.returncode)
            for name in extensions:
                self.assertIn(f"{name}.asmdef", drift.stderr)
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
            for package in ("packages/com.sa.unity", "inbetween/unity/com.sa.inbetween"):
                directory = work / package
                for ignored in ("Samples~", "Library/PackageCache", ".cache"):
                    (directory / ignored).mkdir(parents=True)
                    (directory / ignored / "Missing.meta").touch()
                    (directory / ignored / "SA.Motion.dll").touch()
                self.assertEqual(0, run("--check").returncode)
                orphan = directory / "Plugins.meta"
                orphan.touch()
                self.assertIn(f"Orphan Unity metadata: {orphan}", run("--check").stderr)
                plugins = directory / "Plugins"
                plugins.mkdir()
                self.assertEqual(0, run("--check").returncode)
                stale = plugins / "SA.Inbetween.Engine.dll"
                stale.touch()
                self.assertIn(f"Remove legacy portable plugin: {stale}", run("--check").stderr)
                stale.unlink()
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
