#pragma warning disable 0618
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Tandem
{
    internal static class ComponentTools
    {
        public static void Register()
        {
            ToolRegistry.Register("component_add",
                "Adds a component to a GameObject.",
                new SchemaBuilder()
                    .Target("target", "Object that receives the component.", true)
                    .Add("type", "string", "Component type name, for example Rigidbody, BoxCollider, Light, or the class name of a project script.", true)
                    .Map("properties", "Optional property values to set right away, same format as component_set."),
                Add);

            ToolRegistry.Register("component_remove",
                "Removes a component from a GameObject.",
                new SchemaBuilder()
                    .Target("target", "Object that owns the component.", true)
                    .Add("type", "string", "Component type name.", true)
                    .Add("index", "integer", "Which one, when the object has several of this type. Default 0."),
                Remove);

            ToolRegistry.Register("component_set",
                "Sets serialized properties of a component. Property names are the ones printed by object_inspect (for example m_Mass) or their C# style form (mass). Values: numbers, booleans, strings, [x, y, z] vectors, colors as \"#RRGGBB\" or [r, g, b, a], enum names, arrays, and object references as {\"id\": 123}, {\"path\": \"Root/Child\"} or {\"asset\": \"Assets/...\"}.",
                new SchemaBuilder()
                    .Target("target", "Object that owns the component.", true)
                    .Add("type", "string", "Component type name.", true)
                    .Map("properties", "Map of property name to value.", true)
                    .Add("index", "integer", "Which one, when the object has several of this type. Default 0."),
                Set);
        }

        static Component FindComponent(GameObject go, string typeName, int index)
        {
            Type type = TypeResolver.RequireComponent(typeName);
            Component[] all = go.GetComponents(type);
            if (all.Length == 0) throw new ToolException(SceneQuery.Describe(go) + " has no " + type.Name + " component.");
            if (index < 0 || index >= all.Length) throw new ToolException("Index " + index + " is out of range: the object has " + all.Length + " " + type.Name + " component(s).");
            return all[index];
        }

        static string Apply(Component component, JObject properties)
        {
            var so = new SerializedObject(component);
            var done = new List<string>();
            var failed = new List<string>();
            foreach (var pair in properties)
            {
                SerializedProperty p = Values.Find(so, pair.Key);
                if (p == null)
                {
                    failed.Add(pair.Key + " (no such property)");
                    continue;
                }
                string error = Values.Write(p, pair.Value);
                if (error == null) done.Add(pair.Key);
                else failed.Add(pair.Key + " (" + error + ")");
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            Guard.Dirty((UnityEngine.Object)component);
            string text = done.Count > 0 ? "set " + string.Join(", ", done) : "nothing was set";
            if (failed.Count > 0) text += "; failed: " + string.Join("; ", failed) + ". Call object_inspect to see the exact property names.";
            return text;
        }

        static ToolResult Add(ToolCall call)
        {
            GameObject go = SceneQuery.Resolve(call.Token("target"), "target");
            Guard.Check(go, call.Agent, false);
            Type type = TypeResolver.RequireComponent(call.Require("type"));
            HumanTracker.MarkAgent(go);
            Component component = go.AddComponent(type);
            if (component == null) throw new ToolException("Unity refused to add " + type.Name + " to this object (it may already have one, or conflict with another component).");
            Journal.ComponentAdded(call.Agent, component);
            string text = "Added " + type.Name + " to " + SceneQuery.Describe(go);
            var properties = call.Token("properties") as JObject;
            if (properties != null && properties.Count > 0) text += "; " + Apply(component, properties);
            Guard.Claim(go, call.Agent);
            Guard.Dirty(go);
            return ToolResult.Ok(text);
        }

        static ToolResult Remove(ToolCall call)
        {
            GameObject go = SceneQuery.Resolve(call.Token("target"), "target");
            Guard.Check(go, call.Agent, false);
            Component component = FindComponent(go, call.Require("type"), call.Int("index", 0));
            if (component is Transform) throw new ToolException("The Transform cannot be removed.");
            string typeName = component.GetType().Name;
            HumanTracker.MarkAgent(go);
            Journal.ComponentRemoved(call.Agent, component);
            UnityEngine.Object.DestroyImmediate(component);
            Guard.Claim(go, call.Agent);
            Guard.Dirty(go);
            return ToolResult.Ok("Removed " + typeName + " from " + SceneQuery.Describe(go));
        }

        static ToolResult Set(ToolCall call)
        {
            GameObject go = SceneQuery.Resolve(call.Token("target"), "target");
            Guard.Check(go, call.Agent, false);
            Component component = FindComponent(go, call.Require("type"), call.Int("index", 0));
            var properties = call.Token("properties") as JObject;
            if (properties == null || properties.Count == 0) throw new ToolException("Argument properties must be a non-empty object.");
            HumanTracker.MarkAgent(go);
            Journal.ComponentBefore(call.Agent, component);
            string text = Apply(component, properties);
            Guard.Claim(go, call.Agent);
            Guard.Dirty(go);
            return ToolResult.Ok(component.GetType().Name + " on " + SceneQuery.Describe(go) + ": " + text);
        }
    }
}
