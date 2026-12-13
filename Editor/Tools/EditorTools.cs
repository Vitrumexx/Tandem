using UnityEditor;
using UnityEngine;

namespace Tandem
{
    internal static class EditorTools
    {
        public static void Register()
        {
            ToolRegistry.Register("console_read",
                "Reads recent Unity console entries, including script compile errors with file and line.",
                new SchemaBuilder()
                    .Add("types", "string", "all, error, warning, log or compile. Default all.")
                    .Add("count", "integer", "How many recent entries. Default 30.")
                    .Add("clear", "boolean", "Clear the buffer after reading. Default false."),
                ConsoleRead);

            ToolRegistry.Register("editor_refresh",
                "Asks Unity to import changed files and recompile scripts. Call it after creating or editing scripts or other asset files. Requests from all agents are merged into one refresh. While Unity recompiles, the tools are unavailable for several seconds; wait, call editor_state until compiling is no, then check console_read with types=compile.",
                new SchemaBuilder(), Refresh);
        }

        static ToolResult ConsoleRead(ToolCall call)
        {
            int count = Mathf.Clamp(call.Int("count", 30), 1, 200);
            string text = LogBuffer.Read(count, call.Str("types", "all"));
            if (call.Bool("clear", false)) LogBuffer.Clear();
            if (EditorApplication.isCompiling) text = "Unity is compiling right now; results may be incomplete.\n" + text;
            return ToolResult.Ok(text);
        }

        static ToolResult Refresh(ToolCall call)
        {
            if (EditorApplication.isPlaying) return ToolResult.Fail("Unity is in play mode. Scripts are recompiled after the user leaves play mode.");
            RefreshCoordinator.Request();
            return ToolResult.Ok("Refresh scheduled. If scripts changed, Unity will recompile and the tools will be unavailable for several seconds. Wait about 10 seconds, call editor_state until compiling is no, then call console_read with types=compile.");
        }
    }

    internal static class ToolCatalog
    {
        public static void RegisterAll()
        {
            ToolRegistry.Clear();
            SceneTools.Register();
            ObjectTools.Register();
            ComponentTools.Register();
            AssetTools.Register();
            EditorTools.Register();
        }
    }
}
