using System;
using System.IO;
using System.Linq;
using SA.Editor;
using SA.Tl.Editor;
using Tl.Generated;
using Tl.Unity;
using Tl.Unity.Editor;
using Unity.Scenes;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Timeline;
using UnityEngine.UIElements;

namespace SA.Tl.ClipSwitcher.Editor
{
    public static class ClipSwitcherBuilder
    {
        public const string Menu = "Tools/SA/Build Clip Switcher";
        public const string Models = "Packages/com.humanoid.clips/Models/";
        const string SceneFile = "Clip Switcher.unity";
        const string CharacterSceneFile = "Clip Switcher Character.unity";
        const string TimelineFile = "Clip Switcher.playable";
        const string PrefabFile = "Clip Switcher Character.prefab";
        const string PanelFile = "Clip Switcher Panel Settings.asset";
        const string ThemeFile = "Clip Switcher Theme.tss";

        static readonly (string clip, double start)[] Show =
        {
            ("Idle_Loop", 0), ("Walk_Loop", 2), ("Jog_Fwd_Loop", 4.5), ("Sprint_Loop", 6.5), ("Roll", 8.5),
            ("Idle_Loop", 10), ("Sword_Regular_Combo", 11), ("Punch_Jab", 13), ("Punch_Cross", 14),
            ("Spell_Simple_Shoot", 15), ("Dance_Loop", 16.5), ("Sitting_Enter", 19.5), ("Sitting_Idle_Loop", 21),
            ("Sitting_Exit", 23), ("Idle_Loop", 24.5),
        };

        [MenuItem(Menu)]
        public static void BuildAndOpen()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            var scene = Build();
            if (EditorSceneManager.GetActiveScene().path != scene)
                EditorSceneManager.OpenScene(scene);
            Debug.Log($"SA: opened '{scene}'.");
        }

        [MenuItem("Tools/SA/Reset Clip Switcher Assets…")]
        static void ResetAssets()
        {
            var folder = Folder();
            if (!EditorUtility.DisplayDialog("Reset Clip Switcher Assets",
                $"Replace '{PrefabFile}' and the edited sequence in '{TimelineFile}' in '{folder}'?",
                "Reset Assets", "Cancel") || !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            var prefab = CharacterAt(folder, true, out var clips);
            MakeTimeline(folder + "/" + TimelineFile, clips, true);
            Debug.Log("SA: reset the Clip Switcher character prefab and Timeline.", prefab);
        }

        public static string Build()
        {
            var folder = Folder();
            var scene = folder + "/" + SceneFile;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scene) != null)
                return scene;
            var prefab = CharacterAt(folder, false, out var clips);
            var timeline = MakeTimeline(folder + "/" + TimelineFile, clips, false);

            var characterScene = folder + "/" + CharacterSceneFile;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(characterScene) == null)
            {
                var objects = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var placed = (GameObject)PrefabUtility.InstantiatePrefab(prefab, objects);
                var director = placed.AddComponent<PlayableDirector>();
                director.playableAsset = timeline;
                director.playOnAwake = true;
                placed.AddComponent<ClipSwitcherAuthoring>().Timeline = timeline;
                EditorSceneManager.SaveScene(objects, characterScene);
            }

            var main = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            var camera = Camera.main;
            camera.transform.position = new Vector3(-1.1f, 1.4f, 3.6f);
            camera.transform.LookAt(new Vector3(-0.8f, 0.9f, 0f));
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            var host = new GameObject("Clip Switcher Character");
            var subScene = host.AddComponent<SubScene>();
            subScene.SceneAsset = AssetDatabase.LoadAssetAtPath<SceneAsset>(folder + "/" + CharacterSceneFile);
            subScene.AutoLoadScene = true;
            var ui = new GameObject("Clip Switcher Panel");
            ui.AddComponent<UIDocument>().panelSettings = PanelSettingsAt(folder);
            var panel = ui.AddComponent<ClipSwitcherPanel>();
            foreach (var clip in clips.Where(clip => !clip.name.Contains("TPose")))
                panel.Choices.Add(new ClipChoice { Name = clip.name, Clip = AnimationClipRefs.Of(clip) });
            EditorSceneManager.SaveScene(main, scene);
            AssetDatabase.SaveAssets();
            if (GraphicsSettings.currentRenderPipeline == null)
                Debug.LogWarning("This project uses the Built-in render pipeline, so the SubScene character stays invisible. Use a Universal render pipeline project.");
            return scene;
        }

        static GameObject CharacterAt(string folder, bool reset, out AnimationClip[] clips)
        {
            var path = folder + "/" + PrefabFile;
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null && !reset)
            {
                var rig = existing.GetComponentInChildren<RigAuthoring>(true);
                clips = rig != null ? AnimationDiscovery.Clips(rig).ToArray() : Array.Empty<AnimationClip>();
                return existing;
            }
            var character = AssetDatabase.LoadAssetAtPath<GameObject>(Models + "Mannequin_F.fbx");
            var libraries = new[] { "UAL1_Standard.fbx", "UAL2_Standard.fbx" }.Select(file => AssetDatabase.LoadAssetAtPath<GameObject>(Models + file)).ToArray();
            if (character == null || libraries.Any(library => library == null))
                throw new InvalidOperationException("The Clip Switcher needs the com.humanoid.clips package. Add it in the Package Manager, then build again.");
            if (existing == null)
                CheckNewAssetPath(path);
            return MakeCharacter(character, libraries, path, out clips);
        }

        static GameObject MakeCharacter(GameObject model, GameObject[] libraries, string path, out AnimationClip[] clips)
        {
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
            try
            {
                PrefabUtility.UnpackPrefabInstance(instance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                instance.name = "Clip Switcher Character";
                var rig = CharacterSetup.Configure(instance);
                rig.AnimationLibraries.AddRange(libraries);
                rig.InPlace = true;
                rig.Inertialize = true;
                clips = AnimationDiscovery.Clips(rig).ToArray();
                foreach (var entry in Show)
                    RequiredClip(clips, entry.clip);
                rig.Autoplay = RequiredClip(clips, "Idle_Loop");
                var saved = PrefabUtility.SaveAsPrefabAsset(instance, path);
                if (saved == null)
                    throw new InvalidOperationException($"Could not save the Clip Switcher character prefab at '{path}'.");
                return saved;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(instance);
            }
        }

        static AnimationClip RequiredClip(AnimationClip[] clips, string name) =>
            clips.FirstOrDefault(clip => clip.name == name)
            ?? throw new InvalidOperationException($"The Clip Switcher sequence needs '{name}'. Add it to Rig Authoring > Animation packs.");

        static TimelineAsset MakeTimeline(string path, AnimationClip[] clips, bool reset)
        {
            var timeline = AssetDatabase.LoadAssetAtPath<TimelineAsset>(path);
            if (timeline != null && !reset)
                return timeline;
            var sequence = Show.Select(entry => RequiredClip(clips, entry.clip)).ToArray();
            if (timeline == null)
            {
                CheckNewAssetPath(path);
                timeline = TlTimelines.CreateAsset();
                AssetDatabase.CreateAsset(timeline, path);
            }
            else
            {
                Undo.RegisterCompleteObjectUndo(timeline, "Reset Clip Switcher Timeline");
                foreach (var oldTrack in timeline.GetRootTracks().ToArray())
                    timeline.DeleteTrack(oldTrack);
            }
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            timeline.fixedDuration = Show[Show.Length - 1].start + 1.5;
            var track = timeline.CreateTrack<TlTrack>(null, "Clips");
            track.Template = new SA_Tl_PlayClip_TlData();
            for (var i = 0; i < Show.Length; i++)
            {
                var animation = sequence[i];
                var end = i + 1 < Show.Length ? Show[i + 1].start : timeline.fixedDuration;
                var clip = track.CreateClip<TlClip>();
                clip.displayName = animation.name;
                clip.start = Show[i].start;
                clip.duration = end - Show[i].start;
                var data = (SA_Tl_PlayClip_TlData)((TlClip)clip.asset).Data;
                data.Clip = AnimationClipRefs.Of(animation);
                data.BlendSeconds = AnimationClipRefs.FirstBlendSeconds;
                EditorUtility.SetDirty(clip.asset);
            }
            EditorUtility.SetDirty(track);
            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();
            return timeline;
        }

        static PanelSettings PanelSettingsAt(string folder)
        {
            var path = folder + "/" + PanelFile;
            var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
            if (settings != null)
                return settings;
            CheckNewAssetPath(path);
            settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(folder + "/" + ThemeFile);
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1280, 720);
            AssetDatabase.CreateAsset(settings, path);
            return settings;
        }

        static void CheckNewAssetPath(string path)
        {
            if (AssetDatabase.LoadMainAssetAtPath(path) != null || File.Exists(path))
                throw new InvalidOperationException($"'{path}' is already in use. Move that asset before building the Clip Switcher.");
        }

        static string Folder()
        {
            foreach (var guid in AssetDatabase.FindAssets(nameof(ClipSwitcherBuilder) + " t:MonoScript"))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileNameWithoutExtension(path) == nameof(ClipSwitcherBuilder))
                    return Path.GetDirectoryName(Path.GetDirectoryName(path)).Replace(Path.DirectorySeparatorChar, '/');
            }
            throw new InvalidOperationException("Import the Clip Switcher sample first.");
        }
    }
}
