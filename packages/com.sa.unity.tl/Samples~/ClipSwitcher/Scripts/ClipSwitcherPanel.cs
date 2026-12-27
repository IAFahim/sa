using System.Collections.Generic;
using Tl;
using Tl.Unity;
using Unity.Entities;
using UnityEngine;
using UnityEngine.UIElements;

namespace SA.Tl.ClipSwitcher
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class ClipSwitcherPanel : MonoBehaviour
    {
        [Tooltip("The clips the panel lists, in order. Drag clips the character's RigAuthoring lists.")]
        public List<ClipChoice> Choices = new List<ClipChoice>();
        [Tooltip("How long a switch picked in the panel takes, in seconds.")]
        [Range(0f, 1f)] public float BlendSeconds = 0.25f;

        [Tooltip("The preview camera. When empty, the sample uses the main camera.")]
        public Camera Preview;
        [Tooltip("Keep the character in the part of the screen left open by the clip list.")]
        public bool FrameCharacter = true;
        [Tooltip("World point at the centre of the character.")]
        public Vector3 Focus = new Vector3(0, .95f, 0);
        [Tooltip("Height of the visible area around the character in metres.")]
        [Min(1)] public float Height = 2.65f;

        VisualElement root;
        VisualElement panel;
        Label playing;
        Label mode;
        Label seconds;
        Button resume;
        Slider position;
        Camera view;
        Quaternion priorRotation;
        float priorField;
        Rect safeArea;
        Vector2 layout;
        AnimationClipRef current;
        AnimationClipRef held;
        readonly Dictionary<Entity, uint> scrubVersions = new Dictionary<Entity, uint>();
        EntityQuery characters;
        World world;
        bool manual;

        void OnEnable()
        {
            view = Preview != null ? Preview : Camera.main;
            if (view != null)
            {
                priorRotation = view.transform.rotation;
                priorField = view.fieldOfView;
            }
            root = GetComponent<UIDocument>().rootVisualElement;
            root.Clear();
            panel = new VisualElement { name = "clip-switcher" };
            panel.style.position = Position.Absolute;
            panel.style.transformOrigin = new TransformOrigin(0, 0);
            panel.style.backgroundColor = new Color(.046f, .086f, .14f, .97f);
            panel.style.paddingLeft = panel.style.paddingRight = 18;
            panel.style.paddingTop = panel.style.paddingBottom = 16;
            panel.style.borderTopLeftRadius = panel.style.borderTopRightRadius = 18;
            panel.style.borderBottomLeftRadius = panel.style.borderBottomRightRadius = 18;
            root.Add(panel);

            playing = new Label("Loading the character") { name = "playing" };
            playing.style.color = Color.white;
            playing.style.fontSize = 24;
            playing.style.unityFontStyleAndWeight = FontStyle.Bold;
            playing.style.whiteSpace = WhiteSpace.Normal;
            mode = new Label("Timeline playback") { name = "mode" };
            mode.style.color = new Color(.56f, .91f, .9f);
            mode.style.fontSize = 18;
            mode.style.marginBottom = 8;
            panel.Add(playing);
            panel.Add(mode);
            var transport = new VisualElement();
            transport.style.flexDirection = FlexDirection.Row;
            transport.style.flexShrink = 0;
            transport.style.height = 60;
            resume = ActionButton("Pause", Toggle, false);
            resume.name = "pause";
            transport.Add(resume);
            var restart = ActionButton("Play timeline", PlayTimeline, true);
            restart.name = "timeline";
            transport.Add(restart);
            panel.Add(transport);
            position = Control("Position", "position");
            position.RegisterValueChangedCallback(change => Hold(change.newValue));
            var blend = Control("Blend", "blend");
            seconds = blend.labelElement;
            blend.SetValueWithoutNotify(BlendSeconds);
            DisplaySeconds(BlendSeconds);
            blend.RegisterValueChangedCallback(change =>
            {
                BlendSeconds = change.newValue;
                DisplaySeconds(BlendSeconds);
            });
            var list = new ScrollView { name = "clips" };
            list.style.flexGrow = 1;
            list.style.flexBasis = 0;
            list.style.minHeight = 50;
            list.style.marginTop = 8;
            foreach (var choice in Choices)
            {
                var picked = choice;
                var button = ActionButton(choice.Name, () => Play(picked), false);
                button.style.flexGrow = 0;
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                button.style.paddingLeft = 12;
                list.Add(button);
            }
            panel.Add(list);
            panel.SetEnabled(false);
            layout = default;
        }

        void DisplaySeconds(float value) => seconds.text = $"Blend {value:0.00} s";

        Slider Control(string label, string name)
        {
            var slider = new Slider(label, 0, 1) { name = name };
            slider.style.height = 46;
            slider.style.flexShrink = 0;
            slider.labelElement.style.fontSize = 18;
            slider.labelElement.style.color = Color.white;
            slider.labelElement.style.minWidth = 122;
            slider.labelElement.style.maxWidth = 122;
            panel.Add(slider);
            return slider;
        }

        static Button ActionButton(string text, System.Action action, bool primary)
        {
            var button = new Button(action) { text = text };
            button.style.color = primary ? new Color(.02f, .16f, .22f) : Color.white;
            button.style.backgroundColor = primary ? new Color(.44f, .88f, .81f) : new Color(.14f, .22f, .31f);
            button.style.height = 54;
            button.style.marginTop = button.style.marginBottom = 3;
            button.style.fontSize = 19;
            button.style.flexGrow = 1;
            button.style.flexShrink = 0;
            button.style.borderTopLeftRadius = button.style.borderTopRightRadius = 9;
            button.style.borderBottomLeftRadius = button.style.borderBottomRightRadius = 9;
            return button;
        }

        void LateUpdate()
        {
            var area = Screen.safeArea;
            var size = root.contentRect.size;
            if (!(size.x > 0 && size.y > 0 && area.width > 0 && area.height > 0) || layout == size && safeArea == area)
                return;
            layout = size;
            safeArea = area;
            bool portrait = size.x < size.y;
            float unit = size.x / Screen.width;
            float scale = Mathf.Min(area.width, area.height) / 720f;
            float pad = 18 * scale;
            float width = portrait ? area.width - pad * 2 : Mathf.Min(406 * scale, area.width * .46f);
            float height = portrait ? Mathf.Min(680 * scale, area.height * .48f) : area.height - pad * 2;
            float top = portrait ? area.yMin + height + pad : area.yMax - pad;
            panel.style.left = (area.xMin + pad) * unit;
            panel.style.top = (Screen.height - top) * unit;
            panel.style.width = width / scale;
            panel.style.height = height / scale;
            panel.style.scale = new Scale(new Vector3(unit * scale, unit * scale, 1f));

            if (!FrameCharacter || view == null || view.orthographic) return;
            if (portrait) area.yMin = top + pad;
            else area.xMin += width + pad * 2;
            var distance = Vector3.Distance(view.transform.position, Focus);
            if (distance < .1f) return;
            view.transform.LookAt(Focus);
            view.ResetAspect();
            float visible = Mathf.Min(area.height, area.width * 1.2f);
            view.fieldOfView = 2 * Mathf.Rad2Deg * Mathf.Atan(.5f * Height * Screen.height / (distance * visible));
            view.ResetProjectionMatrix();
            var projection = view.projectionMatrix;
            projection.m02 = 1 - area.center.x * 2 / Screen.width;
            projection.m12 = 1 - area.center.y * 2 / Screen.height;
            view.projectionMatrix = projection;
        }

        void OnDisable()
        {
            EndScrub();
            if (world != null && world.IsCreated) characters.Dispose();
            world = null;
            if (FrameCharacter && view != null)
            {
                view.transform.rotation = priorRotation;
                view.fieldOfView = priorField;
                view.ResetProjectionMatrix();
            }
            current = held = default;
            manual = false;
        }

        void Update()
        {
            if (!Ready() || characters.IsEmpty)
                return;
            using var entities = characters.ToEntityArray(Unity.Collections.Allocator.Temp);
            var manager = world.EntityManager;
            var entity = entities[0];
            var clip = manager.GetComponentData<TimelineClip>(entity).Clip;
            if (!clip.IsSet) return;
            if (!panel.enabledSelf) panel.SetEnabled(true);
            if (!current.Is(clip))
            {
                current = clip;
                playing.text = NameOf(clip);
            }
            if (held.IsSet)
            {
                foreach (var target in entities)
                {
                    if (!manager.HasComponent<TimelineScrubState>(target))
                        manager.AddComponentData(target, new TimelineScrubState());
                    var state = manager.GetComponentData<TimelineScrubState>(target);
                    ScrubClipKind.Apply(new ScrubSample
                    {
                        Clip = held, NormalizedPhase = position.value, Weight = 1, Freeze = true, Active = true
                    }, ref state);
                    manager.SetComponentData(target, state);
                    scrubVersions[target] = state.Version;
                }
                return;
            }
            var id = TimelineClipSystem.Find(manager.GetBuffer<ClipSource>(entity, true),
                manager.GetBuffer<ClipAsset>(entity, true), clip);
            if (!id.IsNone)
                position.SetValueWithoutNotify(Playback.NormalizedTime(manager.GetBuffer<ClipState>(entity, true), 0, id));
        }

        void Toggle()
        {
            if (held.IsSet) Release();
            else Hold(position.value);
        }

        void Hold(float value)
        {
            if (!Ready() || !current.IsSet) return;
            if (!held.IsSet)
            {
                using var entities = characters.ToEntityArray(Unity.Collections.Allocator.Temp);
                foreach (var entity in entities)
                    world.EntityManager.GetBuffer<TimelineRequest>(entity).StopAll();
                manual = true;
                held = current;
            }
            position.SetValueWithoutNotify(value);
            mode.text = $"Paused at {value:P0}   ·   Drag to scrub";
            resume.text = "Resume";
        }

        void EndScrub()
        {
            if (world != null && world.IsCreated && held.IsSet)
            {
                var manager = world.EntityManager;
                foreach (var pair in scrubVersions)
                {
                    if (!manager.Exists(pair.Key) || !manager.HasComponent<TimelineScrubState>(pair.Key)) continue;
                    var state = manager.GetComponentData<TimelineScrubState>(pair.Key);
                    if (state.Version != pair.Value || !state.Clip.Is(held)) continue;
                    state.Active = false;
                    manager.SetComponentData(pair.Key, state);
                }
            }
            scrubVersions.Clear();
            held = default;
        }

        void Release()
        {
            EndScrub();
            mode.text = manual ? "Manual playback" : "Timeline playback";
            resume.text = "Pause";
        }

        bool Ready()
        {
            if (!isActiveAndEnabled) return false;
            if (world != null && world.IsCreated)
                return true;
            if (held.IsSet) Release();
            world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated)
                return false;
            characters = world.EntityManager.CreateEntityQuery(ComponentType.ReadWrite<TimelineClip>(), ComponentType.ReadOnly<ClipSwitcherTimeline>(), ComponentType.ReadWrite<TimelineRequest>());
            return true;
        }

        string NameOf(in AnimationClipRef clip)
        {
            foreach (var choice in Choices)
                if (choice.Clip.Is(clip))
                    return choice.Name;
            return clip.IsSet ? "?" : "-";
        }

        void Play(ClipChoice choice)
        {
            if (!Ready())
                return;
            var manager = world.EntityManager;
            using var entities = characters.ToEntityArray(Unity.Collections.Allocator.Temp);
            foreach (var entity in entities)
            {
                manager.GetBuffer<TimelineRequest>(entity).StopAll();
                var timeline = manager.GetComponentData<TimelineClip>(entity);
                timeline.Clip = choice.Clip;
                timeline.BlendSeconds = BlendSeconds;
                timeline.Loop = choice.Clip.Loops;
                timeline.Requests++;
                manager.SetComponentData(entity, timeline);
            }
            manual = true;
            Release();
        }

        void PlayTimeline()
        {
            if (!Ready())
                return;
            var manager = world.EntityManager;
            using var entities = characters.ToEntityArray(Unity.Collections.Allocator.Temp);
            foreach (var entity in entities)
            {
                var requests = manager.GetBuffer<TimelineRequest>(entity);
                requests.StopAll();
                requests.Start(manager.GetComponentData<ClipSwitcherTimeline>(entity).Timeline);
            }
            manual = false;
            Release();
        }
    }
}
