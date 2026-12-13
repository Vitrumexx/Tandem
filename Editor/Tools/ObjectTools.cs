#pragma warning disable 0618
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tandem
{
    internal static class ObjectTools
    {
        public static void Register()
        {
            ToolRegistry.Register("object_create",
                "Creates a GameObject. For a build made of several objects, first create one empty root named after the task and create everything else under it.",
                new SchemaBuilder()
                    .Add("name", "string", "Name of the new object.", true)
                    .Add("primitive", "string", "Optional mesh primitive: Cube, Sphere, Capsule, Cylinder, Plane or Quad. Omit for an empty object.")
                    .Target("parent", "Optional parent object. Omit to create at the scene root.")
                    .Vector("position", "Position [x, y, z]. Local to the parent unless world is true.")
                    .Vector("rotation", "Euler angles in degrees [x, y, z].")
                    .Vector("scale", "Local scale [x, y, z].")
                    .Add("world", "boolean", "Interpret position and rotation in world space. Default false.")
                    .Strings("components", "Component type names to add, for example [\"Rigidbody\", \"BoxCollider\"]."),
                Create);

            ToolRegistry.Register("object_update",
                "Changes a GameObject: name, active state, parent, transform, tag, layer or static flag. Only the given fields change.",
                new SchemaBuilder()
                    .Target("target", "Object to change.", true)
                    .Add("name", "string", "New name.")
                    .Add("active", "boolean", "Active state.")
                    .Target("parent", "New parent. Pass an empty string to move the object to the scene root.")
                    .Vector("position", "Position [x, y, z]. Local unless world is true.")
                    .Vector("rotation", "Euler angles in degrees [x, y, z].")
                    .Vector("scale", "Local scale [x, y, z].")
                    .Add("world", "boolean", "Interpret position and rotation in world space. Default false.")
                    .Add("tag", "string", "Tag name. It must already exist.")
                    .Add("layer", "string", "Layer name or index.")
                    .Add("static", "boolean", "Static flag."),
                Update);

            ToolRegistry.Register("object_delete",
                "Deletes a GameObject and its children. The object goes to a hidden trash so the user can restore it from the Tandem window.",
                new SchemaBuilder().Target("target", "Object to delete.", true),
                Delete);

            ToolRegistry.Register("object_duplicate",
                "Duplicates a GameObject with its children and components.",
                new SchemaBuilder()
                    .Target("target", "Object to copy.", true)
                    .Add("name", "string", "Name of the copy.")
                    .Target("parent", "Parent of the copy. Defaults to the parent of the original.")
                    .Vector("position", "Local position of the copy."),
                Duplicate);
        }

        static Transform ResolveParent(ToolCall call, out bool given)
        {
            JToken token = call.Args["parent"];
            given = token != null && token.Type != JTokenType.Null;
            if (!given) return null;
            if (token.Type == JTokenType.String && token.ToString().Trim().Trim('/').Length == 0) return null;
            return SceneQuery.Resolve(token, "parent").transform;
        }

        static void ApplyTransform(ToolCall call, Transform t)
        {
            bool world = call.Bool("world", false);
            Vector3? position = call.Vec3("position");
            Vector3? rotation = call.Vec3("rotation");
            Vector3? scale = call.Vec3("scale");
            if (position.HasValue)
            {
                if (world) t.position = position.Value;
                else t.localPosition = position.Value;
            }
            if (rotation.HasValue)
            {
                if (world) t.rotation = Quaternion.Euler(rotation.Value);
                else t.localRotation = Quaternion.Euler(rotation.Value);
            }
            if (scale.HasValue) t.localScale = scale.Value;
        }

        static ToolResult Create(ToolCall call)
        {
            string name = call.Require("name");
            bool parentGiven;
            Transform parent = ResolveParent(call, out parentGiven);

            GameObject go;
            string primitive = call.Str("primitive");
            if (string.IsNullOrEmpty(primitive) || string.Equals(primitive, "none", StringComparison.OrdinalIgnoreCase) || string.Equals(primitive, "empty", StringComparison.OrdinalIgnoreCase))
            {
                go = new GameObject(name);
            }
            else
            {
                PrimitiveType type;
                if (!Enum.TryParse(primitive, true, out type)) throw new ToolException("Unknown primitive: " + primitive + ". Use Cube, Sphere, Capsule, Cylinder, Plane or Quad.");
                go = GameObject.CreatePrimitive(type);
                go.name = name;
            }

            HumanTracker.MarkAgent(go);
            if (parent != null)
            {
                HumanTracker.MarkAgent(parent);
                go.transform.SetParent(parent, false);
            }
            ApplyTransform(call, go.transform);

            var failed = new List<string>();
            var names = call.Token("components") as JArray;
            if (names != null)
            {
                foreach (JToken n in names)
                {
                    Type type = TypeResolver.Component(n.ToString());
                    if (type == null || go.AddComponent(type) == null) failed.Add(n.ToString());
                }
            }

            Journal.Created(call.Agent, go);
            Guard.Claim(go, call.Agent);
            Guard.Dirty(go);
            string text = "Created " + SceneQuery.Describe(go);
            if (failed.Count > 0) text += ". Could not add components: " + string.Join(", ", failed);
            return ToolResult.Ok(text);
        }

        static ToolResult Update(ToolCall call)
        {
            GameObject go = SceneQuery.Resolve(call.Token("target"), "target");
            bool parentGiven;
            Transform parent = ResolveParent(call, out parentGiven);
            Guard.Check(go, call.Agent, parentGiven);
            if (parentGiven && parent != null && (parent == go.transform || parent.IsChildOf(go.transform)))
                throw new ToolException("An object cannot be parented to itself or to one of its children.");

            Journal.ObjectBefore(call.Agent, go);
            HumanTracker.MarkAgent(go);
            HumanTracker.MarkAgent(go.transform.parent);

            if (parentGiven)
            {
                HumanTracker.MarkAgent(parent);
                go.transform.SetParent(parent, true);
            }
            if (call.Has("name")) go.name = call.Str("name");
            ApplyTransform(call, go.transform);
            if (call.Has("tag"))
            {
                try { go.tag = call.Str("tag"); }
                catch (UnityException) { throw new ToolException("Tag \"" + call.Str("tag") + "\" does not exist in this project."); }
            }
            if (call.Has("layer"))
            {
                string layer = call.Str("layer");
                int index;
                if (!int.TryParse(layer, out index)) index = LayerMask.NameToLayer(layer);
                if (index < 0 || index > 31) throw new ToolException("Layer \"" + layer + "\" does not exist in this project.");
                go.layer = index;
            }
            if (call.Has("static")) go.isStatic = call.Bool("static", false);
            if (call.Has("active")) go.SetActive(call.Bool("active", true));

            Guard.Claim(go, call.Agent);
            Guard.Dirty((UnityEngine.Object)go);
            Guard.Dirty((UnityEngine.Object)go.transform);
            Guard.Dirty(go);
            return ToolResult.Ok("Updated " + SceneQuery.Describe(go));
        }

        static ToolResult Delete(ToolCall call)
        {
            GameObject go = SceneQuery.Resolve(call.Token("target"), "target");
            Guard.Check(go, call.Agent, true);
            string label = SceneQuery.Describe(go);
            Scene scene = go.scene;
            GoState state = GoState.Capture(go);
            HumanTracker.MarkAgent(go);
            HumanTracker.MarkAgent(go.transform.parent);
            Trash.Put(go);
            Journal.Trashed(call.Agent, go, state);
            Ownership.ReleaseObject(go.GetInstanceID());
            if (scene.IsValid() && !Application.isPlaying) UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            return ToolResult.Ok("Deleted " + label + ". The user can restore it from the Tandem window.");
        }

        static ToolResult Duplicate(ToolCall call)
        {
            GameObject source = SceneQuery.Resolve(call.Token("target"), "target");
            bool parentGiven;
            Transform parent = ResolveParent(call, out parentGiven);
            if (!parentGiven) parent = source.transform.parent;

            GameObject copy;
            GameObject prefabRoot = PrefabUtility.IsPartOfPrefabInstance(source) ? PrefabUtility.GetOutermostPrefabInstanceRoot(source) : null;
            if (prefabRoot == source)
            {
                string assetPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(source);
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                copy = asset != null ? (GameObject)PrefabUtility.InstantiatePrefab(asset, source.scene) : UnityEngine.Object.Instantiate(source);
                if (asset != null)
                {
                    PropertyModification[] mods = PrefabUtility.GetPropertyModifications(source);
                    if (mods != null) PrefabUtility.SetPropertyModifications(copy, mods);
                }
            }
            else
            {
                copy = UnityEngine.Object.Instantiate(source);
            }

            HumanTracker.MarkAgent(copy);
            HumanTracker.MarkAgent(parent);
            copy.transform.SetParent(parent, false);
            copy.transform.localPosition = source.transform.localPosition;
            copy.transform.localRotation = source.transform.localRotation;
            copy.transform.localScale = source.transform.localScale;
            copy.name = call.Str("name", source.name + " Copy");
            Vector3? position = call.Vec3("position");
            if (position.HasValue) copy.transform.localPosition = position.Value;

            Journal.Created(call.Agent, copy);
            Guard.Claim(copy, call.Agent);
            Guard.Dirty(copy);
            return ToolResult.Ok("Created " + SceneQuery.Describe(copy));
        }
    }
}
