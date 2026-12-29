using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SA.Editor
{
    internal sealed partial class RigManifest
    {
        readonly Dictionary<string, Object> references = new Dictionary<string, Object>(StringComparer.Ordinal);

        JArray Controls()
        {
            var controls = new JArray();
            foreach (var component in rig.GetComponents<MonoBehaviour>())
            {
                if (component == null)
                    throw new InvalidDataException("Repair the missing script on the rig.");
                var type = component.GetType().FullName;
                if (component is SingleMotionAuthoring single && single.Clip == null)
                    throw new InvalidDataException("Assign a clip to Single Motion or remove the component.");
                if (type == "SA.Shape.Unity.ShapeAuthoring")
                {
                    var family = rig.GetComponent<SharedFamilyAuthoring>();
                    if (family == null || family.Bones == SharedBones.PoseOnly)
                        throw new InvalidDataException("Put Shared Family on the selected rig and set Bones to Entities for Shape.");
                }
                switch (type)
                {
                    case "SA.SingleMotionAuthoring":
                    case "SA.LinearMotionAuthoring":
                    case "SA.PlanarMotionAuthoring":
                    case "SA.DirectionalMotionAuthoring":
                    case "SA.SharedFamilyAuthoring":
                    case "SA.Layers.LayeredCharacterAuthoring":
                    case "SA.Shape.Unity.ShapeAuthoring":
                    case "SA.Reactions.RagdollAuthoring":
                    case "SA.Reactions.LegIKAuthoring":
                    case "SA.IK.IKAuthoring":
                    case "SA.IK.IKTargetMotionAuthoring":
                        controls.Add(new JObject
                        {
                            ["type"] = type,
                            ["enabled"] = component.enabled,
                            ["settings"] = Settings(component)
                        });
                        break;
                    default:
                        if (component is IMotionClips || component is IRigClipSource)
                            throw new InvalidDataException($"Unsupported clip provider '{type}'. Export its controls separately.");
                        break;
                }
            }
            return controls;
        }

        JObject Settings(Object target)
        {
            using var data = new SerializedObject(target);
            using var field = data.GetIterator();
            var result = new JObject();
            if (field.NextVisible(true))
            {
                do
                {
                    if (!field.name.StartsWith("m_", StringComparison.Ordinal))
                        result.Add(field.name, Value(field));
                } while (field.NextVisible(false));
            }
            if (target.GetType().FullName == "SA.Shape.Unity.ShapeAuthoring" && result["Definition"]?.Type != JTokenType.Object)
                throw new InvalidDataException("Assign a Shape Definition or remove Shape from the rig.");
            return result;
        }

        JToken Value(SerializedProperty field)
        {
            if (field.isArray && field.propertyType != SerializedPropertyType.String)
            {
                var values = new JArray();
                for (var index = 0; index < field.arraySize; index++)
                {
                    using var element = field.GetArrayElementAtIndex(index);
                    values.Add(Value(element));
                }
                return values;
            }

            switch (field.propertyType)
            {
                case SerializedPropertyType.Generic:
                    var fields = new JObject();
                    using (var child = field.Copy())
                    using (var end = field.GetEndProperty())
                    {
                        if (child.NextVisible(true))
                            while (!SerializedProperty.EqualContents(child, end) && child.depth == field.depth + 1)
                            {
                                fields.Add(child.name, Value(child));
                                if (!child.NextVisible(false))
                                    break;
                            }
                    }
                    if (!fields.HasValues)
                        throw new InvalidDataException($"Cannot read settings at {field.propertyPath}.");
                    return fields;
                case SerializedPropertyType.Integer:
                    return field.longValue;
                case SerializedPropertyType.LayerMask:
                case SerializedPropertyType.Enum:
                    return field.intValue;
                case SerializedPropertyType.Boolean:
                    return field.boolValue;
                case SerializedPropertyType.String:
                    return field.stringValue;
                case SerializedPropertyType.Float:
                    return Number(field.floatValue, field);
                case SerializedPropertyType.Vector2:
                    var point = field.vector2Value;
                    return new JArray(Number(point.x, field), Number(point.y, field));
                case SerializedPropertyType.Vector3:
                    var vector = field.vector3Value;
                    return new JArray(Number(vector.x, field), Number(vector.y, field), Number(vector.z, field));
                case SerializedPropertyType.ObjectReference:
                    return Reference(field);
                default:
                    throw new InvalidDataException($"Unsupported {field.propertyType} at {field.propertyPath}.");
            }
        }

        static float Number(float value, SerializedProperty field)
        {
            if (!float.IsFinite(value))
                throw new InvalidDataException($"Set a finite value for {field.propertyPath}.");
            return value;
        }

        JToken Reference(SerializedProperty field)
        {
            var value = field.objectReferenceValue;
            if (value == null)
            {
                if (field.objectReferenceEntityIdValue != default)
                    throw new InvalidDataException($"Repair the missing reference at {field.propertyPath}.");
                return JValue.CreateNull();
            }
            if (value is AnimationClip clip)
                return ClipKey(clip);
            if (value is Transform transform)
                return RigBuilder.InRig(rig.transform, transform) ? Bone(transform) : External("target", transform);
            if (value == rig)
                return ".";
            if (value is SharedFamilyAuthoring family && family.gameObject == rig.gameObject)
                return "SA.SharedFamilyAuthoring";
            if (value is TextAsset text)
                return External("text", text);

            var type = value.GetType().FullName;
            switch (type)
            {
                case "SA.Layers.MotionDatabaseAsset":
                case "SA.Layers.PoseRecoveryAsset":
                case "SA.Shape.Unity.ShapeDefinitionAsset":
                    var settings = Settings(value);
                    if (type == "SA.Shape.Unity.ShapeDefinitionAsset" && settings["Source"]?.Type != JTokenType.String)
                        throw new InvalidDataException("Assign a named .sashape source to the Shape Definition.");
                    return new JObject { ["key"] = External(type, value), ["settings"] = settings };
                default:
                    throw new InvalidDataException($"Cannot bind '{type}' at {field.propertyPath}. Use a reference on this rig.");
            }
        }

        string External(string kind, Object value)
        {
            var key = kind + ":" + Key(value.name, kind);
            if (references.TryGetValue(key, out var previous) && previous != value)
                throw new InvalidDataException($"Rename one of the references to '{key}' to distinguish them.");
            references[key] = value;
            return key;
        }
    }
}
