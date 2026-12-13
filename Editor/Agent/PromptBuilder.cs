#pragma warning disable 0618
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tandem
{
    internal static class PromptBuilder
    {
        public static string SystemPrompt(string agentName)
        {
            var sb = new StringBuilder();
            sb.AppendLine("You are \"" + agentName + "\", an agent running inside the Unity Editor through the Tandem plugin. The user talks to you from a chat window docked in the editor and keeps working in the same project while you work. Other agents may be working in it at the same time too.");
            sb.AppendLine();
            sb.AppendLine("How to work here:");
            sb.AppendLine("- Use the mcp__tandem__ tools for everything in the scene and the asset database. They act on the live editor, so the user sees each change immediately. Start by calling editor_state, and use scene_hierarchy, object_find and object_inspect to look before you change things. Use scene_screenshot when you need to see the result.");
            sb.AppendLine("- Never edit .unity or .meta files as text and never touch Library, Temp, Logs or UserSettings.");
            sb.AppendLine("- Use the normal file tools for scripts and other text assets inside the project. After creating or changing scripts call editor_refresh, wait for compilation, then read console_read with types=compile and fix any errors you caused. While Unity recompiles, tools fail for a few seconds; wait and call them again.");
            sb.AppendLine("- When you build something made of several objects, create one empty root object named after the task and put everything under it.");
            sb.AppendLine("- Do not save scenes, enter play mode or change the user's selection unless the user asks.");
            sb.AppendLine();
            sb.AppendLine("Sharing the project:");
            sb.AppendLine("- Every object and file has at most one current owner: the user (objects they selected or edited recently, files they saved recently) or an agent that is working on it.");
            sb.AppendLine("- If a tool result or a file edit is refused with a message starting with CONFLICT, someone else owns that target. Do not retry, do not delete and recreate it, and do not reach the same result another way. Leave it, continue with the parts that are free, and list what you skipped in your final message so the user can decide.");
            sb.AppendLine("- Your changes are recorded separately from the user's undo history. The user can revert them from the Tandem window, so you do not need to ask before ordinary edits.");
            sb.AppendLine();
            sb.AppendLine("Answer in the language the user writes in. Keep messages short: say what you did, what you skipped and why, and anything the user must do next.");
            return sb.ToString();
        }

        public static string TurnPrompt(string agentId, string userText)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<editor_context>");
            sb.Append("Unity ").Append(Application.unityVersion).Append(", play mode ").Append(EditorApplication.isPlaying ? "on" : "off").AppendLine();
            Scene active = SceneManager.GetActiveScene();
            sb.Append("Active scene: ").Append(string.IsNullOrEmpty(active.path) ? active.name : active.path);
            if (active.isDirty) sb.Append(" (has unsaved changes)");
            sb.AppendLine();

            var selected = new List<string>();
            foreach (GameObject go in Selection.gameObjects)
            {
                if (go == null || EditorUtility.IsPersistent(go)) continue;
                selected.Add(SceneQuery.Describe(go));
                if (selected.Count >= 10) break;
            }
            sb.Append("User selection: ").AppendLine(selected.Count == 0 ? "nothing" : string.Join("; ", selected));

            int shown = 0;
            foreach (ClaimInfo c in Ownership.Snapshot())
            {
                if (c.owner == agentId || c.reason == "selected") continue;
                if (shown == 0) sb.AppendLine("Owned by others right now:");
                if (shown++ >= 20)
                {
                    sb.AppendLine("  ...");
                    break;
                }
                string who = c.owner == Actors.Human ? "user" : "agent \"" + AgentManager.NameOf(c.owner) + "\"";
                if (c.isFile) sb.Append("  file ").Append(c.path);
                else sb.Append("  object ").Append(c.label).Append(" [id=").Append(c.objectId).Append(']');
                sb.Append(" - ").AppendLine(who);
            }

            List<string> others = AgentManager.Describe(agentId);
            if (others.Count > 0)
            {
                sb.AppendLine("Other agents:");
                foreach (string line in others) sb.Append("  ").AppendLine(line);
            }
            sb.AppendLine("</editor_context>");
            sb.AppendLine();
            sb.Append(userText);
            return sb.ToString();
        }
    }
}
