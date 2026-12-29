using System;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using UnityEditor;
using UnityEngine;

namespace SA.Editor
{
    public static class RigJsonExport
    {
        const string Menu = "Tools/SA/Export Rig JSON...";
        const string SelectRig = "Select a GameObject with Rig Authoring in Edit Mode.";

        static RigAuthoring Selected()
        {
            var selected = Selection.activeGameObject;
            return selected == null || EditorApplication.isPlayingOrWillChangePlaymode
                ? null
                : selected.GetComponent<RigAuthoring>();
        }

        public static bool CanExport => Selected() != null;

        public static void Write(string directory)
        {
            var rig = Selected();
            if (rig == null)
                throw new InvalidOperationException(SelectRig);
            if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
                throw new DirectoryNotFoundException("Supply an existing absolute directory for SA export.");
            if (Directory.EnumerateFileSystemEntries(directory).Any())
                throw new IOException("Supply an empty directory for SA export.");
            Save(rig, Path.Combine(directory, "rig.json"), false);
        }

        [MenuItem(Menu)]
        static void Export()
        {
            var rig = Selected();
            if (rig == null)
            {
                EditorUtility.DisplayDialog("Export SA rig", SelectRig, "OK");
                return;
            }

            var path = EditorUtility.SaveFilePanel("Export SA rig", "", "rig.json", "json");
            if (string.IsNullOrEmpty(path))
                return;
            try
            {
                Save(rig, path, File.Exists(path));
                EditorUtility.RevealInFinder(path);
            }
            catch (Exception error)
            {
                EditorUtility.DisplayDialog("SA export failed", error.Message, "OK");
            }
        }

        public static void Save(RigAuthoring rig, string path, bool replace = false)
        {
            if (string.IsNullOrEmpty(path))
                return;
            if (rig == null || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException(SelectRig);
            if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a .json file.");
            var document = new RigManifest(rig).Build();
            var text = document.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n";
            var temporary = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false, true)))
                    writer.Write(text);
                if (replace && File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }
}
