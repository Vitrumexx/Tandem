using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Tandem
{
    internal sealed class ToolException : Exception
    {
        public ToolException(string message) : base(message)
        {
        }
    }

    internal sealed class ToolResult
    {
        public string Text;
        public bool IsError;
        public string ImageBase64;
        public string ImageMime;

        public static ToolResult Ok(string text)
        {
            return new ToolResult { Text = text };
        }

        public static ToolResult Fail(string text)
        {
            return new ToolResult { Text = text, IsError = true };
        }
    }

    internal sealed class ToolCall
    {
        public string Agent;
        public JObject Args;

        public JToken Token(string key)
        {
            JToken t = Args[key];
            return t == null || t.Type == JTokenType.Null ? null : t;
        }

        public bool Has(string key)
        {
            return Token(key) != null;
        }

        public string Str(string key, string fallback = null)
        {
            JToken t = Token(key);
            return t == null ? fallback : t.ToString();
        }

        public string Require(string key)
        {
            string value = Str(key);
            if (string.IsNullOrEmpty(value)) throw new ToolException("Missing required argument: " + key);
            return value;
        }

        public int Int(string key, int fallback)
        {
            JToken t = Token(key);
            if (t == null) return fallback;
            if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return (int)t.Value<double>();
            int parsed;
            return int.TryParse(t.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? parsed : fallback;
        }

        public bool Bool(string key, bool fallback)
        {
            JToken t = Token(key);
            if (t == null) return fallback;
            if (t.Type == JTokenType.Boolean) return t.Value<bool>();
            string s = t.ToString().ToLowerInvariant();
            if (s == "true" || s == "1" || s == "yes") return true;
            if (s == "false" || s == "0" || s == "no") return false;
            return fallback;
        }

        public Vector3? Vec3(string key)
        {
            JToken t = Token(key);
            if (t == null) return null;
            Vector3 v;
            if (!Values.TryVector3(t, out v)) throw new ToolException("Argument " + key + " must be an array of three numbers, for example [0, 1, 0].");
            return v;
        }
    }

    internal sealed class ToolDef
    {
        public string Name;
        public string Description;
        public JObject Schema;
        public Func<ToolCall, ToolResult> Run;
    }

    internal sealed class SchemaBuilder
    {
        readonly JObject properties = new JObject();
        readonly JArray required = new JArray();

        public SchemaBuilder Add(string name, string type, string description, bool isRequired = false)
        {
            properties[name] = new JObject { ["type"] = type, ["description"] = description };
            if (isRequired) required.Add(name);
            return this;
        }

        public SchemaBuilder Target(string name, string description, bool isRequired = false)
        {
            properties[name] = new JObject
            {
                ["type"] = new JArray("integer", "string"),
                ["description"] = description + " Accepts the numeric id shown as [id=...] or a hierarchy path such as Environment/Props/Crate."
            };
            if (isRequired) required.Add(name);
            return this;
        }

        public SchemaBuilder Vector(string name, string description)
        {
            properties[name] = new JObject
            {
                ["type"] = "array",
                ["items"] = new JObject { ["type"] = "number" },
                ["minItems"] = 3,
                ["maxItems"] = 3,
                ["description"] = description
            };
            return this;
        }

        public SchemaBuilder Strings(string name, string description)
        {
            properties[name] = new JObject
            {
                ["type"] = "array",
                ["items"] = new JObject { ["type"] = "string" },
                ["description"] = description
            };
            return this;
        }

        public SchemaBuilder Map(string name, string description, bool isRequired = false)
        {
            properties[name] = new JObject { ["type"] = "object", ["description"] = description };
            if (isRequired) required.Add(name);
            return this;
        }

        public JObject Build()
        {
            return new JObject { ["type"] = "object", ["properties"] = properties, ["required"] = required };
        }
    }

    internal static class ToolRegistry
    {
        static readonly List<ToolDef> Tools = new List<ToolDef>();
        static readonly Dictionary<string, ToolDef> ByName = new Dictionary<string, ToolDef>();

        public static IReadOnlyList<ToolDef> All
        {
            get { return Tools; }
        }

        public static void Clear()
        {
            Tools.Clear();
            ByName.Clear();
        }

        public static void Register(string name, string description, SchemaBuilder schema, Func<ToolCall, ToolResult> run)
        {
            var def = new ToolDef { Name = name, Description = description, Schema = schema.Build(), Run = run };
            Tools.Add(def);
            ByName[name] = def;
        }

        public static ToolDef Find(string name)
        {
            ToolDef def;
            return name != null && ByName.TryGetValue(name, out def) ? def : null;
        }

        public static JArray Describe()
        {
            var array = new JArray();
            foreach (ToolDef def in Tools)
            {
                array.Add(new JObject
                {
                    ["name"] = def.Name,
                    ["description"] = def.Description,
                    ["inputSchema"] = def.Schema
                });
            }
            return array;
        }

        public static ToolResult Execute(ToolDef tool, ToolCall call)
        {
            try
            {
                return tool.Run(call);
            }
            catch (ConflictException e)
            {
                return ToolResult.Fail("CONFLICT: " + e.Message + " Do not retry and do not work around it. Continue with the rest of the task and tell the user what was skipped.");
            }
            catch (ToolException e)
            {
                return ToolResult.Fail(e.Message);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return ToolResult.Fail(e.GetType().Name + ": " + e.Message);
            }
        }

        public static JObject ToJson(ToolResult result)
        {
            var content = new JArray();
            if (!string.IsNullOrEmpty(result.ImageBase64))
            {
                content.Add(new JObject
                {
                    ["type"] = "image",
                    ["data"] = result.ImageBase64,
                    ["mimeType"] = result.ImageMime ?? "image/png"
                });
            }
            content.Add(new JObject { ["type"] = "text", ["text"] = result.Text ?? "" });
            return new JObject { ["content"] = content, ["isError"] = result.IsError };
        }
    }
}
