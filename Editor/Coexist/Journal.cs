#pragma warning disable 0618
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tandem
{
    internal enum ChangeKind
    {
        Created,
        Modified,
        ComponentModified,
        ComponentAdded,
        ComponentRemoved,
        Trashed,
        AssetCreated,
        FileWritten
    }

    internal sealed class ChangeEntry
    {
        public string id;
        public string agent;
        public int turn;
        public double time;
        public ChangeKind kind;
        public int objectId;
        public int componentId;
        public string componentType;
        public string label;
        public string path;
        public string before;
        public string backup;
        public bool existed;
        public string afterHash;
        public bool reverted;
        public string note;
    }

    internal sealed class GoState
    {
        public string name;
        public bool active;
        public string tag;
        public int layer;
        public bool isStatic;
        public int parentId;
        public int sibling;
        public float[] position;
        public float[] rotation;
        public float[] scale;
        public string scenePath;

        public static GoState Capture(GameObject go)
        {
            Transform t = go.transform;
            return new GoState
            {
                name = go.name,
                active = go.activeSelf,
                tag = go.tag,
                layer = go.layer,
                isStatic = go.isStatic,
                parentId = t.parent != null ? t.parent.gameObject.GetInstanceID() : 0,
                sibling = t.GetSiblingIndex(),
                position = new[] { t.localPosition.x, t.localPosition.y, t.localPosition.z },
                rotation = new[] { t.localRotation.x, t.localRotation.y, t.localRotation.z, t.localRotation.w },
                scale = new[] { t.localScale.x, t.localScale.y, t.localScale.z },
                scenePath = go.scene.path
            };
        }

        public void Apply(GameObject go)
        {
            Transform t = go.transform;
            Transform parent = null;
            if (parentId != 0)
            {
                var parentObject = EditorUtility.InstanceIDToObject(parentId) as GameObject;
                if (parentObject != null && !Trash.IsTrash(parentObject)) parent = parentObject.transform;
            }
            if (t.parent != parent) t.SetParent(parent, false);
            if (parent == null && !string.IsNullOrEmpty(scenePath) && go.scene.path != scenePath)
            {
                Scene scene = SceneManager.GetSceneByPath(scenePath);
                if (scene.IsValid() && scene.isLoaded) SceneManager.MoveGameObjectToScene(go, scene);
            }
            t.SetSiblingIndex(sibling);
            go.name = name;
            go.layer = layer;
            go.isStatic = isStatic;
            try { go.tag = tag; }
            catch (Exception) { }
            t.localPosition = new Vector3(position[0], position[1], position[2]);
            t.localRotation = new Quaternion(rotation[0], rotation[1], rotation[2], rotation[3]);
            t.localScale = new Vector3(scale[0], scale[1], scale[2]);
            if (go.activeSelf != active) go.SetActive(active);
        }
    }

    internal static class Hashing
    {
        public static string OfFile(string fullPath)
        {
            using (var md5 = MD5.Create())
            using (var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                return ToHex(md5.ComputeHash(stream));
            }
        }

        public static string OfText(string text)
        {
            using (var md5 = MD5.Create())
            {
                return ToHex(md5.ComputeHash(Encoding.UTF8.GetBytes(text)));
            }
        }

        static string ToHex(byte[] bytes)
        {
            var sb = new StringBuilder(bytes.Length * 2);
            foreach (byte b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }

    internal static class Journal
    {
        static readonly object Gate = new object();
        static readonly Dictionary<string, List<ChangeEntry>> ByAgent = new Dictionary<string, List<ChangeEntry>>();
        static readonly HashSet<string> Dirty = new HashSet<string>();
        static int version;

        public static Func<string, int> TurnOf = agent => 0;

        public static int Version
        {
            get { return version; }
        }

        public static void Load(string agent)
        {
            string file = TandemPaths.AgentDir(agent) + "/journal.json";
            var list = new List<ChangeEntry>();
            if (File.Exists(file))
            {
                try { list = JsonConvert.DeserializeObject<List<ChangeEntry>>(File.ReadAllText(file)) ?? new List<ChangeEntry>(); }
                catch (Exception) { list = new List<ChangeEntry>(); }
            }
            lock (Gate) ByAgent[agent] = list;
        }

        public static void Forget(string agent)
        {
            lock (Gate)
            {
                ByAgent.Remove(agent);
                Dirty.Remove(agent);
                version++;
            }
        }

        public static void SaveDirty()
        {
            List<string> agents;
            lock (Gate)
            {
                if (Dirty.Count == 0) return;
                agents = new List<string>(Dirty);
                Dirty.Clear();
            }
            foreach (string agent in agents)
            {
                string json;
                lock (Gate)
                {
                    List<ChangeEntry> list;
                    if (!ByAgent.TryGetValue(agent, out list)) continue;
                    json = JsonConvert.SerializeObject(list);
                }
                try { File.WriteAllText(TandemPaths.AgentDir(agent) + "/journal.json", json); }
                catch (Exception) { }
            }
        }

        public static List<ChangeEntry> Entries(string agent)
        {
            lock (Gate)
            {
                List<ChangeEntry> list;
                return ByAgent.TryGetValue(agent, out list) ? new List<ChangeEntry>(list) : new List<ChangeEntry>();
            }
        }

        static ChangeEntry Add(string agent, ChangeKind kind)
        {
            var e = new ChangeEntry
            {
                id = Guid.NewGuid().ToString("N").Substring(0, 10),
                agent = agent,
                turn = TurnOf(agent),
                time = Clock.Now,
                kind = kind
            };
            lock (Gate)
            {
                List<ChangeEntry> list;
                if (!ByAgent.TryGetValue(agent, out list))
                {
                    list = new List<ChangeEntry>();
                    ByAgent[agent] = list;
                }
                list.Add(e);
                Dirty.Add(agent);
                version++;
            }
            return e;
        }

        static bool Exists(string agent, Predicate<ChangeEntry> match)
        {
            lock (Gate)
            {
                List<ChangeEntry> list;
                return ByAgent.TryGetValue(agent, out list) && list.Exists(match);
            }
        }

        static void Touch(string agent)
        {
            lock (Gate)
            {
                Dirty.Add(agent);
                version++;
            }
        }

        public static void Created(string agent, GameObject go)
        {
            var e = Add(agent, ChangeKind.Created);
            e.objectId = go.GetInstanceID();
            e.label = go.name;
        }

        public static void ObjectBefore(string agent, GameObject go)
        {
            int id = go.GetInstanceID();
            int turn = TurnOf(agent);
            if (Exists(agent, x => !x.reverted && x.objectId == id && (x.kind == ChangeKind.Created || (x.kind == ChangeKind.Modified && x.turn == turn)))) return;
            var e = Add(agent, ChangeKind.Modified);
            e.objectId = id;
            e.label = go.name;
            e.before = JsonConvert.SerializeObject(GoState.Capture(go));
        }

        public static void ComponentBefore(string agent, Component c)
        {
            int objectId = c.gameObject.GetInstanceID();
            int componentId = c.GetInstanceID();
            int turn = TurnOf(agent);
            if (Exists(agent, x => !x.reverted && ((x.objectId == objectId && x.kind == ChangeKind.Created) || (x.componentId == componentId && x.turn == turn && (x.kind == ChangeKind.ComponentModified || x.kind == ChangeKind.ComponentAdded))))) return;
            var e = Add(agent, ChangeKind.ComponentModified);
            e.objectId = objectId;
            e.componentId = componentId;
            e.componentType = c.GetType().Name;
            e.label = c.gameObject.name + "." + e.componentType;
            e.before = EditorJsonUtility.ToJson(c);
        }

        public static void ComponentAdded(string agent, Component c)
        {
            int objectId = c.gameObject.GetInstanceID();
            if (Exists(agent, x => !x.reverted && x.objectId == objectId && x.kind == ChangeKind.Created)) return;
            var e = Add(agent, ChangeKind.ComponentAdded);
            e.objectId = objectId;
            e.componentId = c.GetInstanceID();
            e.componentType = c.GetType().Name;
            e.label = c.gameObject.name + " + " + e.componentType;
        }

        public static void ComponentRemoved(string agent, Component c)
        {
            int objectId = c.gameObject.GetInstanceID();
            if (Exists(agent, x => !x.reverted && x.objectId == objectId && x.kind == ChangeKind.Created)) return;
            var e = Add(agent, ChangeKind.ComponentRemoved);
            e.objectId = objectId;
            e.componentType = c.GetType().AssemblyQualifiedName;
            e.label = c.gameObject.name + " - " + c.GetType().Name;
            e.before = EditorJsonUtility.ToJson(c);
        }

        public static void Trashed(string agent, GameObject go, GoState state)
        {
            var e = Add(agent, ChangeKind.Trashed);
            e.objectId = go.GetInstanceID();
            e.label = state.name;
            e.before = JsonConvert.SerializeObject(state);
        }

        public static void AssetCreated(string agent, string path)
        {
            var e = Add(agent, ChangeKind.AssetCreated);
            e.path = path;
            e.label = path;
        }

        public static void FileBefore(string agent, string relative, string full)
        {
            int turn = TurnOf(agent);
            if (Exists(agent, x => !x.reverted && x.kind == ChangeKind.FileWritten && x.turn == turn && string.Equals(x.path, relative, StringComparison.OrdinalIgnoreCase))) return;
            var e = Add(agent, ChangeKind.FileWritten);
            e.path = relative;
            e.label = relative;
            e.existed = File.Exists(full);
            if (e.existed)
            {
                string dir = TandemPaths.AgentDir(agent) + "/backups/" + turn;
                Directory.CreateDirectory(dir);
                e.backup = dir + "/" + Hashing.OfText(relative.ToLowerInvariant()) + ".bak";
                try { File.Copy(full, e.backup, true); }
                catch (Exception) { e.backup = null; }
            }
        }

        public static void FileAfter(string agent, string relative, string hash)
        {
            lock (Gate)
            {
                List<ChangeEntry> list;
                if (!ByAgent.TryGetValue(agent, out list)) return;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    var x = list[i];
                    if (x.kind == ChangeKind.FileWritten && !x.reverted && string.Equals(x.path, relative, StringComparison.OrdinalIgnoreCase))
                    {
                        x.afterHash = hash;
                        break;
                    }
                }
                Dirty.Add(agent);
                version++;
            }
        }

        static string Done(ChangeEntry e, string note)
        {
            e.reverted = true;
            e.note = note;
            Touch(e.agent);
            return note;
        }

        static string Skip(ChangeEntry e, string note)
        {
            e.note = note;
            Touch(e.agent);
            return note;
        }

        static bool HumanChangedAfter(ChangeEntry e)
        {
            return e.objectId != 0 && Ownership.LastHumanTouch(e.objectId) > e.time;
        }

        const string HumanNote = "skipped: you changed this object after the agent did";

        public static string Revert(ChangeEntry e)
        {
            if (e.reverted) return "already reverted";
            switch (e.kind)
            {
                case ChangeKind.Created:
                {
                    var go = EditorUtility.InstanceIDToObject(e.objectId) as GameObject;
                    if (go == null) return Done(e, "object no longer exists");
                    if (HumanChangedAfter(e)) return Skip(e, HumanNote);
                    Scene scene = go.scene;
                    HumanTracker.MarkAgent(go);
                    HumanTracker.MarkAgent(go.transform.parent);
                    UnityEngine.Object.DestroyImmediate(go);
                    if (scene.IsValid()) EditorSceneManager.MarkSceneDirty(scene);
                    return Done(e, "removed");
                }
                case ChangeKind.Modified:
                {
                    var go = EditorUtility.InstanceIDToObject(e.objectId) as GameObject;
                    if (go == null) return Done(e, "object no longer exists");
                    if (HumanChangedAfter(e)) return Skip(e, HumanNote);
                    HumanTracker.MarkAgent(go);
                    HumanTracker.MarkAgent(go.transform.parent);
                    var state = JsonConvert.DeserializeObject<GoState>(e.before);
                    state.Apply(go);
                    HumanTracker.MarkAgent(go.transform.parent);
                    EditorSceneManager.MarkSceneDirty(go.scene);
                    return Done(e, "restored");
                }
                case ChangeKind.ComponentModified:
                {
                    var c = EditorUtility.InstanceIDToObject(e.componentId) as Component;
                    if (c == null) return Done(e, "component no longer exists");
                    if (HumanChangedAfter(e)) return Skip(e, HumanNote);
                    HumanTracker.MarkAgent(c.gameObject);
                    EditorJsonUtility.FromJsonOverwrite(e.before, c);
                    EditorUtility.SetDirty(c);
                    EditorSceneManager.MarkSceneDirty(c.gameObject.scene);
                    return Done(e, "restored");
                }
                case ChangeKind.ComponentAdded:
                {
                    var c = EditorUtility.InstanceIDToObject(e.componentId) as Component;
                    if (c == null) return Done(e, "component no longer exists");
                    if (HumanChangedAfter(e)) return Skip(e, HumanNote);
                    GameObject owner = c.gameObject;
                    HumanTracker.MarkAgent(owner);
                    UnityEngine.Object.DestroyImmediate(c);
                    EditorSceneManager.MarkSceneDirty(owner.scene);
                    return Done(e, "component removed");
                }
                case ChangeKind.ComponentRemoved:
                {
                    var go = EditorUtility.InstanceIDToObject(e.objectId) as GameObject;
                    if (go == null) return Done(e, "object no longer exists");
                    if (HumanChangedAfter(e)) return Skip(e, HumanNote);
                    Type type = Type.GetType(e.componentType);
                    if (type == null) return Skip(e, "skipped: component type not found");
                    HumanTracker.MarkAgent(go);
                    Component c = go.AddComponent(type);
                    if (c == null) return Skip(e, "skipped: component could not be added back");
                    EditorJsonUtility.FromJsonOverwrite(e.before, c);
                    EditorSceneManager.MarkSceneDirty(go.scene);
                    return Done(e, "component restored");
                }
                case ChangeKind.Trashed:
                {
                    var go = EditorUtility.InstanceIDToObject(e.objectId) as GameObject;
                    if (go == null) return Done(e, "object was purged and cannot be restored");
                    HumanTracker.MarkAgent(go);
                    Trash.TakeOut(go);
                    var state = JsonConvert.DeserializeObject<GoState>(e.before);
                    state.Apply(go);
                    HumanTracker.MarkAgent(go.transform.parent);
                    EditorSceneManager.MarkSceneDirty(go.scene);
                    return Done(e, "restored");
                }
                case ChangeKind.AssetCreated:
                {
                    if (AssetDatabase.LoadMainAssetAtPath(e.path) == null) return Done(e, "asset no longer exists");
                    AssetDatabase.MoveAssetToTrash(e.path);
                    return Done(e, "asset moved to the system trash");
                }
                case ChangeKind.FileWritten:
                {
                    string full = TandemPaths.ToFull(e.path);
                    bool present = File.Exists(full);
                    if (present && e.afterHash != null && Hashing.OfFile(full) != e.afterHash)
                        return Skip(e, "skipped: the file changed after the agent wrote it");
                    if (e.existed)
                    {
                        if (e.backup == null || !File.Exists(e.backup)) return Skip(e, "skipped: backup is missing");
                        File.Copy(e.backup, full, true);
                        Ownership.RememberAgentHash(e.path, Hashing.OfFile(full));
                    }
                    else if (present)
                    {
                        File.Delete(full);
                        if (File.Exists(full + ".meta")) File.Delete(full + ".meta");
                    }
                    RefreshCoordinator.Request();
                    return Done(e, e.existed ? "file restored" : "file removed");
                }
            }
            return "unsupported";
        }

        public static string RevertAll(string agent, int turn)
        {
            var list = Entries(agent);
            int reverted = 0;
            int skipped = 0;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var e = list[i];
                if (e.reverted) continue;
                if (turn >= 0 && e.turn != turn) continue;
                Revert(e);
                if (e.reverted) reverted++;
                else skipped++;
            }
            return "Reverted " + reverted + ", skipped " + skipped + ".";
        }

        public static void Accept(string agent)
        {
            List<ChangeEntry> list;
            lock (Gate)
            {
                if (!ByAgent.TryGetValue(agent, out list)) return;
                ByAgent[agent] = new List<ChangeEntry>();
                Dirty.Add(agent);
                version++;
            }
            foreach (var e in list)
            {
                if (e.kind == ChangeKind.Trashed && !e.reverted)
                {
                    var go = EditorUtility.InstanceIDToObject(e.objectId) as GameObject;
                    Trash.Purge(go);
                }
                if (e.backup != null)
                {
                    try { if (File.Exists(e.backup)) File.Delete(e.backup); }
                    catch (Exception) { }
                }
            }
        }
    }
}
