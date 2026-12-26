using Studio.Authoring;

namespace SA.Editor.Studio
{
    public sealed class RigExport : IJsonExport
    {
        public string Id => "com.sa.unity";
        public string DisplayName => "SA rig and animation settings";
        public bool CanExport => RigJsonExport.CanExport;

        public void Write(string directory)
        {
            RigJsonExport.Write(directory);
        }
    }
}
