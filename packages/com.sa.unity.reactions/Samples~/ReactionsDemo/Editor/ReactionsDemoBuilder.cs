using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using SA;
using SA.Editor;
using SA.Reactions;
using Unity.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: InternalsVisibleTo("ReactionsDemo.Tests.Editor")]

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
        var active = EditorSceneManager.GetActiveScene().path == path;
        if (!active && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            return;
        if (active || AssetDatabase.LoadAssetAtPath<SceneAsset>(path) != null)
        {
            if (name == "ReactionsDemoUAL")
                EnsureUalGetUp(directory + "UAL Ragdoll.prefab");
            if (active)
                return;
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

    internal static string BuildUal(string directory)
    {
        const string name = "ReactionsDemoUAL";
        directory = directory.TrimEnd('/', '\\') + "/";
        EnsureUalGetUp(directory + "UAL Ragdoll.prefab");
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(directory + name + ".unity") != null)
            return "built " + directory + name + ".unity";
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(UalModels + "UAL1_Standard.fbx");
        if (model == null)
            return "Install the Humanoid Clips package, then choose Build Reactions Demo (UAL).";
        EnsureFolder(directory);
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

    static void EnsureFolder(string directory)
    {
        var trimmed = directory.TrimEnd('/');
        if (AssetDatabase.IsValidFolder(trimmed))
            return;
        var slash = trimmed.LastIndexOf('/');
        if (slash > 0)
            EnsureFolder(trimmed.Substring(0, slash));
        if (slash >= 0)
            AssetDatabase.CreateFolder(trimmed.Substring(0, slash), trimmed.Substring(slash + 1));
    }

    static string Compose(string directory, string name, GameObject ragdoll, GameObject inertial, Action<ReactionsDemo> configure)
    {
        var subPath = directory + name + "Sub.unity";
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(subPath) == null)
            InOwnedScene(directory, sub =>
            {
                Place(ragdoll, sub, new Vector3(-1f, 0f, 0f));
                Place(inertial, sub, new Vector3(1.4f, 0f, 0f));
                SaveOwnedScene(sub, subPath);
                return true;
            });
        var subAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(subPath);
        if (subAsset == null)
        {
            AssetDatabase.ImportAsset(subPath, ImportAssetOptions.ForceSynchronousImport);
            subAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(subPath);
            if (subAsset == null)
                throw new InvalidOperationException("Could not load the newly saved sample subscene.");
        }
        var path = directory + name + ".unity";
        InOwnedScene(directory, main =>
        {
            var camera = ObjectFactory.CreateGameObject(main, HideFlags.None, "Main Camera", typeof(Camera), typeof(AudioListener));
            camera.tag = "MainCamera";
            camera.transform.position = new Vector3(0.2f, 1.25f, 5.4f);
            camera.transform.rotation = Quaternion.LookRotation(new Vector3(0.2f, 0.95f, 0f) - camera.transform.position);
            camera.GetComponent<Camera>().fieldOfView = 38f;
            var light = ObjectFactory.CreateGameObject(main, HideFlags.None, "Directional Light", typeof(Light)).GetComponent<Light>();
            light.type = LightType.Directional;
            light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.Euler(48f, 155f, 0f);

            var floor = InScene(GameObject.CreatePrimitive(PrimitiveType.Plane), main);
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
            var holder = ObjectFactory.CreateGameObject(main, HideFlags.None, "Subscene");
            var sub = holder.AddComponent<SubScene>();
            sub.SceneAsset = subAsset;
            sub.AutoLoadScene = true;
            var demo = ObjectFactory.CreateGameObject(main, HideFlags.None, "Reactions Demo", typeof(ReactionsDemo)).GetComponent<ReactionsDemo>();
            demo.Floor = floor.transform;
            configure(demo);
            SaveOwnedScene(main, path);
            return true;
        });
        return "built " + path;
    }

    internal static void CopySceneTemplate(string path)
    {
        var template = OutputFolder() + "Editor/ReactionsBuildTemplate.unity";
        if (!AssetDatabase.CopyAsset(template, path))
            throw new InvalidOperationException("Could not copy the sample scene template to " + path + ".");
    }

    static T InOwnedScene<T>(string directory, Func<Scene, T> build)
    {
        var previous = SceneManager.GetActiveScene();
        if (!previous.IsValid() || !previous.isLoaded)
            throw new InvalidOperationException("An active Editor scene is required before creating sample scratch scenes.");
        var selection = Selection.objects;
        var path = AssetDatabase.GenerateUniqueAssetPath(directory + "ReactionsBuildScratch.unity");
        CopySceneTemplate(path);
        try
        {
            var scratch = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            if (!scratch.IsValid() || !scratch.isLoaded || scratch.path != path || scratch.rootCount != 0 ||
                (SceneManager.GetActiveScene() != scratch && !SceneManager.SetActiveScene(scratch)))
                throw new InvalidOperationException("Could not open an empty owned sample scratch scene at " + path + ".");
            return build(scratch);
        }
        finally
        {
            try
            {
                try
                {
                    if (previous.IsValid() && previous.isLoaded && SceneManager.GetActiveScene() != previous)
                        SceneManager.SetActiveScene(previous);
                }
                finally
                {
                    var owned = SceneManager.GetSceneByPath(path);
                    if (owned.IsValid() && owned.isLoaded && !EditorSceneManager.CloseScene(owned, true))
                        throw new InvalidOperationException("Could not close the sample scratch scene at " + path + ".");
                    if (!AssetDatabase.DeleteAsset(path))
                        throw new InvalidOperationException("Could not delete the sample scratch scene at " + path + ".");
                }
            }
            finally
            {
                if (!selection.SequenceEqual(Selection.objects))
                    Selection.objects = selection;
            }
        }
    }

    static void SaveOwnedScene(Scene scene, string path)
    {
        if (!EditorSceneManager.SaveScene(scene, path, saveAsCopy: true))
            throw new InvalidOperationException("Could not save the sample scratch scene to " + path + ".");
    }

    static GameObject InScene(GameObject root, Scene scene)
    {
        if (root.scene != scene)
            SceneManager.MoveGameObjectToScene(root, scene);
        return root;
    }

    static GameObject MakeUalPrefab(string directory, GameObject model, string name, bool ragdoll)
    {
        return InOwnedScene(directory, scene =>
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            instance.name = name;
            var rig = CharacterSetup.Configure(instance);
            var extra = AssetDatabase.LoadAssetAtPath<GameObject>(UalModels + "UAL2_Standard.fbx");
            if (extra != null)
                rig.AnimationLibraries.Add(extra);
            rig.Engine = Engine.Cpu;
            var clips = AnimationDiscovery.Clips(rig);
            rig.Autoplay = clips.Find(clip => clip.name == "Idle_Loop");
            rig.Inertialize = true;
            rig.FootIK = !ragdoll;
            if (ragdoll)
            {
                var authoring = instance.AddComponent<RagdollAuthoring>();
                WireUalGetUp(rig, authoring);
            }
            return PrefabUtility.SaveAsPrefabAsset(instance, directory + name + ".prefab");
        });
    }

    static void EnsureUalGetUp(string prefabPath)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null)
            return;
        var contents = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            var rig = contents.GetComponent<RigAuthoring>();
            var ragdoll = contents.GetComponent<RagdollAuthoring>();
            if (rig == null || ragdoll == null)
                return;
            var changed = false;
            var extra = AssetDatabase.LoadAssetAtPath<GameObject>(UalModels + "UAL2_Standard.fbx");
            if (extra != null && !rig.AnimationLibraries.Contains(extra))
            {
                rig.AnimationLibraries.Add(extra);
                changed = true;
            }
            if (!rig.Inertialize)
            {
                rig.Inertialize = true;
                changed = true;
            }
            if (WireUalGetUp(rig, ragdoll))
                changed = true;
            if (changed)
                PrefabUtility.SaveAsPrefabAsset(contents, prefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    static bool WireUalGetUp(RigAuthoring rig, RagdollAuthoring ragdoll)
    {
        var clips = AnimationDiscovery.Clips(rig);
        var layToIdle = clips.Find(clip => clip.name == "LayToIdle");
        var idle = clips.Find(clip => clip.name == "Idle_Loop");
        var changed = false;
        if (ragdoll.GetUpFromBack == null && layToIdle != null)
        {
            ragdoll.GetUpFromBack = layToIdle;
            changed = true;
        }
        if (ragdoll.StandAfterGetUp == null && idle != null)
        {
            ragdoll.StandAfterGetUp = idle;
            changed = true;
        }
        return changed;
    }

    static GameObject MakePrefab(string directory, GameObject source, string name, AvatarMask upper, bool ragdoll)
    {
        return InOwnedScene(directory, scene =>
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source, scene);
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
            return PrefabUtility.SaveAsPrefabAsset(instance, path);
        });
    }

    static void Place(GameObject prefab, UnityEngine.SceneManagement.Scene scene, Vector3 position)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
        go.transform.position = position;
        if (go.GetComponent<RagdollAuthoring>() == null)
        {
            var ik = go.AddComponent<SA.IK.IKAuthoring>();
            ik.HeadTarget = Target(scene, go.name + " Head Target", position + new Vector3(0f, 1.7f, 2f), new Vector3(0.6f, 0.1f, 0f));
            ik.HeadAngle = 45f;
            ik.ReachTargets = new List<SA.IK.LimbTarget>
            {
                new SA.IK.LimbTarget { Limb = SA.IK.Limb.LeftArm, Target = Target(scene, go.name + " Hand Target", position + new Vector3(-0.6f, 1.1f, 0.5f), new Vector3(0.1f, 0.15f, 0.1f)), Weight = 0.8f }
            };
        }
    }

    static Transform Target(Scene scene, string name, Vector3 position, Vector3 range)
    {
        var target = ObjectFactory.CreateGameObject(scene, HideFlags.None, name);
        target.transform.position = position;
        var motion = target.AddComponent<SA.IK.IKTargetMotionAuthoring>();
        motion.Range = range;
        return target.transform;
    }
}
