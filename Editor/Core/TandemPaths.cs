using System;
using System.IO;
using UnityEngine;

namespace Tandem
{
    internal static class TandemPaths
    {
        static string projectRoot;
        static string dataRoot;

        public static string ProjectRoot
        {
            get { return projectRoot; }
        }

        public static string DataRoot
        {
            get { return dataRoot; }
        }

        public static void Initialize()
        {
            projectRoot = Normalize(Path.GetFullPath(Path.Combine(Application.dataPath, "..")));
            dataRoot = projectRoot + "/Library/Tandem";
            Directory.CreateDirectory(dataRoot);
        }

        public static string Normalize(string path)
        {
            return path.Replace('\\', '/').TrimEnd('/');
        }

        public static string AgentDir(string agentId)
        {
            string dir = dataRoot + "/agents/" + agentId;
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static string ToFull(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string full = Path.IsPathRooted(path) ? path : Path.Combine(projectRoot, path);
            return Normalize(Path.GetFullPath(full));
        }

        public static string ToRelative(string path)
        {
            string full = ToFull(path);
            if (full == null) return null;
            if (full.Length == projectRoot.Length && string.Equals(full, projectRoot, StringComparison.OrdinalIgnoreCase)) return "";
            if (!full.StartsWith(projectRoot + "/", StringComparison.OrdinalIgnoreCase)) return null;
            return full.Substring(projectRoot.Length + 1);
        }
    }
}
