import io
import json
import os
import re
import sys
import tokenize
from pathlib import Path

from unity_assets import imported

root = Path(__file__).resolve().parents[1]
project = Path(os.environ.get("SA_PROJECT", "/home/i/ruk2"))
demo_folders = [project / "Assets/ReactionsDemo", project / "Assets/SA Demo"]
demo_folders.extend(project.glob("Assets/Samples/SA Reactions/*/Reactions Demo"))
harness_name = re.compile(r"Probe|Harness|Telemetry")
hidden_read = re.compile(r"File\.(?:Exists|ReadAll\w+|OpenRead)\(([^)]*)\)")
temp_constant = re.compile(r'string\s+(\w+)\s*=\s*"[^"]*Temp/')
scene_harness = re.compile(r"m_EditorClassIdentifier:\s*\S*(?:Probe|Harness|Telemetry)\w*")
skipped = {"bin", "obj", "artifacts", "Library", "Temp", ".git"}
strings = re.compile(r'@"(?:[^"]|"")*"|"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])\'')
forbidden = {
    "comment": lambda code: "//" in code or "/*" in code or "#region" in code,
    "legacy input": lambda code: "Input.Get" in code,
}

reflection_use = re.compile(r'\.\s*GetType\s*\(\s*""|System\s*\.\s*Reflection|\bBindingFlags\b|\.\s*Get(?:Methods?|Fields?|Constructors?|Properties|Events?)\s*\(')
reflection_sites = {
    "tests/SA.Motion.Tests/LegTests.cs": (
        'var fields = typeof(LegParams).GetFields().Where(f => !f.IsStatic).ToArray();',
    ),
    "tests/SA.ReactionControl.Tests/Profile/ProfileTests.cs": (
        'foreach (var field in typeof(T).GetFields())',
        'foreach (var field in typeof(ControllerProfile).GetFields())',
        'foreach (var field in left.GetType().GetFields())',
    ),
    "inbetween/tests/SA.Inbetween.Architecture.Tests/ArchitectureSpec.cs": (
        'using System.Reflection.Metadata;',
        'using System.Reflection.PortableExecutable;',
    ),
    "inbetween/unity/com.sa.inbetween.install/SA.Inbetween.Install.Editor/InbetweenSetup.cs": (
        'var assetType = Type.GetType("UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset, Unity.RenderPipelines.Universal.Runtime");',
        'var dataType = Type.GetType("UnityEngine.Rendering.Universal.UniversalRendererData, Unity.RenderPipelines.Universal.Runtime");',
        'var create = assetType.GetMethods().FirstOrDefault(m => m.Name == "Create" && m.GetParameters().Length == 1);',
    ),
    "inbetween/unity/com.sa.inbetween.sa/SA.Inbetween.Clips.Editor/InbetweenRecipeEditor.cs": (
        'var type = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");',
    ),
    "inbetween/unity/com.sa.inbetween.sa/SA.Inbetween.Clips.Editor/SaClipFbxExport.cs": (
        'var method = typeof(EditorSceneManager).GetMethod("ClearSceneDirtiness", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);',
    ),
    "inbetween/unity/com.sa.inbetween.sa.timeline/SA.Inbetween.Timeline.Editor/Gen/GenOutputs.cs": (
        'static readonly System.Reflection.MethodInfo CalculateHolds =',
        'typeof(TimelineClip).Assembly.GetType("UnityEngine.Timeline.Extrapolation")?.GetMethod("CalculateExtrapolationTimes", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);',
    ),
    "inbetween/unity/com.sa.inbetween.sa.timeline/SA.Inbetween.Timeline.Editor/Gen/GenPlanJson.cs": (
        'using System.Reflection;',
        'var field = clip.GetType().GetField("Payload", BindingFlags.Instance | BindingFlags.Public);',
        'var fields = value.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public).OrderBy(f => f.MetadataToken).ToList();',
    ),
    "inbetween/unity/com.sa.inbetween.sa.timeline/SA.Inbetween.Timeline.Editor/Gen/GenPlanner.cs": (
        'if (type.IsAbstract || type.IsGenericTypeDefinition || type.GetConstructor(Type.EmptyTypes) == null) continue;',
        'if (!type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null)',
    ),
    "inbetween/unity/com.sa.inbetween.sa.timeline/SA.Inbetween.Timeline.Tests/ChainTests.cs": (
        'var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;',
        'var handled = (System.Collections.IEnumerable)editor.GetType("UnityEditor.Timeline.TypeUtility").GetMethod("GetPlayableAssetsHandledByTrack", flags).Invoke(null, new object[] { typeof(ChainTrack) });',
        'var fieldType = editor.GetType("UnityEditor.Timeline.ObjectReferenceField");',
        'var fields = (Array)fieldType.GetMethod("FindObjectReferences", flags, null, new[] { typeof(Type) }, null).Invoke(null, new object[] { typeof(SourceClip) });',
        'var found = fields.Cast<object>().Select(f => (Path: (string)fieldType.GetField("propertyPath").GetValue(f), Type: (Type)fieldType.GetField("type").GetValue(f))).ToList();',
    ),
}


def assembly_definition(path, boundary):
    for folder in path.parents:
        if any(folder.glob("*.asmref")):
            return {}
        definitions = list(folder.glob("*.asmdef"))
        if definitions:
            return json.loads(definitions[0].read_bytes()) if len(definitions) == 1 else {}
        if folder == boundary:
            break
    return None


def editor_only(path):
    return (assembly_definition(path, root) or {}).get("includePlatforms") == ["Editor"]


def portable(relative):
    parts = relative.parts
    return (parts[0] == "src" or parts[:2] == ("inbetween", "src")
            or len(parts) >= 4 and parts[:3] == ("inbetween", "unity", "com.sa.inbetween") and parts[3] in {
                "SA.Inbetween.Soma", "SA.Inbetween.Contract", "SA.Inbetween.Engine", "SA.Inbetween.Generators"}
            or len(parts) >= 3 and parts[0] == "packages" and parts[2] in {
                "SA.Motion", "SA.Animation", "SA.Animation.Content", "SA.Shape", "SA.Soma",
                "SA.Humanoid", "SA.Balance", "SA.Balance.Abstractions", "SA.Balance.Arms"})


def ships_to_people(relative):
    parts = relative.parts
    if parts[0] == "packages":
        package = parts[:2]
    elif parts[:2] == ("inbetween", "unity"):
        package = parts[:3]
    else:
        return False
    if len(parts) <= len(package):
        return False
    if "Runtime" in parts or any(part.startswith("Samples~") for part in parts):
        return True
    if any(not imported(part) for part in parts[len(package):]):
        return False
    assembly = assembly_definition(root / relative, root.joinpath(*package))
    return (assembly is not None and assembly.get("includePlatforms") != ["Editor"]
            and "UNITY_INCLUDE_TESTS" not in assembly.get("defineConstraints", [])
            and "TestAssemblies" not in assembly.get("optionalUnityReferences", []))


def demo_sample(relative):
    parts = relative.parts
    for index, part in enumerate(parts[:-1]):
        if part.startswith("Samples~"):
            return index + 1 < len(parts) - 1 and bool(re.search(r"Demo|Showcase", parts[index + 1]))
    return False


single_transcendental = re.compile(r"\bMathF\.(?:Sin|Cos|Tan|Asin|Acos|Atan|Atan2|Sinh|Cosh|Tanh|Asinh|Acosh|Atanh|SinCos|Exp|Log|Log2|Log10|Pow|Cbrt)\s*\(")

offenders = []
pending_sites = reflection_sites.copy()
for path in root.rglob("*.cs"):
    relative = path.relative_to(root)
    if skipped & set(relative.parts):
        continue
    raw = path.read_text()
    code = strings.sub('""', raw)
    offenders += [f"{relative}: {name}" for name, found in forbidden.items() if found(code)]
    expected = pending_sites.pop(relative.as_posix(), ())
    actual = tuple(line.strip() for line in raw.splitlines() if reflection_use.search(strings.sub('""', line)))
    if actual != expected or code.count("System.Reflection") != sum(line.count("System.Reflection") for line in expected):
        offenders.append(f"{relative}: reflection outside reviewed statements")
    if expected and relative.parts[:2] == ("inbetween", "unity") and not editor_only(path):
        offenders.append(f"{relative}: reflection requires an Editor-only assembly")
    if portable(relative) and single_transcendental.search(code):
        offenders.append(f"{relative}: single-precision transcendental. Use (float)Math.X(value): MathF results differ between hosts")
    if not (ships_to_people(relative) or portable(relative)):
        continue
    names = set(temp_constant.findall(raw))
    for argument in hidden_read.findall(raw):
        if "Temp/" in argument or any(re.search(rf"\b{name}\b", argument) for name in names):
            offenders.append(f"{relative}: hidden switch, reads a file in Temp/. Use an inspector field or a menu item")
    if "GetEnvironmentVariable" in raw:
        offenders.append(f"{relative}: hidden switch, reads the environment. Use an inspector field or a menu item")
    if demo_sample(relative) and harness_name.search(path.stem):
        offenders.append(f"{relative}: test harness in a demo sample. Run it from an Editor menu item or a test")

for site in pending_sites:
    offenders.append(f"{site}: stale reflection rule")

for path in sorted(root.rglob("*.py")):
    relative = path.relative_to(root)
    if (skipped | {"__pycache__"}) & set(relative.parts):
        continue
    for token in tokenize.generate_tokens(io.StringIO(path.read_text()).readline):
        if token.type == tokenize.COMMENT and not (token.start[0] == 1 and token.string.startswith("#!")):
            offenders.append(f"{relative}:{token.start[0]}: comment")

for folder in demo_folders:
    for path in sorted(folder.rglob("*")):
        if path.suffix in (".unity", ".prefab"):
            for found in scene_harness.findall(path.read_text(errors="ignore")):
                offenders.append(f"{path.relative_to(project)}: test harness in a demo scene ({found.split()[-1]})")
        if path.suffix == ".cs" and harness_name.search(path.stem):
            offenders.append(f"{path.relative_to(project)}: test harness in a demo folder")

print("\n".join(offenders) if offenders else "source rules: ok")
sys.exit(1 if offenders else 0)
