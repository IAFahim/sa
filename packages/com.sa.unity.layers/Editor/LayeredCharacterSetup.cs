using SA.Editor;
using SA.IK;
using SA.Reactions;
using UnityEditor;
using UnityEngine;

namespace SA.Layers.Editor
{
    public static class LayeredCharacterSetup
    {
        [MenuItem("Tools/SA/Setup Layered Motion Matching Character")]
        static void MenuSetup() => CharacterSetup.SetUpSelection(ConfigureExtra);

        public static LayeredCharacterAuthoring Configure(GameObject root)
        {
            var rig = CharacterSetup.Configure(root);
            return ConfigureExtraInternal(rig.gameObject, rig);
        }

        static void ConfigureExtra(GameObject root)
        {
            var rig = root.GetComponent<RigAuthoring>();
            ConfigureExtraInternal(root, rig);
        }

        static LayeredCharacterAuthoring ConfigureExtraInternal(GameObject root, RigAuthoring rig)
        {
            var authoring = root.GetComponent<LayeredCharacterAuthoring>();
            if (authoring == null)
                authoring = Undo.AddComponent<LayeredCharacterAuthoring>(root);

            var animator = root.GetComponentInChildren<Animator>(true);
            if (animator != null && animator.avatar != null && animator.avatar.isHuman)
            {
                if (authoring.PelvisBone == null)
                    authoring.PelvisBone = animator.GetBoneTransform(HumanBodyBones.Hips);
                if (authoring.LeftFootBone == null)
                    authoring.LeftFootBone = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                if (authoring.RightFootBone == null)
                    authoring.RightFootBone = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                if (authoring.ChestBone == null)
                    authoring.ChestBone = animator.GetBoneTransform(HumanBodyBones.UpperChest) ?? animator.GetBoneTransform(HumanBodyBones.Chest);
                if (authoring.RootBone == null)
                    authoring.RootBone = root.transform;
            }

            if (rig != null)
            {
                var needsCpu = root.GetComponent<RagdollAuthoring>() != null
                    || root.GetComponent<IKAuthoring>() != null
                    || root.GetComponent<ICpuPoseFeature>() != null
                    || rig.FootIK
                    || authoring.EnableFootLock;
                rig.Engine = needsCpu ? Engine.Cpu : Engine.Gpu;
                rig.Inertialize = true;
                EditorUtility.SetDirty(rig);
            }

            EditorUtility.SetDirty(authoring);
            return authoring;
        }
    }
}
