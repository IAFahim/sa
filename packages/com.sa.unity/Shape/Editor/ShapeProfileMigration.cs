using System;
using System.IO;
using System.Linq;
using System.Text;
using SA.Animation;
using SA.Animation.Content;
using SA.Editor;
using SA.Motion.Numerics;
using UnityEditor;
using UnityEngine;
using Pose = SA.Motion.Numerics.Pose;

namespace SA.Shape.Unity.Editor
{
    public static class ShapeProfileMigration
    {
        public static bool Review(ShapeAuthoring actor, out string copy, out string message)
        {
            copy = null;
            message = string.Empty;
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return Fail("Exit Play Mode before creating a calibrated copy.", out message);
            if (actor == null || actor.Definition == null || actor.Definition.Source == null)
                return Fail("Assign the original Shape Definition and its .sashape source.", out message);
            var family = actor.Family != null ? actor.Family : actor.GetComponent<SharedFamilyAuthoring>();
            if (family == null || family.Rig == null)
                return Fail("Assign the shared family and matching rig.", out message);
            var rig = family.Rig;
            if (!ShapeRigContext.DescribeCalibrationChange(rig, family, out var names, out var calibrated,
                out var target, out var legacy, out var previous, out message))
                return false;
            var source = actor.Definition.Source;
            var morphs = ShapeBaker.MeshMorphNames(rig);
            if (!Rebuild(source, names, morphs, previous, legacy, target, calibrated, out copy, out message))
                return false;
            message = $"Source: {AssetDatabase.GetAssetPath(source)}\nRig: {rig.name} ({names.Length} ordered bones)\nRest pose: {Hex(previous)}\nShared pose: {Hex(target)}\n\nOnly the target and definition IDs change. Check the copy before applying it.";
            return true;
        }

        static Float3[] Offsets(Pose[] basis) => Array.ConvertAll(basis, pose => pose.Position);

        static bool Rebuild(TextAsset source, string[] names, string[] morphs, AssetId previous, Pose[] rest,
            AssetId target, Pose[] calibrated, out string copy, out string error)
        {
            copy = null;
            var next = Offsets(calibrated);
            var bytes = source.bytes;
            var current = ShapeFile.Load(bytes, names, morphs, target, next, out _);
            if (current == AnimationError.None)
                return Fail("This shape already matches the calibrated rig.", out error);
            var load = ShapeFile.Load(bytes, names, morphs, previous, Offsets(rest), out var old);
            if (load != AnimationError.None || old == null || old.Target != previous)
                return Fail("Legacy identity or definition check failed (" + load + "). Restore the original source and rig, including bone order and rest transforms.", out error);
            if (target == previous || target.IsEmpty || previous.IsEmpty || current != AnimationError.InvalidTable)
                return Fail("No verified shared calibration change. Check the rig and Avatar before rebaking.", out error);
            if (old.Frames.Length != 0 && old.Frames.Length != names.Length)
                return Fail("The original skin frames do not match the ordered skeleton.", out error);
            if (!ReplaceIdentity(source.text, previous, target, out var text))
                return Fail("The original target ID must occur exactly once in the source.", out error);
            var parse = ShapeFile.Parse(Encoding.UTF8.GetBytes(text), names, morphs, target, next, out var profile);
            if (parse != AnimationError.None || profile == null)
                return Fail("The calibrated rig cannot use these settings (" + parse + "). Review the shape controls and skin frames.", out error);
            if (!ReplaceIdentity(text, old.Definition, profile.Definition, out var result))
                return Fail("Provide one valid definitionId before migrating.", out error);
            var verify = ShapeFile.Load(Encoding.UTF8.GetBytes(result), names, morphs, target, next, out var check);
            if (verify != AnimationError.None || check == null || check.Definition != profile.Definition)
                return Fail("The calibrated copy failed verification (" + verify + ").", out error);
            copy = result;
            error = string.Empty;
            return true;
        }

        static bool ReplaceIdentity(string input, AssetId before, AssetId after, out string output)
        {
            output = null;
            var id = Hex(before);
            var start = input.IndexOf(id, StringComparison.Ordinal);
            if (start < 0 || input.LastIndexOf(id, StringComparison.Ordinal) != start)
                return false;
            output = input.Remove(start, id.Length).Insert(start, Hex(after));
            return true;
        }

        static string Hex(AssetId id)
        {
            using var stream = new MemoryStream(32);
            using var writer = new BinaryWriter(stream);
            writer.Write(id.A);
            writer.Write(id.B);
            writer.Write(id.C);
            writer.Write(id.D);
            return BitConverter.ToString(stream.ToArray()).Replace("-", "").ToLowerInvariant();
        }

        static bool Fail(string explanation, out string error)
        {
            error = explanation;
            return false;
        }

        public static bool SaveCopy(ShapeAuthoring actor, string destination, out TextAsset imported, out string error)
        {
            imported = null;
            if (!Review(actor, out var copy, out error))
                return false;
            var slash = destination?.LastIndexOf('/') ?? -1;
            if (slash < 6 || !destination.StartsWith("Assets/", StringComparison.Ordinal) ||
                destination.Contains("\\") || destination.Split('/').Any(x => x.Length == 0 || x == "." || x == "..") ||
                !destination.EndsWith(".sashape", StringComparison.Ordinal) || !AssetDatabase.IsValidFolder(destination.Substring(0, slash)))
                return Fail("Choose a new .sashape under an existing Assets folder.", out error);
            if (File.Exists(destination) || Directory.Exists(destination) || File.Exists(destination + ".meta") ||
                !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(destination)))
                return Fail("The destination is occupied. Choose a new name.", out error);
            var created = false;
            try
            {
                using (var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    var bytes = new UTF8Encoding(false, true).GetBytes(copy);
                    stream.Write(bytes, 0, bytes.Length);
                }
                AssetDatabase.ImportAsset(destination, ImportAssetOptions.ForceSynchronousImport);
                var result = AssetDatabase.LoadAssetAtPath<TextAsset>(destination);
                if (result == null || !string.Equals(result.text, copy, StringComparison.Ordinal))
                    return Fail("Import failed. Check the shape importer and folder, then retry.", out error);
                if (!Review(actor, out var fresh, out error) || !string.Equals(fresh, result.text, StringComparison.Ordinal))
                    return Fail("The selected rig or source changed during import. Review it and retry.", out error);
                imported = result;
                error = string.Empty;
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is UnityException)
            {
                return Fail("Cannot create the calibrated copy. " + ex.Message, out error);
            }
            finally
            {
                if (created && imported == null && !AssetDatabase.DeleteAsset(destination) && File.Exists(destination))
                    File.Delete(destination);
            }
        }

        public static bool BindCopy(ShapeAuthoring actor, TextAsset source, out string error)
        {
            if (!Review(actor, out var copy, out error))
                return false;
            var path = AssetDatabase.GetAssetPath(source);
            if (source == null || !path.StartsWith("Assets/", StringComparison.Ordinal) || source.text != copy)
                return Fail("Review the imported copy for this rig before assigning it.", out error);
            var profile = ScriptableObject.CreateInstance<ShapeDefinitionAsset>();
            profile.Source = source;
            var profilePath = AssetDatabase.GenerateUniqueAssetPath(Path.ChangeExtension(path, ".asset"));
            AssetDatabase.CreateAsset(profile, profilePath);
            if (!AssetDatabase.Contains(profile))
            {
                UnityEngine.Object.DestroyImmediate(profile);
                return Fail("Could not save the new definition. The existing binding was preserved.", out error);
            }
            Undo.RecordObject(actor, "Use calibrated shape copy");
            actor.Definition = profile;
            PrefabUtility.RecordPrefabInstancePropertyModifications(actor);
            EditorUtility.SetDirty(actor);
            error = string.Empty;
            return true;
        }
    }
}
