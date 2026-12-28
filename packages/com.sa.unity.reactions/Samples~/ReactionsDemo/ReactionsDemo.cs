using System.Collections.Generic;
using System.IO;
using System.Text;
using SA;
using SA.Humanoid;
using SA.Reactions;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Physics;
using Unity.Scenes;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using BoxCollider = Unity.Physics.BoxCollider;

[global::Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
public partial class ReactionsDemo : MonoBehaviour
{
    public float CycleSeconds = 28f;
    public bool Scripted = true;
    [Tooltip("Collect diagnostics in Play mode and write them to Temp/sa on exit.")]
    public bool WriteTelemetry = true;
    [Tooltip("Also record telemetry in players. Writes to the application data directory on scene exit.")]
    public bool RecordInPlayer;
    public bool HighRatePhysics;
    public string IdleName = "Idle";
    public string[] LocomotionNames = { "Kyle_Walk", "Kyle_Run", "Kyle_Sprint" };
    public string AdditiveName = "Kyle_Clap";
    public string InPlaceMaskName = "InPlace";
    public string UpperBodyMaskName = "UpperBody";
    public bool UseMasks = true;
    [Tooltip("Stop Play mode by itself after this many seconds of game time. 0 means never.")]
    public float StopAfterSeconds;
    [Tooltip("Floor in this scene. Standalone builds support from its position, tilt and size. In an additive scene, supply a matching host physics surface.")]
    public Transform Floor;

    World owner;
    SubScene sampleScene;
    bool identified;
    bool standalone;
    static ReactionsDemo standaloneDemo;
    ulong placementWorld;
    Entity floor;
    Entity stepEntity;
    bool createdStep;
    PhysicsStep previousStep;
    PhysicsStep installedStep;
    int previousRate;
    int previousSync;
    float previousTime;
    bool changedTime;
    readonly List<SystemHandle> disabled = new List<SystemHandle>();
    GUIStyle button;
    GUIStyle caption;
    GUIStyle hint;
    GUIStyle shadow;
    bool ready;
    float3 groundPoint;
    float3 groundUp;
    readonly HashSet<Entity> placed = new HashSet<Entity>();
    EntityManager manager;
    EntityQuery ragdolls;
    EntityQuery inertials;
    float clock;
    float lastHit = -100f;
    string lastHitLabel = "";
    StringBuilder telemetry;
    float nextSample;

    public string[] DisabledSystems = { "ShowcaseSystem", "HeadLookSystem" };

    void OnEnable()
    {
        SceneManager.sceneLoaded += SceneLoaded;
        BindWorld();
    }

    void IdentifyScene()
    {
        sampleScene = null;
        identified = true;
        foreach (var root in gameObject.scene.GetRootGameObjects())
            foreach (var sub in root.GetComponentsInChildren<SubScene>())
            {
                if (sampleScene != null)
                {
                    sampleScene = null;
                    return;
                }
                sampleScene = sub;
            }
    }

    void SceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (standalone && !ExclusiveScene())
            Release();
    }

    bool ExclusiveScene() => SceneManager.sceneCount == 1 && SceneManager.GetActiveScene() == gameObject.scene;

    bool SampleAvailable() => sampleScene != null && sampleScene.isActiveAndEnabled && sampleScene.AutoLoadScene
        && sampleScene.gameObject.scene == gameObject.scene && !sampleScene.SceneGUID.Equals(default(Unity.Entities.Hash128));

    bool Owns(Entity rig)
    {
        if (sampleScene == null || !manager.HasComponent<SceneTag>(rig))
            return false;
        var scene = SceneSystem.GetSceneEntity(owner.Unmanaged, sampleScene.SceneGUID);
        if (scene == Entity.Null || !manager.HasBuffer<ResolvedSectionEntity>(scene))
            return false;
        var section = manager.GetSharedComponent<SceneTag>(rig).SceneEntity;
        if (section == scene)
            return true;
        var sections = manager.GetBuffer<ResolvedSectionEntity>(scene, true);
        for (var i = 0; i < sections.Length; i++)
            if (section == sections[i].SectionEntity)
                return true;
        return false;
    }

    bool HasForeignBodies()
    {
        using var query = manager.CreateEntityQuery(new EntityQueryDesc
        {
            Any = new[] { ComponentType.ReadOnly<PhysicsCollider>(), ComponentType.ReadOnly<PhysicsVelocity>() }
        });
        if (query.IsEmptyIgnoreFilter)
            return false;
        using var bodies = query.ToEntityArray(Allocator.Temp);
        foreach (var body in bodies)
        {
            if (!manager.HasComponent<RagdollOwner>(body))
                return true;
            var root = manager.GetComponentData<RagdollOwner>(body).Rig;
            if (!manager.Exists(root) || !Owns(root))
                return true;
        }
        return false;
    }

    bool BindWorld()
    {
        var active = World.DefaultGameObjectInjectionWorld;
        if (!gameObject.scene.isLoaded)
            return false;
        if (!identified)
            IdentifyScene();
        var isolated = ExclusiveScene();
        if (owner != null && owner == active && owner.IsCreated && (!standalone || isolated))
        {
            if ((standalone && sampleScene == null) || SampleAvailable())
                return true;
            Release();
            return false;
        }
        Release();
        if (active == null || !active.IsCreated || (!isolated && !SampleAvailable()))
            return false;
        var group = active.GetExistingSystemManaged<FixedStepSimulationSystemGroup>();
        if (group == null)
            return false;
        if (placementWorld != active.Unmanaged.SequenceNumber)
        {
            placed.Clear();
            placementWorld = active.Unmanaged.SequenceNumber;
        }
        owner = active;
        manager = owner.EntityManager;
        var canRunAlone = isolated && standaloneDemo == null && !HasForeignBodies();
        if (!canRunAlone && !SampleAvailable())
        {
            owner = null;
            manager = default;
            return false;
        }
        var visual = Floor != null && Floor.gameObject.scene == gameObject.scene ? Floor : null;
        if (visual == null)
            foreach (var root in gameObject.scene.GetRootGameObjects())
                if (root.name == "Floor")
                {
                    visual = root.transform;
                    break;
                }
        var size = visual != null ? new float3(10f * math.abs(visual.lossyScale.x), 1f, 10f * math.abs(visual.lossyScale.z)) : new float3(60f, 1f, 60f);
        groundPoint = visual != null ? (float3)visual.position : float3.zero;
        groundUp = visual != null ? math.normalizesafe((float3)(visual.rotation * Vector3.up), new float3(0f, 1f, 0f)) : new float3(0f, 1f, 0f);
        if (canRunAlone)
            Claim(group, visual, size);
        ragdolls = manager.CreateEntityQuery(typeof(Ragdoll));
        inertials = manager.CreateEntityQuery(ComponentType.ReadWrite<TransitionIntent>(), ComponentType.ReadOnly<Rig>(), ComponentType.Exclude<Ragdoll>());
        if (standalone && WriteTelemetry && (Application.isEditor || RecordInPlayer))
            telemetry = new StringBuilder("time,mode,strength,pelvis_y,head_y,head_x,head_z,event,decision,feet,margin,distL,distR,jump,blend\n");
        return true;
    }

    void Claim(FixedStepSimulationSystemGroup group, Transform visual, float3 size)
    {
        standalone = true;
        standaloneDemo = this;
        previousRate = Application.targetFrameRate;
        previousSync = QualitySettings.vSyncCount;
        Application.targetFrameRate = 60;
        QualitySettings.vSyncCount = 0;
        DisableSystems(owner);
        previousTime = group.Timestep;
        changedTime = HighRatePhysics;
        if (changedTime)
            group.Timestep = 1f / 480f;
        using var settings = manager.CreateEntityQuery(ComponentType.ReadWrite<PhysicsStep>());
        createdStep = settings.IsEmpty;
        if (!createdStep)
        {
            stepEntity = settings.GetSingletonEntity();
            previousStep = manager.GetComponentData<PhysicsStep>(stepEntity);
        }
        var step = createdStep ? PhysicsStep.Default : previousStep;
        step.SubstepCount = HighRatePhysics ? 1 : 4;
        step.SolverIterationCount = HighRatePhysics ? 8 : 16;
        installedStep = step;
        if (createdStep)
            stepEntity = manager.CreateSingleton(step);
        else
            manager.SetComponentData(stepEntity, step);
        var ground = BoxCollider.Create(new BoxGeometry { Center = new float3(0f, -0.5f, 0f), Orientation = quaternion.identity, Size = size, BevelRadius = 0f }, CollisionFilter.Default, new Unity.Physics.Material { Friction = 0.9f, Restitution = 0f, CollisionResponse = CollisionResponsePolicy.Collide });
        floor = manager.CreateEntity(typeof(LocalTransform), typeof(PhysicsCollider), typeof(PhysicsWorldIndex));
        manager.SetComponentData(floor, LocalTransform.FromPositionRotation(groundPoint, visual != null ? (quaternion)visual.rotation : quaternion.identity));
        manager.SetComponentData(floor, new PhysicsCollider { Value = ground });
        manager.AddComponentData(floor, new RagdollRefitTag { Owned = ground });
    }

    static void StopPlaying()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#endif
    }

    void DisableSystems(World world)
    {
        foreach (var name in DisabledSystems)
            foreach (var assembly in UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies())
            {
                var type = assembly.GetType(name);
                if (type == null)
                    continue;
                var handle = world.Unmanaged.GetExistingUnmanagedSystem(type);
                if (handle == SystemHandle.Null || !world.Unmanaged.ResolveSystemStateRef(handle).Enabled)
                    continue;
                disabled.Add(handle);
                world.Unmanaged.ResolveSystemStateRef(handle).Enabled = false;
            }
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= SceneLoaded;
        Release();
        sampleScene = null;
        identified = false;
    }

    void Release()
    {
        if (owner == null)
            return;
        if (standalone)
            ReleasePhysics();
        if (owner.IsCreated)
        {
            ragdolls.Dispose();
            inertials.Dispose();
        }
        owner = null;
        manager = default;
        ragdolls = default;
        inertials = default;
        ready = false;
        lastBones = null;
        jumpMax = 0f;
        if (telemetry != null)
        {
            var folder = Application.isEditor ? "Temp/sa" : Path.Combine(Application.persistentDataPath, "sa");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "demo_telemetry.csv"), telemetry.ToString());
            telemetry = null;
        }
    }

    void ReleasePhysics()
    {
        if (Application.targetFrameRate == 60)
            Application.targetFrameRate = previousRate;
        if (QualitySettings.vSyncCount == 0)
            QualitySettings.vSyncCount = previousSync;
        if (owner.IsCreated)
        {
            if (manager.Exists(floor))
                manager.DestroyEntity(floor);
            if (manager.Exists(stepEntity) && manager.HasComponent<PhysicsStep>(stepEntity))
            {
                var current = manager.GetComponentData<PhysicsStep>(stepEntity);
                if (createdStep && current.Equals(installedStep))
                    manager.DestroyEntity(stepEntity);
                else if (!createdStep)
                {
                    if (current.SolverIterationCount == installedStep.SolverIterationCount)
                        current.SolverIterationCount = previousStep.SolverIterationCount;
                    if (current.SubstepCount == installedStep.SubstepCount)
                        current.SubstepCount = previousStep.SubstepCount;
                    manager.SetComponentData(stepEntity, current);
                }
            }
            if (changedTime)
            {
                var group = owner.GetExistingSystemManaged<FixedStepSimulationSystemGroup>();
                if (group != null && group.Timestep == 1f / 480f)
                    group.Timestep = previousTime;
            }
            foreach (var handle in disabled)
                if (owner.Unmanaged.IsSystemValid(handle))
                    owner.Unmanaged.ResolveSystemStateRef(handle).Enabled = true;
        }
        disabled.Clear();
        floor = Entity.Null;
        stepEntity = Entity.Null;
        createdStep = false;
        changedTime = false;
        standalone = false;
        if (ReferenceEquals(standaloneDemo, this))
            standaloneDemo = null;
    }

    void Update()
    {
        if (!BindWorld())
            return;
        clock += Time.deltaTime;
        if (standalone && StopAfterSeconds > 0f && clock >= StopAfterSeconds)
            StopPlaying();
        var cycle = clock % math.max(0.1f, CycleSeconds);
        PlaceOnGround();
        DriveInertial(cycle);
        DriveRagdoll(cycle);
        ScriptedHits(cycle);
        ManualHits();
        if (telemetry != null)
        {
            TrackJump();
            Sample();
        }
    }

    void PlaceOnGround()
    {
        PlaceOnGround(inertials);
        PlaceOnGround(ragdolls);
    }

    void PlaceOnGround(EntityQuery query)
    {
        using var rigs = query.ToEntityArray(Allocator.Temp);
        foreach (var rig in rigs)
        {
            if (!Owns(rig))
                continue;
            if (!placed.Add(rig) || !manager.HasComponent<LocalTransform>(rig))
                continue;
            var transform = manager.GetComponentData<LocalTransform>(rig);
            transform.Position.y += GroundHeight(transform.Position.x, transform.Position.z);
            manager.SetComponentData(rig, transform);
        }
    }

    float GroundHeight(float x, float z) =>
        groundUp.y > 0.01f ? groundPoint.y - (groundUp.x * (x - groundPoint.x) + groundUp.z * (z - groundPoint.z)) / groundUp.y : 0f;

    void DriveInertial(float cycle)
    {
        using var rigs = inertials.ToEntityArray(Allocator.Temp);
        foreach (var rig in rigs)
        {
            if (!Owns(rig))
                continue;
            var clips = manager.GetBuffer<ClipAsset>(rig, true);
            var masks = manager.GetBuffer<MaskAsset>(rig, true);
            var options = UseMasks ? PlayOptions.Default.WithMask(Names.Mask(masks, InPlaceMaskName)) : PlayOptions.Default;
            var segment = (int)(cycle / 4f);
            var name = segment switch { 1 => LocomotionNames[0], 2 => LocomotionNames[1], 3 => LocomotionNames[2], 4 => LocomotionNames[1], 5 => LocomotionNames[0], _ => IdleName };
            var states = manager.GetBuffer<ClipState>(rig);
            var intents = manager.GetBuffer<TransitionIntent>(rig);
            TransitionPlayback.PlaySynced(ref states, ref intents, (uint)(segment + 1), Names.Clip(clips, name), 0.4f, options);
        }
    }

    void DriveRagdoll(float cycle)
    {
        ready = false;
        using var rigs = ragdolls.ToEntityArray(Allocator.Temp);
        foreach (var rig in rigs)
        {
            if (!Owns(rig))
                continue;
            ready |= manager.GetComponentData<Ragdoll>(rig).Spawned == 1;
            var clips = manager.GetBuffer<ClipAsset>(rig, true);
            var masks = manager.GetBuffer<MaskAsset>(rig, true);
            var states = manager.GetBuffer<ClipState>(rig);
            if (manager.GetComponentData<Ragdoll>(rig).Mode != RagdollMode.GetUp)
                Playback.Play(ref states, Names.Clip(clips, IdleName), PlayOptions.Default);
            if (!string.IsNullOrEmpty(AdditiveName) && cycle > 14f && cycle < 18f)
                Playback.CrossFade(ref states, Names.Clip(clips, AdditiveName), 0.3f, PlayOptions.Default.WithLayer(1).WithMode(ClipMode.Additive).WithMask(UseMasks ? Names.Mask(masks, UpperBodyMaskName) : MaskId.Full));
            else
                Playback.Stop(ref states, 1, 0.3f);
        }
    }

    readonly bool[] done = new bool[4];
    int cycleIndex;

    void ScriptedHits(float cycle)
    {
        var index = (int)(clock / math.max(0.1f, CycleSeconds));
        if (index != cycleIndex)
        {
            cycleIndex = index;
            System.Array.Clear(done, 0, done.Length);
        }
        Fire(cycle, 0, 5f);
        Fire(cycle, 1, 9f);
        Fire(cycle, 2, 12f);
        Fire(cycle, 3, 20f);
    }

    void Fire(float cycle, int id, float at)
    {
        if (cycle < at || done[id])
            return;
        done[id] = true;
        if (Scripted)
            ApplyHit(id);
    }

    void ManualHits()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null)
            return;
        if (keyboard.digit1Key.wasPressedThisFrame) ApplyHit(0);
        if (keyboard.digit2Key.wasPressedThisFrame) ApplyHit(1);
        if (keyboard.digit3Key.wasPressedThisFrame) ApplyHit(2);
        if (keyboard.digit4Key.wasPressedThisFrame) ApplyHit(3);
    }

    void ApplyHit(int id)
    {
        if (!ready)
            return;
        switch (id)
        {
            case 0: Hit(Role.Torso, new float3(-1f, 0.1f, 0f), 150f, "light shove from the right"); break;
            case 1: Hit(Role.Torso, new float3(0f, 0.1f, -1f), 240f, "shove from the front"); break;
            case 2: Hit(Role.Head, new float3(1f, 0.2f, 0.3f), 160f, "hit to the head"); break;
            case 3: Hit(Role.Torso, new float3(-0.3f, 0.25f, -1f), 330f, "knockdown"); break;
        }
    }

    public void Hit(Role role, float3 direction, float impulse, string label)
    {
        if (owner == null || !owner.IsCreated || owner != World.DefaultGameObjectInjectionWorld || !SampleAvailable())
            return;
        using var rigs = ragdolls.ToEntityArray(Allocator.Temp);
        foreach (var rig in rigs)
        {
            if (!Owns(rig))
                continue;
            var bodies = manager.GetBuffer<RagdollBody>(rig, true);
            if (bodies.Length <= (int)role)
                continue;
            var transform = manager.GetComponentData<LocalTransform>(bodies[(int)role].Body);
            manager.GetBuffer<RagdollHit>(rig).Add(new RagdollHit { Role = (int)role, Impulse = math.normalize(direction) * impulse, Point = transform.Position });
        }
        lastHit = clock;
        lastHitLabel = label;
    }

    quaternion[] lastBones;
    float jumpMax;

    void TrackJump()
    {
        using var rigs = ragdolls.ToEntityArray(Allocator.Temp);
        foreach (var rig in rigs)
        {
            if (!Owns(rig))
                continue;
            var bones = manager.GetBuffer<BoneEntity>(rig, true);
            var fresh = lastBones == null || lastBones.Length != bones.Length;
            if (fresh)
                lastBones = new quaternion[bones.Length];
            for (var b = 0; b < bones.Length; b++)
            {
                var rotation = manager.GetComponentData<LocalTransform>(bones[b].Value).Rotation;
                if (!fresh)
                    jumpMax = math.max(jumpMax, math.degrees(2f * math.acos(math.min(1f, math.abs(math.dot(rotation.value, lastBones[b].value))))));
                lastBones[b] = rotation;
            }
        }
    }

    void Sample()
    {
        if (clock < nextSample)
            return;
        nextSample = clock + 0.1f;
        using var rigs = ragdolls.ToEntityArray(Allocator.Temp);
        foreach (var rig in rigs)
        {
            if (!Owns(rig))
                continue;
            var ragdoll = manager.GetComponentData<Ragdoll>(rig);
            var bodies = manager.GetBuffer<RagdollBody>(rig, true);
            if (ragdoll.Spawned != 1 || bodies.Length < Roles.Count)
                continue;
            var pelvis = manager.GetComponentData<LocalTransform>(bodies[(int)Role.Pelvis].Body).Position;
            var head = manager.GetComponentData<LocalTransform>(bodies[(int)Role.Head].Body).Position;
            telemetry.Append($"{clock:F2},{ragdoll.Mode},{ragdoll.Strength:F2},{pelvis.y:F3},{head.y:F3},{head.x - pelvis.x:F3},{head.z - pelvis.z:F3},{(clock - lastHit < 0.15f ? lastHitLabel : "")},{(manager.HasComponent<BalanceControl>(rig) ? manager.GetComponentData<BalanceControl>(rig).Decision : -1)},{(manager.HasComponent<BalanceControl>(rig) ? manager.GetComponentData<BalanceControl>(rig).FootContacts : -1)},{(manager.HasComponent<BalanceControl>(rig) ? manager.GetComponentData<BalanceControl>(rig).Margin : 0f):F2},{(manager.HasComponent<BalanceControl>(rig) ? manager.GetComponentData<BalanceControl>(rig).DistanceLeft : 0f):F3},{(manager.HasComponent<BalanceControl>(rig) ? manager.GetComponentData<BalanceControl>(rig).DistanceRight : 0f):F3},{jumpMax:F1},{ragdoll.BlendLeft:F2}\n");
            jumpMax = 0f;
        }
    }

    void Label(Rect rect, string text, GUIStyle style)
    {
        shadow.fontSize = style.fontSize;
        shadow.fontStyle = style.fontStyle;
        GUI.Label(new Rect(rect.x + 1.5f, rect.y + 1.5f, rect.width, rect.height), text, shadow);
        GUI.Label(rect, text, style);
    }

    void OnGUI()
    {
        if (owner == null || !SampleAvailable())
            return;
        if (button == null)
        {
            button = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold };
            caption = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold };
            hint = new GUIStyle(GUI.skin.label);
            shadow = new GUIStyle(GUI.skin.label);
            shadow.normal.textColor = new Color(0f, 0f, 0f, .85f);
        }
        var safe = Screen.safeArea;
        var scale = Mathf.Min(safe.width, safe.height) / 720f;
        var left = safe.xMin + 20 * scale;
        var top = Screen.height - safe.yMax + 16 * scale;
        var width = Mathf.Min(558 * scale, safe.width - 160 * scale);
        var color = GUI.color;
        GUI.color = new Color(.03f, .07f, .12f, .91f);
        GUI.DrawTexture(new Rect(left - 12 * scale, top - 6 * scale, width + 24 * scale, (StopAfterSeconds > 0f ? 126 : 90) * scale), Texture2D.whiteTexture);
        GUI.color = color;
        caption.fontSize = Mathf.RoundToInt(24 * scale);
        button.fontSize = Mathf.RoundToInt(21 * scale);
        hint.fontSize = Mathf.RoundToInt(20 * scale);
        Label(new Rect(left, top, width, 40 * scale), "Inertial blends   /   Active ragdoll", caption);
        var info = !ready ? "Waiting for the ragdoll" : clock - lastHit < 2f ? lastHitLabel
            : Scripted ? "Automatic hits on. Tap a hit or use keys 1–4." : "Tap a hit or use keys 1–4.";
        Label(new Rect(left, top + 39 * scale, width, 36 * scale), info, hint);
        if (standalone && StopAfterSeconds > 0f)
            Label(new Rect(left, top + 75 * scale, width, 36 * scale), $"Playback will stop after {StopAfterSeconds:F0} s.", hint);
        var row = Mathf.Min(safe.width - 40 * scale, 910 * scale);
        var rect = new Rect(safe.center.x - row * .5f, Screen.height - safe.yMin - 98 * scale, row / 5f - 5 * scale, 65 * scale);
        var enabled = GUI.enabled;
        GUI.enabled = enabled && ready;
        if (GUI.Button(rect, "Shove", button)) ApplyHit(0);
        rect.x += row / 5f;
        if (GUI.Button(rect, "Front", button)) ApplyHit(1);
        rect.x += row / 5f;
        if (GUI.Button(rect, "Head", button)) ApplyHit(2);
        rect.x += row / 5f;
        if (GUI.Button(rect, "Knockdown", button)) ApplyHit(3);
        rect.x += row / 5f;
        GUI.enabled = enabled;
        if (GUI.Button(rect, Scripted ? "Auto on" : "Auto off", button)) Scripted = !Scripted;
    }
}
