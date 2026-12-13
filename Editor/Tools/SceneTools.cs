#pragma warning disable 0618
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tandem
{
    internal static class SceneTools
    {
        public static void Register()
        {
            ToolRegistry.Register("editor_state",
                "Current state of the Unity Editor: version, play mode, compilation, open scenes, what the user has selected, and every object or file currently owned by the user or by another agent. Call this first and whenever a tool reports CONFLICT.",
                new SchemaBuilder(), EditorState);

            ToolRegistry.Register("scene_hierarchy",
                "Lists GameObjects of the open scenes as an indented tree with ids. Use root to list a subtree.",
                new SchemaBuilder()
                    .Target("root", "Optional object whose subtree to list.")
                    .Add("depth", "integer", "How many levels to show. Default 3.")
                    .Add("max_nodes", "integer", "Maximum number of objects to print. Default 250.")
                    .Add("components", "boolean", "Also print component type names. Default false."),
                Hierarchy);

            ToolRegistry.Register("object_find",
                "Finds GameObjects by name fragment, component type or tag. Returns paths and ids.",
                new SchemaBuilder()
                    .Add("name", "string", "Case-insensitive fragment of the object name.")
                    .Add("component", "string", "Component type name the object must have, for example Rigidbody.")
                    .Add("tag", "string", "Tag the object must have.")
                    .Add("limit", "integer", "Maximum results. Default 50."),
                Find);

            ToolRegistry.Register("object_inspect",
                "Shows one GameObject in detail: transform, tag, layer, and each component with its serialized properties (the names accepted by component_set).",
                new SchemaBuilder()
                    .Target("target", "Object to inspect.", true)
                    .Add("component", "string", "Only show this component type.")
                    .Add("max_properties", "integer", "Maximum properties per component. Default 40."),
                Inspect);

            ToolRegistry.Register("scene_screenshot",
                "Renders the scene to an image so you can see it. view=scene uses the Scene view camera, view=game uses the main camera. With target the camera frames that object instead.",
                new SchemaBuilder()
                    .Add("view", "string", "scene or game. Default scene.")
                    .Target("target", "Optional object to frame.")
                    .Vector("direction", "Optional view direction from the camera to the target, for example [-1, -1, 1]. Used with target.")
                    .Add("width", "integer", "Image width in pixels, 256-1280. Default 960."),
                Screenshot);

            ToolRegistry.Register("scene_save",
                "Saves the open scenes. Only works when the user enabled it in Tandem settings, because saving also writes the user's own unsaved changes.",
                new SchemaBuilder(), Save);
        }

        static ToolResult EditorState(ToolCall call)
        {
            var sb = new StringBuilder();
            sb.Append("Unity ").Append(Application.unityVersion);
            sb.Append(" | play mode: ").Append(EditorApplication.isPlaying ? "on" : "off");
            sb.Append(" | compiling: ").Append(EditorApplication.isCompiling ? "yes" : "no").AppendLine();
            sb.Append("You are agent \"").Append(AgentManager.NameOf(call.Agent)).AppendLine("\".");

            Scene active = SceneManager.GetActiveScene();
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                sb.Append(scene == active ? "Active scene: " : "Loaded scene: ");
                sb.Append(string.IsNullOrEmpty(scene.path) ? "(unsaved) " + scene.name : scene.path);
                if (scene.isDirty) sb.Append(" (has unsaved changes)");
                sb.AppendLine();
            }

            var others = AgentManager.Describe(call.Agent);
            if (others.Count > 0)
            {
                sb.AppendLine("Other agents:");
                foreach (string line in others) sb.Append("  ").AppendLine(line);
            }

            List<ClaimInfo> claims = Ownership.Snapshot();
            var lines = new List<string>();
            foreach (ClaimInfo c in claims)
            {
                if (c.owner == call.Agent) continue;
                string who = c.owner == Actors.Human ? "user" : "agent \"" + AgentManager.NameOf(c.owner) + "\"";
                if (c.isFile) lines.Add("file " + c.path + " - " + who + " (" + c.reason + ")");
                else
                {
                    var go = EditorUtility.InstanceIDToObject(c.objectId) as GameObject;
                    string label = go != null ? SceneQuery.Describe(go) : c.label + " [id=" + c.objectId + "]";
                    lines.Add("object " + label + " - " + who + " (" + c.reason + ")");
                }
            }
            if (lines.Count == 0) sb.AppendLine("Nothing is claimed by the user or other agents right now.");
            else
            {
                sb.AppendLine("Claimed by others (do not modify these):");
                foreach (string line in lines) sb.Append("  ").AppendLine(line);
            }
            return ToolResult.Ok(sb.ToString());
        }

        static ToolResult Hierarchy(ToolCall call)
        {
            int depth = Mathf.Clamp(call.Int("depth", 3), 1, 12);
            int budget = Mathf.Clamp(call.Int("max_nodes", 250), 1, 1500);
            bool components = call.Bool("components", false);
            var sb = new StringBuilder();
            int printed = 0;
            int hidden = 0;

            List<GameObject> roots;
            if (call.Has("root")) roots = new List<GameObject> { SceneQuery.Resolve(call.Token("root"), "root") };
            else roots = SceneQuery.Roots();

            foreach (GameObject root in roots) Print(root.transform, 0, depth, components, sb, ref printed, ref hidden, budget);
            if (hidden > 0) sb.Append("... ").Append(hidden).AppendLine(" more objects not shown. Use root, depth or max_nodes to see them.");
            if (sb.Length == 0) sb.Append("The scene is empty.");
            return ToolResult.Ok(sb.ToString());
        }

        static void Print(Transform t, int level, int depth, bool components, StringBuilder sb, ref int printed, ref int hidden, int budget)
        {
            if (printed >= budget)
            {
                hidden += 1 + CountDescendants(t);
                return;
            }
            GameObject go = t.gameObject;
            sb.Append(' ', level * 2).Append(go.name).Append(" [id=").Append(go.GetInstanceID()).Append(']');
            if (!go.activeSelf) sb.Append(" (inactive)");
            if (components)
            {
                sb.Append(" {");
                bool first = true;
                foreach (Component c in go.GetComponents<Component>())
                {
                    if (c == null || c is Transform) continue;
                    if (!first) sb.Append(", ");
                    sb.Append(c.GetType().Name);
                    first = false;
                }
                sb.Append('}');
            }
            if (level + 1 >= depth && t.childCount > 0) sb.Append(" (+").Append(CountDescendants(t)).Append(" descendants)");
            sb.AppendLine();
            printed++;
            if (level + 1 >= depth) return;
            for (int i = 0; i < t.childCount; i++) Print(t.GetChild(i), level + 1, depth, components, sb, ref printed, ref hidden, budget);
        }

        static int CountDescendants(Transform t)
        {
            int count = 0;
            for (int i = 0; i < t.childCount; i++) count += 1 + CountDescendants(t.GetChild(i));
            return count;
        }

        static ToolResult Find(ToolCall call)
        {
            string name = call.Str("name");
            string tag = call.Str("tag");
            int limit = Mathf.Clamp(call.Int("limit", 50), 1, 500);
            Type component = call.Has("component") ? TypeResolver.RequireComponent(call.Str("component")) : null;
            if (name == null && tag == null && component == null) throw new ToolException("Give at least one of: name, component, tag.");

            var sb = new StringBuilder();
            int found = 0;
            foreach (GameObject go in SceneQuery.All())
            {
                if (name != null && go.name.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (tag != null && go.tag != tag) continue;
                if (component != null && go.GetComponent(component) == null) continue;
                found++;
                if (found <= limit) sb.AppendLine(SceneQuery.Describe(go));
            }
            if (found == 0) return ToolResult.Ok("No objects match.");
            if (found > limit) sb.Append("... ").Append(found - limit).AppendLine(" more matches.");
            return ToolResult.Ok(sb.ToString());
        }

        static ToolResult Inspect(ToolCall call)
        {
            GameObject go = SceneQuery.Resolve(call.Token("target"), "target");
            int max = Mathf.Clamp(call.Int("max_properties", 40), 1, 200);
            string only = call.Str("component");
            Transform t = go.transform;
            var sb = new StringBuilder();
            sb.AppendLine(SceneQuery.Describe(go));
            sb.Append("active: ").Append(go.activeSelf ? "true" : "false");
            sb.Append(" | tag: ").Append(go.tag);
            sb.Append(" | layer: ").Append(LayerMask.LayerToName(go.layer));
            sb.Append(" | static: ").Append(go.isStatic ? "true" : "false").AppendLine();
            sb.Append("local position ").Append(Values.V(t.localPosition));
            sb.Append(" | local rotation ").Append(Values.V(t.localEulerAngles));
            sb.Append(" | local scale ").Append(Values.V(t.localScale)).AppendLine();
            sb.Append("world position ").Append(Values.V(t.position)).AppendLine();
            if (PrefabUtility.IsPartOfPrefabInstance(go))
                sb.Append("prefab instance of ").AppendLine(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go));
            sb.Append("children: ").Append(t.childCount).AppendLine();

            foreach (Component c in go.GetComponents<Component>())
            {
                if (c == null)
                {
                    sb.AppendLine("- <missing script>");
                    continue;
                }
                if (c is Transform) continue;
                string typeName = c.GetType().Name;
                if (only != null && !string.Equals(typeName, only, StringComparison.OrdinalIgnoreCase)) continue;
                sb.Append("- ").AppendLine(typeName);
                var so = new SerializedObject(c);
                SerializedProperty p = so.GetIterator();
                int count = 0;
                bool enter = true;
                while (p.NextVisible(enter))
                {
                    enter = false;
                    if (p.name == "m_Script") continue;
                    if (count++ >= max)
                    {
                        sb.AppendLine("    ...");
                        break;
                    }
                    sb.Append("    ").Append(p.propertyPath).Append(" = ").AppendLine(Values.Read(p));
                }
            }
            return ToolResult.Ok(sb.ToString());
        }

        static bool TryBounds(GameObject go, out Bounds bounds)
        {
            bounds = new Bounds(go.transform.position, Vector3.zero);
            bool any = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
            {
                if (!any) bounds = r.bounds;
                else bounds.Encapsulate(r.bounds);
                any = true;
            }
            return any;
        }

        static ToolResult Screenshot(ToolCall call)
        {
            string view = call.Str("view", "scene").ToLowerInvariant();
            int width = Mathf.Clamp(call.Int("width", 960), 256, 1280);
            int height = width * 9 / 16;

            Camera source = null;
            if (view == "game")
            {
                source = Camera.main;
                if (source == null) throw new ToolException("There is no camera tagged MainCamera. Use view=scene.");
            }
            else
            {
                SceneView sceneView = SceneView.lastActiveSceneView;
                if (sceneView != null) source = sceneView.camera;
            }

            var holder = new GameObject("__TandemCamera");
            holder.hideFlags = HideFlags.HideAndDontSave;
            RenderTexture target = null;
            Texture2D texture = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                Camera camera = holder.AddComponent<Camera>();
                if (source != null)
                {
                    camera.CopyFrom(source);
                    holder.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
                }
                else
                {
                    holder.transform.SetPositionAndRotation(new Vector3(0, 10, -10), Quaternion.Euler(40, 0, 0));
                }
                camera.enabled = false;
                camera.aspect = (float)width / height;

                string note = view == "game" ? "Game camera view." : "Scene view.";
                if (call.Has("target"))
                {
                    GameObject focus = SceneQuery.Resolve(call.Token("target"), "target");
                    Bounds bounds;
                    TryBounds(focus, out bounds);
                    float radius = Mathf.Max(bounds.extents.magnitude, 0.5f);
                    Vector3 direction = call.Vec3("direction") ?? new Vector3(-1f, -0.8f, 1f);
                    if (direction.sqrMagnitude < 0.0001f) direction = new Vector3(-1f, -0.8f, 1f);
                    direction.Normalize();
                    camera.orthographic = false;
                    camera.fieldOfView = 50f;
                    float distance = radius / Mathf.Sin(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.15f;
                    holder.transform.position = bounds.center - direction * distance;
                    holder.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
                    camera.nearClipPlane = Mathf.Max(0.01f, distance - radius * 3f);
                    camera.farClipPlane = distance + radius * 6f + 100f;
                    note = "Framed on " + SceneQuery.Describe(focus) + ".";
                }

                target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                texture = new Texture2D(width, height, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
                byte[] jpg = texture.EncodeToJPG(80);
                camera.targetTexture = null;
                return new ToolResult
                {
                    Text = note + " " + width + "x" + height + ".",
                    ImageBase64 = Convert.ToBase64String(jpg),
                    ImageMime = "image/jpeg"
                };
            }
            finally
            {
                RenderTexture.active = previous;
                if (target != null) RenderTexture.ReleaseTemporary(target);
                if (texture != null) UnityEngine.Object.DestroyImmediate(texture);
                UnityEngine.Object.DestroyImmediate(holder);
            }
        }

        static ToolResult Save(ToolCall call)
        {
            if (!TandemSettings.AllowSceneSave)
                return ToolResult.Fail("Saving scenes is disabled in Tandem settings. Ask the user to save with Ctrl+S, or to enable \"Agents may save scenes\".");
            if (EditorApplication.isPlaying) return ToolResult.Fail("Cannot save scenes in play mode.");
            bool ok = EditorSceneManager.SaveOpenScenes();
            return ok ? ToolResult.Ok("Open scenes saved.") : ToolResult.Fail("Unity could not save the open scenes.");
        }
    }
}
