using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Tandem
{
    internal static class McpProtocol
    {
        public const string ServerName = "tandem";
        public const string ServerVersion = "0.1.0";

        static readonly string[] KnownVersions = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };

        public static string Handle(string agent, string body)
        {
            JToken root;
            try
            {
                root = JToken.Parse(body);
            }
            catch (Exception)
            {
                return Error(null, -32700, "Parse error").ToString(Formatting.None);
            }

            var batch = root as JArray;
            if (batch != null)
            {
                var replies = new JArray();
                foreach (JToken item in batch)
                {
                    JObject reply = HandleOne(agent, item as JObject);
                    if (reply != null) replies.Add(reply);
                }
                return replies.Count == 0 ? null : replies.ToString(Formatting.None);
            }

            JObject single = HandleOne(agent, root as JObject);
            return single == null ? null : single.ToString(Formatting.None);
        }

        static JObject HandleOne(string agent, JObject message)
        {
            if (message == null) return Error(null, -32600, "Invalid request");
            JToken id = message["id"];
            string method = message.Value<string>("method");
            if (method == null) return null;
            if (id == null || id.Type == JTokenType.Null) return null;

            var parameters = message["params"] as JObject ?? new JObject();
            try
            {
                switch (method)
                {
                    case "initialize":
                        return Result(id, Initialize(parameters));
                    case "ping":
                        return Result(id, new JObject());
                    case "tools/list":
                        return Result(id, new JObject { ["tools"] = ToolRegistry.Describe() });
                    case "tools/call":
                        return Result(id, CallTool(agent, parameters));
                    case "resources/list":
                        return Result(id, new JObject { ["resources"] = new JArray() });
                    case "resources/templates/list":
                        return Result(id, new JObject { ["resourceTemplates"] = new JArray() });
                    case "prompts/list":
                        return Result(id, new JObject { ["prompts"] = new JArray() });
                    default:
                        return Error(id, -32601, "Method not found: " + method);
                }
            }
            catch (Exception e)
            {
                return Error(id, -32603, e.Message);
            }
        }

        static JObject Initialize(JObject parameters)
        {
            string requested = parameters.Value<string>("protocolVersion");
            string version = Array.IndexOf(KnownVersions, requested) >= 0 ? requested : "2025-06-18";
            return new JObject
            {
                ["protocolVersion"] = version,
                ["capabilities"] = new JObject { ["tools"] = new JObject { ["listChanged"] = false } },
                ["serverInfo"] = new JObject { ["name"] = ServerName, ["version"] = ServerVersion },
                ["instructions"] = "Live bridge into the Unity Editor. A human and other agents work in the same project at the same time. A tool result starting with CONFLICT means someone else owns that object or file: do not retry, continue elsewhere and report it."
            };
        }

        static JObject CallTool(string agent, JObject parameters)
        {
            string name = parameters.Value<string>("name");
            ToolDef tool = ToolRegistry.Find(name);
            if (tool == null) return ToolRegistry.ToJson(ToolResult.Fail("Unknown tool: " + name));
            var call = new ToolCall { Agent = agent, Args = parameters["arguments"] as JObject ?? new JObject() };
            ToolResult result;
            try
            {
                result = MainThread.Run(() => ToolRegistry.Execute(tool, call), 45000);
            }
            catch (TimeoutException)
            {
                result = ToolResult.Fail("The Unity Editor main thread is busy (compiling, importing or showing a dialog). Wait a few seconds and call the tool again.");
            }
            return ToolRegistry.ToJson(result);
        }

        static JObject Result(JToken id, JObject result)
        {
            return new JObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };
        }

        static JObject Error(JToken id, int code, string message)
        {
            return new JObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = id ?? JValue.CreateNull(),
                ["error"] = new JObject { ["code"] = code, ["message"] = message }
            };
        }
    }
}
