#pragma warning disable 0618
using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tandem
{
    internal static class SceneQuery
    {
        public static List<GameObject> Roots()
        {
            var list = new List<GameObject>();
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                foreach (GameObject root in scene.GetRootGameObjects())
                {
                    if (Trash.IsTrashRoot(root)) continue;
                    if ((root.hideFlags & HideFlags.HideInHierarchy) != 0) continue;
                    list.Add(root);
                }
            }
            return list;
        }

        public static IEnumerable<GameObject> All()
        {
            var stack = new Stack<Transform>();
            List<GameObject> roots = Roots();
            for (int i = roots.Count - 1; i >= 0; i--) stack.Push(roots[i].transform);
            while (stack.Count > 0)
            {
                Transform t = stack.Pop();
                yield return t.gameObject;
                for (int i = t.childCount - 1; i >= 0; i--) stack.Push(t.GetChild(i));
            }
        }

        public static string PathOf(GameObject go)
        {
            if (go == null) return "<null>";
            string path = go.name;
            Transform t = go.transform.parent;
            while (t != null)
            {
                path = t.name + "/" + path;
                t = t.parent;
            }
            return path;
        }

        public static string Describe(GameObject go)
        {
            return PathOf(go) + " [id=" + go.GetInstanceID() + "]";
        }

        public static GameObject Resolve(JToken token, string argument)
        {
            if (token == null || token.Type == JTokenType.Null) throw new ToolException("Missing required argument: " + argument);
            string error;
            GameObject go = Lookup(token, out error);
            if (go == null) throw new ToolException(error);
            return go;
        }

        public static GameObject TryResolve(string text)
        {
            string error;
            return Lookup(new JValue(text), out error);
        }

        static GameObject Lookup(JToken token, out string error)
        {
            error = null;
            int id;
            bool numeric = token.Type == JTokenType.Integer;
            if (numeric) id = token.Value<int>();
            else numeric = int.TryParse(token.ToString().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out id);

            if (numeric)
            {
                UnityEngine.Object obj = EditorUtility.InstanceIDToObject(id);
                GameObject byId = obj as GameObject;
                if (byId == null)
                {
                    var component = obj as Component;
                    if (component != null) byId = component.gameObject;
                }
                if (byId == null || EditorUtility.IsPersistent(byId) || Trash.IsTrash(byId))
                {
                    error = "No scene object with id " + id + ". Ids change when a scene is reloaded; call scene_hierarchy or object_find again.";
                    return null;
                }
                return byId;
            }

            string path = token.ToString().Trim().Trim('/');
            if (path.Length == 0)
            {
                error = "Empty object reference.";
                return null;
            }

            int slash = path.IndexOf('/');
            string first = slash < 0 ? path : path.Substring(0, slash);
            string rest = slash < 0 ? null : path.Substring(slash + 1);
            foreach (GameObject root in Roots())
            {
                if (root.name != first) continue;
                if (rest == null) return root;
                Transform found = root.transform.Find(rest);
                if (found != null) return found.gameObject;
            }

            if (slash < 0)
            {
                var matches = new List<GameObject>();
                foreach (GameObject go in All())
                {
                    if (go.name == path) matches.Add(go);
                    if (matches.Count > 6) break;
                }
                if (matches.Count == 1) return matches[0];
                if (matches.Count > 1)
                {
                    var names = new List<string>();
                    foreach (GameObject m in matches) names.Add(Describe(m));
                    error = "Several objects are named \"" + path + "\". Use an id: " + string.Join("; ", names);
                    return null;
                }
            }

            error = "Object not found: " + path + ". Call scene_hierarchy or object_find to get valid paths and ids.";
            return null;
        }
    }

    internal static class TypeResolver
    {
        static readonly Dictionary<string, Type> Cache = new Dictionary<string, Type>(StringComparer.Ordinal);

        public static Type Component(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Type cached;
            if (Cache.TryGetValue(name, out cached)) return cached;

            Type exactFull = null;
            Type exactUnity = null;
            Type exactAny = null;
            Type loose = null;
            foreach (Type t in TypeCache.GetTypesDerivedFrom<Component>())
            {
                if (t.IsAbstract || t.IsGenericTypeDefinition) continue;
                if (t.FullName == name) exactFull = t;
                else if (t.Name == name)
                {
                    if (t.Namespace != null && t.Namespace.StartsWith("UnityEngine", StringComparison.Ordinal)) exactUnity = t;
                    else if (exactAny == null) exactAny = t;
                }
                else if (loose == null && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) loose = t;
            }
            Type result = exactFull ?? exactUnity ?? exactAny ?? loose;
            if (result != null) Cache[name] = result;
            return result;
        }

        public static Type RequireComponent(string name)
        {
            Type t = Component(name);
            if (t == null) throw new ToolException("Unknown component type: " + name + ". If it is a new script, call editor_refresh, wait for compilation and check console_read for errors.");
            return t;
        }
    }

    internal static class Guard
    {
        public static void Check(GameObject go, string agent, bool withDescendants)
        {
            CheckOne(go, agent);
            if (!withDescendants) return;
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
            {
                if (t.gameObject != go) CheckOne(t.gameObject, agent);
            }
        }

        static void CheckOne(GameObject go, string agent)
        {
            string reason;
            string owner = Ownership.OwnerOfObject(go.GetInstanceID(), agent, out reason);
            if (owner != null) throw new ConflictException("\"" + SceneQuery.PathOf(go) + "\" is " + reason + ".");
        }

        public static void Claim(GameObject go, string agent)
        {
            if (go == null) return;
            Ownership.TouchObject(agent, go.GetInstanceID(), go.name);
            HumanTracker.MarkAgent(go);
        }

        public static void Dirty(GameObject go)
        {
            if (go == null || Application.isPlaying) return;
            if (go.scene.IsValid()) EditorSceneManager.MarkSceneDirty(go.scene);
        }

        public static void Dirty(UnityEngine.Object target)
        {
            if (target == null) return;
            EditorUtility.SetDirty(target);
            if (PrefabUtility.IsPartOfPrefabInstance(target)) PrefabUtility.RecordPrefabInstancePropertyModifications(target);
        }
    }
}
