import json
import unittest
from pathlib import Path

PACKAGES = Path(__file__).resolve().parents[1] / "packages"
LAYERS = PACKAGES / "com.sa.unity.layers"
BRIDGE = "com.sa.unity.tl"


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


class LayersPackageTests(unittest.TestCase):
    def test_standalone_install_closure_needs_no_timeline(self):
        packages = {entry["name"]: entry for entry in map(load, PACKAGES.glob("*/package.json"))}
        pending = [load(LAYERS / "package.json")["name"]]
        seen = set()
        while pending:
            name = pending.pop()
            if name in seen:
                continue
            seen.add(name)
            self.assertNotEqual(name, BRIDGE)
            self.assertFalse(name.startswith("com.tl."), name)
            if name in packages:
                pending.extend(packages[name].get("dependencies", {}))
        self.assertTrue({"com.sa.unity", "com.sa.motion.unity", "com.sa.unity.ik"}.issubset(seen))
        self.assertIn("com.tl.unity", packages[BRIDGE]["dependencies"])

    def test_core_references_run_without_timeline(self):
        optional = set()
        for path in LAYERS.rglob("*.asmdef"):
            data = load(path)
            if path.parent.name.startswith("SA.Layers.Tl"):
                optional.add(data["name"])
                continue
            for ref in data["references"]:
                self.assertFalse(ref.startswith(("Tl.", "SA.Tl", "SA.Layers.Tl", "GUID:")), (path, ref))
        self.assertEqual({"SA.Layers.Tl", "SA.Layers.Tl.Editor", "SA.Layers.Tl.Tests"}, optional)
        for path in LAYERS.rglob("*.cs"):
            if not path.parent.name.startswith("SA.Layers.Tl"):
                self.assertNotRegex(path.read_text(), r"\b(?:using (?:SA\.)?Tl[.;]|(?:SA\.)?Tl\.\w+|Timeline\w+State)\b", str(path))

    def test_bridge_and_scheduler_switch_on_the_same_package_version(self):
        runtime = load(LAYERS / "SA.Layers/SA.Layers.asmdef")
        define, = runtime["versionDefines"]
        version = load(PACKAGES / BRIDGE / "package.json")["version"]
        self.assertEqual({"name": BRIDGE, "expression": version, "define": "SA_LAYERS_TL"}, define)
        self.assertFalse(runtime["defineConstraints"])
        for name in ("SA.Layers.Tl", "SA.Layers.Tl.Editor", "SA.Layers.Tl.Tests"):
            adapter = load(LAYERS / name / f"{name}.asmdef")
            self.assertEqual([define], adapter["versionDefines"])
            self.assertIn(define["define"], adapter["defineConstraints"])
            self.assertIn("SA.Tl", adapter["references"])
            self.assertIn("SA.Layers", adapter["references"])
            if name != "SA.Layers.Tl":
                self.assertEqual(["Editor"], adapter["includePlatforms"])
            if name == "SA.Layers.Tl.Tests":
                self.assertIn("UNITY_INCLUDE_TESTS", adapter["defineConstraints"])
        source = (LAYERS / "SA.Layers/MotionWarpSystem.cs").read_text()
        self.assertRegex(source, r"(?s)#if !SA_LAYERS_TL\s+[^#]*?struct MotionWarpSystem : ISystem.*?#endif")
        bridge = (LAYERS / "SA.Layers.Tl/MotionWarpSystem.cs").read_text()
        for scheduler in (source, bridge):
            self.assertEqual(1, scheduler.count(".ScheduleParallel("))
            self.assertEqual(1, scheduler.count("MotionWarpStep.Apply("))
        for state in ("TimelineClip", "TimelineLayeredClip", "TimelineScrubState"):
            self.assertIn(f"ComponentLookup<{state}>", bridge)


if __name__ == "__main__":
    unittest.main()
