using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace SA.Editor
{
    internal sealed partial class RigManifest
    {
        readonly RigAuthoring rig;
        readonly Dictionary<AnimationClip, string> keys = new Dictionary<AnimationClip, string>();
        readonly Dictionary<string, Transform> paths = new Dictionary<string, Transform>(StringComparer.Ordinal);

        public RigManifest(RigAuthoring rig) => this.rig = rig;

        public JObject Build()
        {
            if (!float.IsFinite(rig.SampleRate) || rig.SampleRate < 0 || !float.IsFinite(rig.TimeScale))
                throw new InvalidDataException("Set a finite Time Scale and a nonnegative Sample Rate.");
            if (rig.Clips.Contains(null) || rig.AnimationLibraries.Contains(null) || rig.Masks.Contains(null))
                throw new InvalidDataException("Remove missing clips, libraries or masks from the rig.");
            var clips = AnimationDiscovery.Clips(rig);
            var count = clips.Count;
            if (rig.Autoplay != null && !clips.Contains(rig.Autoplay))
                throw new InvalidDataException("Choose Autoplay from the resolved rig clips.");
            var family = rig.GetComponent<SharedFamilyAuthoring>();
            if (family != null)
            {
                if (family.Rig != null && family.Rig != rig)
                    throw new InvalidDataException("Select a shared family bound to this rig.");
                foreach (var clip in family.Clips)
                {
                    if (clip == null)
                        throw new InvalidDataException("Replace the missing shared family clip.");
                    if (!clips.Contains(clip))
                        clips.Add(clip);
                }
                var familyClips = family.Clips.Count == 0 ? clips.Take(count) : family.Clips;
                if (family.Autoplay != null && !familyClips.Contains(family.Autoplay))
                    throw new InvalidDataException("Choose Autoplay from the shared family clips.");
            }

            if (clips.Count == 0 || clips.Count >= ushort.MaxValue || rig.Masks.Count >= ushort.MaxValue)
                throw new InvalidDataException("Provide at least one clip and fewer than 65535 clips and masks.");
            var options = new HashSet<AnimationClip>();
            foreach (var option in rig.ClipOptions)
                if (option.Clip == null || !clips.Contains(option.Clip) || !options.Add(option.Clip))
                    throw new InvalidDataException("Each Clip Options row must target a different resolved clip.");

            var errors = new List<string>();
            var skins = rig.GetComponentsInChildren<SkinAuthoring>()
                .Where(skin => skin.Rig == rig && RigBuilder.InRig(rig.transform, skin.transform)).ToList();
            var bones = RigBuilder.Skeleton(rig.transform, clips.Take(count).ToList(), skins, errors, rig.ExtraBones);
            if (errors.Count > 0)
                throw new InvalidDataException(string.Join("\n", errors));
            if (family != null && family.Clips.Count > 0)
            {
                var familySkins = rig.GetComponentsInChildren<SkinAuthoring>()
                    .Where(skin => (skin.Rig == rig || skin.Rig == null) && RigBuilder.InRig(rig.transform, skin.transform)).ToList();
                var familyBones = RigBuilder.Skeleton(rig.transform, family.Clips.Distinct().ToList(), familySkins, errors, rig.ExtraBones);
                if (errors.Count > 0)
                    throw new InvalidDataException(string.Join("\n", errors));
                if (!bones.SequenceEqual(familyBones))
                {
                    var difference = familyBones.Except(bones).Concat(bones.Except(familyBones)).First();
                    throw new InvalidDataException($"Rig and Shared Family clips bake different skeletons. Add '{Bone(difference)}' to Extra Bones on '{rig.name}' and export again.");
                }
            }
            if (rig.MotionBone != null && !bones.Contains(rig.MotionBone))
                throw new InvalidDataException("Choose a Motion Bone from this rig's skeleton.");

            var catalog = Catalog(clips, bones.Count);
            return new JObject
            {
                ["version"] = 1,
                ["rig"] = Key(rig.name, "rig"),
                ["engine"] = rig.Engine.ToString(),
                ["timeScale"] = rig.TimeScale,
                ["inertialize"] = rig.Inertialize,
                ["footIK"] = rig.FootIK,
                ["inPlace"] = rig.InPlace,
                ["sampleRate"] = rig.SampleRate,
                ["discoverClips"] = rig.DiscoverClips,
                ["motionBone"] = rig.MotionBone == null ? null : Bone(rig.MotionBone),
                ["extraBones"] = new JArray(rig.ExtraBones.Select(Bone)),
                ["bones"] = new JArray(bones.Select(Bone)),
                ["masks"] = Masks(),
                ["autoplay"] = rig.Autoplay == null ? null : ClipKey(rig.Autoplay),
                ["rigClipCount"] = count,
                ["clips"] = catalog,
                ["controls"] = Controls()
            };
        }

        JArray Catalog(List<AnimationClip> clips, int boneCount)
        {
            var result = new JArray();
            var hashes = new HashSet<uint>();
            var footIK = AnimationDiscovery.FootIKClips(rig);
            var sourceNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var clip in clips)
            {
                var option = rig.ClipOptions.Find(row => row.Clip == clip);
                if (!sourceNames.Add(clip.name) && string.IsNullOrWhiteSpace(option.Name))
                    throw new InvalidDataException($"Give the other '{clip.name}' clip an explicit name in Clip Options.");
                var key = Key(AnimationDiscovery.Name(rig, clip, clips), "clip");
                if (!hashes.Add(RigBuilder.Hash(key)))
                    throw new InvalidDataException($"Rename '{key}' in Clip Options. Its SA lookup key clashes with another clip.");
                if (!float.IsFinite(clip.length) || clip.length <= 0 || !RigBuilder.FitsClipBudget(clip, rig.SampleRate, boneCount))
                    throw new InvalidDataException($"Check the duration and sample budget for '{key}'.");
                keys.Add(clip, key);
                result.Add(new JObject
                {
                    ["key"] = key,
                    ["seconds"] = clip.length,
                    ["loop"] = clip.isLooping,
                    ["sampleRate"] = RigBuilder.ResolveSampleRate(clip, rig.SampleRate),
                    ["inPlace"] = rig.IsInPlace(clip),
                    ["mirror"] = rig.IsMirrored(clip),
                    ["useFootIK"] = rig.UsesFootIK(clip),
                    ["applyFootIK"] = rig.AppliesFootIK(clip, footIK.Contains(clip))
                });
            }
            return result;
        }

        string ClipKey(AnimationClip clip)
        {
            if (keys.TryGetValue(clip, out var key))
                return key;
            throw new InvalidDataException($"Add '{clip.name}' to this rig's Clips.");
        }

        static string Key(string name, string kind)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Contains("/") || name.Contains("\\") || name.Any(char.IsControl))
                throw new InvalidDataException($"Give the {kind} a nonempty name without slashes or control characters.");
            return name;
        }

        string Bone(Transform bone)
        {
            if (bone == null || !RigBuilder.InRig(rig.transform, bone))
                throw new InvalidDataException("Assign transforms within the selected rig.");
            if (bone == rig.transform)
                return ".";
            for (var current = bone; current != rig.transform; current = current.parent)
                Key(current.name, "bone");
            var path = AnimationUtility.CalculateTransformPath(bone, rig.transform);
            if (path == "." || rig.transform.Find(path) != bone || (paths.TryGetValue(path, out var other) && other != bone))
                throw new InvalidDataException($"Give bones unique paths under this rig. Check '{path}'.");
            paths[path] = bone;
            return path;
        }

        JArray Masks()
        {
            var result = new JArray();
            var names = new HashSet<uint>();
            foreach (var mask in rig.Masks)
            {
                var key = Key(mask.name, "mask");
                if (!names.Add(RigBuilder.Hash(key)))
                    throw new InvalidDataException($"Give each mask a distinct name. Check '{key}'.");
                var body = new JArray();
                for (var i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
                    body.Add(mask.GetHumanoidBodyPartActive((AvatarMaskBodyPart)i));
                var transforms = new JArray();
                for (var i = 0; i < mask.transformCount; i++)
                    transforms.Add(new JObject { ["path"] = mask.GetTransformPath(i), ["active"] = mask.GetTransformActive(i) });
                result.Add(new JObject { ["key"] = key, ["body"] = body, ["transforms"] = transforms });
            }
            return result;
        }
    }
}
