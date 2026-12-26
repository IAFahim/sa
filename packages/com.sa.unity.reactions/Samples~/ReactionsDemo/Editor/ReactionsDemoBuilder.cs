using System;
using System.Collections.Generic;
using System.IO;
using SA;
using SA.Editor;
using SA.Reactions;
using Unity.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class ReactionsDemoBuilder
{
    const string Source = "Assets/SA Demo/Kyle SA Cpu.prefab";
    const string UpperBodyMask = "Assets/SA Demo/UpperBody.mask";
    const string UalModels = "Packages/com.humanoid.clips/Models/";
    static readonly string[] UalLocomotion = { "Walk_Loop", "Jog_Fwd_Loop", "Sprint_Loop" };
    const string KyleMissing = "Robot Kyle is not in this project (" + Source + " and " + UpperBodyMask + "), so this built the Humanoid Clips version instead. Add those two assets and choose this menu again to build the Kyle version.";

    [MenuItem("Tools/SA/Build Reactions Demo")]
    static void OpenKyle() => OpenOrBuild("ReactionsDemo", Build);

    [MenuItem("Tools/SA/Build Reactions Demo (UAL)")]
    static void OpenUal() => OpenOrBuild("ReactionsDemoUAL", BuildUal);

    static void OpenOrBuild(string name, Func<string, string> build)
    {
        var directory = OutputFolder();
        var path = directory + name + ".unity";
        if (EditorSceneManager.GetActiveScene().path == path || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null)
        {
            EditorSceneManager.OpenScene(path);
            Debug.Log($"SA: opened '{path}'.");
            return;
        }
        var result = build(directory);
        var built = AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null ? path : directory + "ReactionsDemoUAL.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(built) != null && EditorSceneManager.GetActiveScene().path != built)
            EditorSceneManager.OpenScene(built);
        if (result.StartsWith("built ", StringComparison.Ordinal))
            Debug.Log("SA: " + result);
        else
            Debug.LogWarning("SA: " + result);
    }

    public static string Build() => Build(OutputFolder());

    static string Build(string directory)
    {
        const string name = "ReactionsDemo";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(directory + name + ".unity") != null)
            return "built " + directory + name + ".unity";
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(Source);
        var upper = AssetDatabase.LoadAssetAtPath<AvatarMask>(UpperBodyMask);
        if (source == null || upper == null)
        {
            var ual = BuildUal(directory);
            return ual.StartsWith("built ", StringComparison.Ordinal) ? KyleMissing + " " + ual : ual;
        }
        var ragdoll = AssetDatabase.LoadAssetAtPath<GameObject>(directory + "Kyle Ragdoll.prefab") ?? MakePrefab(directory, source, "Kyle Ragdoll", upper, true);
        var inertial = AssetDatabase.LoadAssetAtPath<GameObject>(directory + "Kyle Inertial.prefab") ?? MakePrefab(directory, source, "Kyle Inertial", upper, false);
        return Compose(directory, name, ragdoll, inertial, _ => { });
    }

    public static string BuildUal() => BuildUal(OutputFolder());

    static string BuildUal(string directory)
    {
        const string name = "ReactionsDemoUAL";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(directory + name + ".unity") != null)
            return "built " + directory + name + ".unity";
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(UalModels + "UAL1_Standard.fbx");
        if (model == null)
            return "Install the Humanoid Clips package, then choose Build Reactions Demo (UAL).";
        var ragdoll = AssetDatabase.LoadAssetAtPath<GameObject>(directory + "UAL Ragdoll.prefab") ?? MakeUalPrefab(directory, model, "UAL Ragdoll", true);
        var inertial = AssetDatabase.LoadAssetAtPath<GameObject>(directory + "UAL Inertial.prefab") ?? MakeUalPrefab(directory, model, "UAL Inertial", false);
        return Compose(directory, name, ragdoll, inertial, demo =>
        {
            demo.IdleName = "Idle_Loop";
            demo.LocomotionNames = UalLocomotion;
            demo.AdditiveName = "";
            demo.UseMasks = false;
        });
    }

    static string OutputFolder()
    {
        foreach (var guid in AssetDatabase.FindAssets("ReactionsDemoBuilder t:MonoScript", new[] { "Assets" }))
        {
            var script = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetDatabase.LoadAssetAtPath<MonoScript>(script)?.GetClass() != typeof(ReactionsDemoBuilder))
                continue;

            var editorFolder = Path.GetDirectoryName(script);
            var sampleFolder = Path.GetDirectoryName(editorFolder);
            if (!string.IsNullOrEmpty(sampleFolder))
                return sampleFolder.Replace('\\', '/') + "/";
        }

        throw new InvalidOperationException("Import the Reactions Demo sample before building it.");
    }

    static string Compose(string directory, string name, GameObject ragdoll, GameObject inertial, Action<ReactionsDemo> configure)
    {
        var subPath = directory + name + "Sub.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(subPath) == null)
        {
            var subScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Place(ragdoll, subScene, new Vector3(-1f, 0f, 0f));
            Place(inertial, subScene, new Vector3(1.4f, 0f, 0f));
            if (!EditorSceneManager.SaveScene(subScene, subPath))
                return "Could not save " + subPath + ".";
        }
        var main = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        foreach (var root in main.GetRootGameObjects())
        {
            if (root.TryGetComponent(out Light light) && light.type == LightType.Directional)
                root.transform.rotation = Quaternion.Euler(48f, 155f, 0f);
            if (root.name == "Main Camera")
            {
                root.transform.position = new Vector3(0.2f, 1.25f, 5.4f);
                root.transform.rotation = Quaternion.LookRotation(new Vector3(0.2f, 0.95f, 0f) - root.transform.position);
                root.GetComponent<Camera>().fieldOfView = 38f;
            }
        }
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Floor";
        floor.transform.localScale = new Vector3(2f, 1f, 2f);
        UnityEngine.Object.DestroyImmediate(floor.GetComponent<Collider>());
        var materialPath = directory + "Floor.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null)
        {
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.SetColor("_BaseColor", new Color(0.33f, 0.36f, 0.4f));
            AssetDatabase.CreateAsset(material, materialPath);
        }
        floor.GetComponent<MeshRenderer>().sharedMaterial = material;
        var holder = new GameObject("Subscene");
        var sub = holder.AddComponent<SubScene>();
        sub.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(subPath);
        sub.AutoLoadScene = true;
        var demo = new GameObject("Reactions Demo").AddComponent<ReactionsDemo>();
        configure(demo);
        var mainPath = directory + name + ".unity";
        return EditorSceneManager.SaveScene(main, mainPath)
            ? "built " + mainPath
            : "Could not save " + mainPath + ".";
    }

    static GameObject MakeUalPrefab(string directory, GameObject model, string name, bool ragdoll)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
        PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        instance.name = name;
        var rig = CharacterSetup.Configure(instance);
        var extra = AssetDatabase.LoadAssetAtPath<GameObject>(UalModels + "UAL2_Standard.fbx");
        if (extra != null)
            rig.AnimationLibraries.Add(extra);
        rig.Engine = Engine.Cpu;
        rig.Autoplay = AnimationDiscovery.Clips(rig).Find(clip => clip.name == "Idle_Loop");
        rig.Inertialize = true;
        rig.FootIK = !ragdoll;
        if (ragdoll)
            instance.AddComponent<RagdollAuthoring>();
        var saved = PrefabUtility.SaveAsPrefabAsset(instance, directory + name + ".prefab");
        UnityEngine.Object.DestroyImmediate(instance);
        return saved;
    }

    static GameObject MakePrefab(string directory, GameObject source, string name, AvatarMask upper, bool ragdoll)
    {
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
        PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        instance.name = name;
        var rig = CharacterSetup.Configure(instance);
        rig.Masks = new List<AvatarMask> { upper };
        rig.InPlace = true;
        rig.Inertialize = true;
        rig.FootIK = !ragdoll;
        if (ragdoll)
            instance.AddComponent<RagdollAuthoring>();
        var path = directory + name + ".prefab";
        var asset = PrefabUtility.SaveAsPrefabAsset(instance, path);
        UnityEngine.Object.DestroyImmediate(instance);
        return asset;
    }

    static void Place(GameObject prefab, UnityEngine.SceneManagement.Scene scene, Vector3 position)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        go.transform.position = position;
        if (go.GetComponent<RagdollAuthoring>() == null)
        {
            var ik = go.AddComponent<SA.IK.IKAuthoring>();
            ik.HeadTarget = Target(go.name + " Head Target", position + new Vector3(0f, 1.7f, 2f), new Vector3(0.6f, 0.1f, 0f));
            ik.HeadAngle = 45f;
            ik.ReachTargets = new List<SA.IK.LimbTarget>
            {
                new SA.IK.LimbTarget { Limb = SA.IK.Limb.LeftArm, Target = Target(go.name + " Hand Target", position + new Vector3(-0.6f, 1.1f, 0.5f), new Vector3(0.1f, 0.15f, 0.1f)), Weight = 0.8f }
            };
        }
    }

    static Transform Target(string name, Vector3 position, Vector3 range)
    {
        var target = new GameObject(name);
        target.transform.position = position;
        var motion = target.AddComponent<SA.IK.IKTargetMotionAuthoring>();
        motion.Range = range;
        return target.transform;
    }
}
