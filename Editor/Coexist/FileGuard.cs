using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace Tandem
{
    internal static class FileGuard
    {
        static readonly string[] BlockedFolders = { "Library/", "Temp/", "Logs/", "obj/", ".git/", "UserSettings/" };

        const string ConflictAdvice = " Do not retry and do not work around it. Continue with the rest of the task and tell the user that this file was skipped.";

        static string PathOf(JObject body)
        {
            var input = body["tool_input"] as JObject;
            if (input == null) return null;
            var token = input["file_path"] ?? input["notebook_path"] ?? input["path"];
            return token != null && token.Type == JTokenType.String ? token.ToString() : null;
        }

        static JObject Allow()
        {
            return new JObject();
        }

        static JObject Deny(string reason)
        {
            return new JObject
            {
                ["hookSpecificOutput"] = new JObject
                {
                    ["hookEventName"] = "PreToolUse",
                    ["permissionDecision"] = "deny",
                    ["permissionDecisionReason"] = reason
                }
            };
        }

        public static JObject Pre(string agent, JObject body)
        {
            string file = PathOf(body);
            if (file == null) return Allow();
            string relative = TandemPaths.ToRelative(file);
            if (relative == null || relative.Length == 0)
                return Deny("Tandem only lets agents write files inside the Unity project folder.");
            if (relative.EndsWith(".unity", StringComparison.OrdinalIgnoreCase))
                return Deny("Scene files belong to the open editor. Change scenes with the mcp__tandem__ object and component tools instead of editing .unity files as text.");
            if (relative.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
                return Deny("Unity generates .meta files itself. Do not write them.");
            foreach (string folder in BlockedFolders)
            {
                if (relative.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                    return Deny("The folder " + folder + " is managed by Unity or git and is off limits.");
            }

            string reason;
            string owner = Ownership.OwnerOfFile(relative, agent, out reason);
            if (owner != null)
                return Deny("CONFLICT: " + relative + " is " + reason + "." + ConflictAdvice);

            string full = TandemPaths.ToFull(file);
            if (File.Exists(full))
            {
                double modified = Clock.FromUtc(File.GetLastWriteTimeUtc(full));
                double age = Clock.Now - modified;
                if (age < TandemSettings.HumanClaimSeconds)
                {
                    string hash = Hashing.OfFile(full);
                    if (!Ownership.IsAgentHash(relative, hash))
                    {
                        Ownership.TouchFile(Actors.Human, relative, modified);
                        return Deny("CONFLICT: " + relative + " was edited by the user " + (int)Math.Max(0, age) + "s ago." + ConflictAdvice);
                    }
                }
            }

            Journal.FileBefore(agent, relative, full);
            Ownership.TouchFile(agent, relative, Clock.Now);
            return Allow();
        }

        public static JObject Post(string agent, JObject body)
        {
            string file = PathOf(body);
            if (file == null) return Allow();
            string relative = TandemPaths.ToRelative(file);
            if (string.IsNullOrEmpty(relative)) return Allow();
            string full = TandemPaths.ToFull(file);
            if (!File.Exists(full)) return Allow();
            string hash = Hashing.OfFile(full);
            Ownership.RememberAgentHash(relative, hash);
            Journal.FileAfter(agent, relative, hash);
            return Allow();
        }
    }
}
