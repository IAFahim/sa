import csv
import json
import os
import subprocess
import sys
import tempfile
import time
from pathlib import Path

project = Path(os.environ.get("SA_PROJECT", "/home/i/ruk2")).resolve()
args = [a for a in sys.argv[1:] if not a.startswith("--")]
stepped = "--stepped" in sys.argv


def default_scene():
    samples = project / "Assets/Samples/SA Reactions"
    for name in ("ReactionsDemo.unity", "ReactionsDemoUAL.unity"):
        matches = sorted(samples.glob(f"*/Reactions Demo/{name}"), reverse=True)
        if matches:
            return matches[0].relative_to(project).as_posix()
    return "Assets/ReactionsDemo/ReactionsDemo.unity"


scene = args[1] if len(args) > 1 else default_scene()
seconds = args[0] if args else "30"
telemetry = project / "Temp/sa/demo_telemetry.csv"


class UnityError(RuntimeError):
    def __init__(self, args, result):
        self.code = result.returncode
        message = f"Unity {' '.join(args[:2])} failed (exit {self.code}): {result.stderr.strip()}\n{result.stdout.strip()}"
        if args == ("editor.playmode", "start") and self.code in (6, 14):
            message += "\nPlay may have started; check the Editor before another run. Start was not retried."
        if args == ("editor.playmode", "stop"):
            message += "\nPlay state is unconfirmed; check the Editor before another run. Stop was not retried."
        super().__init__(message)


def unity(*args, timeout=120):
    result = subprocess.run(["unity", "command", "--caller", "plugin", "--skill", "unity-cli", "--project-path", str(project), "--result-only", f"--timeout={timeout}", *args], cwd=project, capture_output=True, text=True)
    if result.returncode:
        raise UnityError(args, result)
    return result.stdout


SET_STOP = """
foreach (var behaviour in UnityEngine.Object.FindObjectsByType<UnityEngine.MonoBehaviour>(UnityEngine.FindObjectsInactive.Include))
{
    if (behaviour == null || behaviour.GetType().Name != "ReactionsDemo")
        continue;
    var serialized = new UnityEditor.SerializedObject(behaviour);
    serialized.FindProperty("StopAfterSeconds").floatValue = SECONDS;
    serialized.ApplyModifiedPropertiesWithoutUndo();
    return "stop configured";
}
return "no ReactionsDemo in the open scene";
"""


def set_stop_after(seconds):
    if run_code(SET_STOP.replace("SECONDS", f"{float(seconds)}f"), timeout=120) != "stop configured":
        raise RuntimeError("ReactionsDemo did not acknowledge the stop time")
    print(f"stop after {seconds}")


PAUSE = """
var world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
if (world == null || !UnityEditor.EditorApplication.isPlaying)
    return "waiting";
var demo = UnityEngine.Object.FindFirstObjectByType<ReactionsDemo>();
if (demo == null || UnityEngine.Time.frameCount < 4)
    return "waiting";
UnityEditor.EditorApplication.isPaused = true;
world.GetExistingSystemManaged<Unity.Entities.UpdateWorldTimeSystem>().Enabled = false;
var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
var text = (System.Text.StringBuilder)typeof(ReactionsDemo).GetField("telemetry", flags).GetValue(demo);
text.Clear();
text.Append("time,mode,strength,pelvis_y,head_y,head_x,head_z,event,decision,feet,margin,distL,distR,jump,blend\\n");
typeof(ReactionsDemo).GetField("nextSample", flags).SetValue(demo, 0f);
System.AppDomain.CurrentDomain.SetData("sa.clock", (double)(float)typeof(ReactionsDemo).GetField("clock", flags).GetValue(demo));
return "paused";
"""

STEP = """
var world = Unity.Entities.World.DefaultGameObjectInjectionWorld;
var demo = UnityEngine.Object.FindFirstObjectByType<ReactionsDemo>();
var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
var clockField = typeof(ReactionsDemo).GetField("clock", flags);
var update = typeof(ReactionsDemo).GetMethod("Update", flags);
var clock = (double)System.AppDomain.CurrentDomain.GetData("sa.clock");
const float dt = 1f / 60f;
var init = world.GetExistingSystemManaged<Unity.Entities.InitializationSystemGroup>();
var sim = world.GetExistingSystemManaged<Unity.Entities.SimulationSystemGroup>();
var presentation = world.GetExistingSystemManaged<Unity.Entities.PresentationSystemGroup>();
for (var i = 0; i < FRAMES; i++)
{
    clock += dt;
    clockField.SetValue(demo, (float)(clock - UnityEngine.Time.deltaTime));
    update.Invoke(demo, null);
    world.SetTime(new Unity.Core.TimeData(clock, dt));
    init.Update();
    sim.Update();
    presentation.Update();
}
System.AppDomain.CurrentDomain.SetData("sa.clock", clock);
return "stepped=" + FRAMES;
"""


def run_code(text, timeout=240):
    with tempfile.TemporaryDirectory() as directory:
        code = Path(directory).resolve() / "snippet.cs"
        code.write_text(text, encoding="utf-8")
        result = json.loads(unity("script", "eval", "--file", str(code), timeout=timeout))
    if isinstance(result, dict):
        if result.get("errorCode") is not None:
            raise RuntimeError(f"Unity eval failed: {result['errorCode']}")
        result = result.get("result")
    if not isinstance(result, str):
        raise RuntimeError("Unity eval did not return a string")
    return result


def run_play(action):
    unity("editor.playmode", "start")
    try:
        action()
    except BaseException:
        try:
            unity("editor.playmode", "stop")
        except Exception as cleanup:
            print(f"Demo cleanup failed: {cleanup}", file=sys.stderr)
        raise
    unity("editor.playmode", "stop")


def wait_for_telemetry(polls):
    for _ in range(polls):
        if telemetry.is_file():
            return
        time.sleep(0.5)
    raise RuntimeError("Timed out waiting for demo telemetry")


def play_throttled():
    run_play(lambda: wait_for_telemetry(480))


def play_stepped(game_seconds):
    def advance():
        for _ in range(240):
            result = run_code(PAUSE)
            if result == "paused":
                break
            if result != "waiting":
                raise RuntimeError(f"Unexpected pause result: {result}")
            time.sleep(0.5)
        else:
            raise RuntimeError("Timed out waiting to pause the demo")
        remaining = int(float(game_seconds) * 60)
        while remaining > 0:
            chunk = min(600, remaining)
            if run_code(STEP.replace("FRAMES", str(chunk))) != f"stepped={chunk}":
                raise RuntimeError(f"Demo did not acknowledge {chunk} stepped frames")
            remaining -= chunk
    run_play(advance)
    wait_for_telemetry(40)


try:
    unity("scene", "open", "--path", scene)
    telemetry.unlink(missing_ok=True)
    if stepped:
        play_stepped(seconds)
    else:
        set_stop_after(seconds)
        play_throttled()
    unity("scene", "open", "--path", scene)
except UnityError as error:
    print(error, file=sys.stderr)
    sys.exit(error.code)
rows = [{k: (float(v) if k not in ("mode", "event") else v) for k, v in row.items()} for row in csv.DictReader(telemetry.open())]
if not rows:
    print("no telemetry rows")
    sys.exit(1)


def window(low, high):
    return [r for r in rows if low <= r["time"] < high]


checks = []
standing = window(2.5, 4.8)
height = sorted(r["pelvis_y"] for r in standing)[len(standing) // 2] if standing else 0.0
checks.append((f"stands before the first hit (pelvis {height:.2f} m)", 0.6 < height < 1.2 and all(abs(r["pelvis_y"] - height) < 0.08 for r in standing)))
shove = window(5.0, 6.5)
baseline = sum(r["head_x"] for r in standing) / len(standing), sum(r["head_z"] for r in standing) / len(standing)
deflection = max(((r["head_x"] - baseline[0]) ** 2 + (r["head_z"] - baseline[1]) ** 2) ** 0.5 for r in shove) if shove else 0
checks.append((f"light shove deflects the head ({deflection:.2f} m)", deflection > 0.05))
checks.append(("strength dips after a shove", bool(shove) and min(r["strength"] for r in shove) < 0.8))
checks.append(("no explosion", all(abs(r["pelvis_y"]) < 3 and abs(r["head_y"]) < 3 for r in rows)))
down = window(21.0, 23.5)
checks.append(("knockdown goes limp", any(r["mode"] == "Limp" for r in down)))
checks.append(("knockdown puts the pelvis on the floor", bool(down) and min(r["pelvis_y"] for r in down) < 0.4 * height))
after = window(26.0, 27.5)
checks.append(("recovers to standing", bool(after) and all(abs(r["pelvis_y"] - height) < 0.1 for r in after)))
blending = [r for r in rows if r["blend"] > 0]
pop = max((r["jump"] for r in blending[:2]), default=999.0)
checks.append((f"recovery is inertialized, no pop ({pop:.1f} deg in one frame)", bool(blending) and pop < 15.0))
failed = [name for name, ok in checks if not ok]
for name, ok in checks:
    print(("pass " if ok else "FAIL ") + name)
print(f"rows {len(rows)} span {rows[0]['time']:.1f}-{rows[-1]['time']:.1f}s")
sys.exit(1 if failed else 0)
