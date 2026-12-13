#pragma warning disable 0618
using System;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Tandem
{
    internal static class AssetTools
    {
        public static void Register()
        {
            ToolRegistry.Register("asset_find",
                "Searches project assets with the same filter syntax as the Project window search, for example \"t:Prefab crate\", \"t:Material\", \"t:Script Player\".",
                new SchemaBuilder()
                    .Add("filter", "string", "Search filter.", true)
                    .Add("folder", "string", "Optional folder to search in, for example Assets/Prefabs.")
                    .Add("limit", "integer", "Maximum results. Default 50."),
                Find);

            ToolRegistry.Register("material_create",
                "Creates a material asset using the default shader of the active render pipeline, or updates its color if it already exists.",
                new SchemaBuilder()
                    .Add("path", "string", "Asset path ending in .mat, for example Assets/Tandem/Materials/Floor.mat.", true)
                    .Add("color", "string", "Base color as \"#RRGGBB\" or \"#RRGGBBAA\".")
                    .Add("shader", "string", "Optional shader name.")
                    .Add("metallic", "number", "Optional metallic value 0-1.")
                    .Add("smoothness", "number", "Optional smoothness value 0-1."),
                MaterialCreate);

            ToolRegistry.Register("material_assign",
                "Assigns a material asset to the renderer of a GameObject.",
                new SchemaBuilder()
                    .Target("target", "Object with a renderer.", true)
                    .Add("material", "string", "Material asset path.", true)
                    .Add("slot", "integer", "Material slot. Default 0."),
                MaterialAssign);

            ToolRegistry.Register("prefab_instantiate",
                "Places an instance of a prefab or model asset in the scene, keeping the prefab link.",
                new SchemaBuilder()
                    .Add("asset", "string", "Asset path of the prefab or model.", true)
                    .Add("name", "string", "Optional name for the instance.")
                    .Target("parent", "Optional parent object.")
                    .Vector("position", "Local position [x, y, z].")
                    .Vector("rotation", "Euler angles in degrees [x, y, z].")
                    .Vector("scale", "Local scale [x, y, z]."),
                PrefabInstantiate);

            ToolRegistry.Register("prefab_create",
                "Saves a scene GameObject as a new prefab asset and links the object to it.",
                new SchemaBuilder()
                    .Target("target", "Object to turn into a prefab.", true)
                    .Add("path", "string", "Asset path ending in .prefab.", true),
                PrefabCreate);
        }

        static string CheckAssetPath(string path, string extension)
        {
            path = path.Replace('\\', '/').Trim();
            if (!path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase)) throw new ToolException("The path must start with Assets/.");
            if (!path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) throw new ToolException("The path must end with " + extension + ".");
            return path;
        }

        static void EnsureFolder(string assetPath)
        {
            int slash = assetPath.LastIndexOf('/');
            if (slash <= 0) return;
            string folder = assetPath.Substring(0, slash);
            if (AssetDatabase.IsValidFolder(folder)) return;
            string[] parts = folder.Split('/');
            string current = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
                current = next;
            }
        }

        static void CheckFile(string path, string agent)
        {
            string reason;
            string owner = Ownership.OwnerOfFile(path, agent, out reason);
            if (owner != null) throw new ConflictException(path + " is " + reason + ".");
        }

        static ToolResult Find(ToolCall call)
        {
            string filter = call.Require("filter");
            int limit = Mathf.Clamp(call.Int("limit", 50), 1, 500);
            string folder = call.Str("folder");
            string[] guids = string.IsNullOrEmpty(folder) ? AssetDatabase.FindAssets(filter) : AssetDatabase.FindAssets(filter, new[] { folder.TrimEnd('/') });
            if (guids.Length == 0) return ToolResult.Ok("No assets match.");
            var sb = new StringBuilder();
            for (int i = 0; i < guids.Length && i < limit; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                Type type = AssetDatabase.GetMainAssetTypeAtPath(path);
                sb.Append(path).Append(" (").Append(type != null ? type.Name : "?").AppendLine(")");
            }
            if (guids.Length > limit) sb.Append("... ").Append(guids.Length - limit).AppendLine(" more.");
            return ToolResult.Ok(sb.ToString());
        }

        static Shader DefaultShader()
        {
            RenderPipelineAsset pipeline = GraphicsSettings.currentRenderPipeline;
            if (pipeline != null && pipeline.defaultShader != null) return pipeline.defaultShader;
            return Shader.Find("Standard");
        }

        static void SetColor(Material material, Color color)
        {
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
        }

        static void SetFloat(Material material, float value, params string[] names)
        {
            foreach (string name in names)
            {
                if (material.HasProperty(name)) material.SetFloat(name, value);
            }
        }

        static ToolResult MaterialCreate(ToolCall call)
        {
            string path = CheckAssetPath(call.Require("path"), ".mat");
            CheckFile(path, call.Agent);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool created = material == null;
            if (created)
            {
                Shader shader = call.Has("shader") ? Shader.Find(call.Str("shader")) : DefaultShader();
                if (shader == null) throw new ToolException("Shader not found: " + call.Str("shader", "default"));
                EnsureFolder(path);
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
                Journal.AssetCreated(call.Agent, path);
            }
            if (call.Has("color"))
            {
                Color color;
                if (!Values.TryColor(call.Token("color"), out color)) throw new ToolException("Could not read the color. Use \"#RRGGBB\".");
                SetColor(material, color);
            }
            if (call.Has("metallic")) SetFloat(material, call.Token("metallic").Value<float>(), "_Metallic");
            if (call.Has("smoothness")) SetFloat(material, call.Token("smoothness").Value<float>(), "_Smoothness", "_Glossiness");
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            Ownership.TouchFile(call.Agent, path, Clock.Now);
            return ToolResult.Ok((created ? "Created material " : "Updated material ") + path + " (shader " + material.shader.name + ")");
        }

        static ToolResult MaterialAssign(ToolCall call)
        {
            GameObject go = SceneQuery.Resolve(call.Token("target"), "target");
            Guard.Check(go, call.Agent, false);
            var renderer = go.GetComponent<Renderer>();
            if (renderer == null) throw new ToolException(SceneQuery.Describe(go) + " has no Renderer.");
            string path = call.Require("material");
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null) throw new ToolException("Material not found: " + path);
            int slot = call.Int("slot", 0);
            Material[] materials = renderer.sharedMaterials;
            if (slot < 0 || slot >= materials.Length) throw new ToolException("Slot " + slot + " is out of range: the renderer has " + materials.Length + " slot(s).");
            HumanTracker.MarkAgent(go);
            Journal.ComponentBefore(call.Agent, renderer);
            materials[slot] = material;
            renderer.sharedMaterials = materials;
            Guard.Dirty((UnityEngine.Object)renderer);
            Guard.Claim(go, call.Agent);
            Guard.Dirty(go);
            return ToolResult.Ok("Assigned " + path + " to " + SceneQuery.Describe(go));
        }

        static ToolResult PrefabInstantiate(ToolCall call)
        {
            string path = call.Require("asset");
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (asset == null) throw new ToolException("No prefab or model at " + path + ". Use asset_find to locate it.");
            Transform parent = call.Has("parent") ? SceneQuery.Resolve(call.Token("parent"), "parent").transform : null;
            var go = PrefabUtility.InstantiatePrefab(asset) as GameObject;
            if (go == null) throw new ToolException("Unity could not instantiate " + path);
            HumanTracker.MarkAgent(go);
            if (parent != null)
            {
                HumanTracker.MarkAgent(parent);
                go.transform.SetParent(parent, false);
            }
            if (call.Has("name")) go.name = call.Str("name");
            Vector3? position = call.Vec3("position");
            Vector3? rotation = call.Vec3("rotation");
            Vector3? scale = call.Vec3("scale");
            if (position.HasValue) go.transform.localPosition = position.Value;
            if (rotation.HasValue) go.transform.localRotation = Quaternion.Euler(rotation.Value);
            if (scale.HasValue) go.transform.localScale = scale.Value;
            Journal.Created(call.Agent, go);
            Guard.Claim(go, call.Agent);
            Guard.Dirty(go);
            return ToolResult.Ok("Instantiated " + path + " as " + SceneQuery.Describe(go));
        }

        static ToolResult PrefabCreate(ToolCall call)
        {
            GameObject go = SceneQuery.Resolve(call.Token("target"), "target");
            Guard.Check(go, call.Agent, true);
            string path = CheckAssetPath(call.Require("path"), ".prefab");
            CheckFile(path, call.Agent);
            if (AssetDatabase.LoadMainAssetAtPath(path) != null) throw new ToolException("An asset already exists at " + path + ". Choose another path.");
            EnsureFolder(path);
            HumanTracker.MarkAgent(go);
            bool success;
            PrefabUtility.SaveAsPrefabAssetAndConnect(go, path, InteractionMode.AutomatedAction, out success);
            if (!success) throw new ToolException("Unity could not save the prefab.");
            Journal.AssetCreated(call.Agent, path);
            Ownership.TouchFile(call.Agent, path, Clock.Now);
            Guard.Claim(go, call.Agent);
            Guard.Dirty(go);
            return ToolResult.Ok("Saved " + SceneQuery.Describe(go) + " as prefab " + path);
        }
    }
}
