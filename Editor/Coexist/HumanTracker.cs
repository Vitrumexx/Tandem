#pragma warning disable 0618
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Tandem
{
    internal static class HumanTracker
    {
        const double MarkWindow = 1.5;

        static readonly Dictionary<int, double> AgentMarks = new Dictionary<int, double>();
        static double lastCleanup;

        public static void Initialize()
        {
            ObjectChangeEvents.changesPublished -= OnChanges;
            ObjectChangeEvents.changesPublished += OnChanges;
            Selection.selectionChanged -= OnSelection;
            Selection.selectionChanged += OnSelection;
            OnSelection();
        }

        public static void MarkAgent(GameObject go)
        {
            if (go == null) return;
            AgentMarks[go.GetInstanceID()] = Clock.Now;
        }

        public static void MarkAgent(Transform t)
        {
            if (t == null) return;
            MarkAgent(t.gameObject);
        }

        public static void Tick()
        {
            double now = Clock.Now;
            if (now - lastCleanup < 5) return;
            lastCleanup = now;
            var dead = new List<int>();
            foreach (var kv in AgentMarks) if (now - kv.Value > MarkWindow * 4) dead.Add(kv.Key);
            foreach (int k in dead) AgentMarks.Remove(k);
            Ownership.Prune();
        }

        static void OnSelection()
        {
            var selected = new Dictionary<int, string>();
            foreach (var go in Selection.gameObjects)
            {
                if (go == null) continue;
                if (EditorUtility.IsPersistent(go)) continue;
                selected[go.GetInstanceID()] = go.name;
            }
            Ownership.SetSelection(selected);
        }

        static void OnChanges(ref ObjectChangeEventStream stream)
        {
            for (int i = 0; i < stream.length; i++)
            {
                switch (stream.GetEventType(i))
                {
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                    {
                        ChangeGameObjectOrComponentPropertiesEventArgs e;
                        stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out e);
                        Touch(e.instanceId);
                        break;
                    }
                    case ObjectChangeKind.ChangeGameObjectStructure:
                    {
                        ChangeGameObjectStructureEventArgs e;
                        stream.GetChangeGameObjectStructureEvent(i, out e);
                        Touch(e.instanceId);
                        break;
                    }
                    case ObjectChangeKind.ChangeGameObjectStructureHierarchy:
                    {
                        ChangeGameObjectStructureHierarchyEventArgs e;
                        stream.GetChangeGameObjectStructureHierarchyEvent(i, out e);
                        Touch(e.instanceId);
                        break;
                    }
                    case ObjectChangeKind.ChangeGameObjectParent:
                    {
                        ChangeGameObjectParentEventArgs e;
                        stream.GetChangeGameObjectParentEvent(i, out e);
                        Touch(e.instanceId);
                        break;
                    }
                    case ObjectChangeKind.CreateGameObjectHierarchy:
                    {
                        CreateGameObjectHierarchyEventArgs e;
                        stream.GetCreateGameObjectHierarchyEvent(i, out e);
                        Touch(e.instanceId);
                        break;
                    }
                }
            }
        }

        static void Touch(int instanceId)
        {
            Object obj = EditorUtility.InstanceIDToObject(instanceId);
            GameObject go = obj as GameObject;
            if (go == null)
            {
                var component = obj as Component;
                if (component != null) go = component.gameObject;
            }
            if (go == null) return;
            if (EditorUtility.IsPersistent(go)) return;
            if (Trash.IsTrash(go)) return;
            int id = go.GetInstanceID();
            double mark;
            if (AgentMarks.TryGetValue(id, out mark) && Clock.Now - mark < MarkWindow) return;
            Ownership.TouchObject(Actors.Human, id, go.name);
        }
    }
}
