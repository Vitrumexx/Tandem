using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Tandem
{
    internal static class ClaudeLocator
    {
        public static bool IsWindows
        {
            get { return Application.platform == RuntimePlatform.WindowsEditor; }
        }

        public static List<string> SearchDirectories()
        {
            var dirs = new List<string>();
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string dir in path.Split(Path.PathSeparator))
            {
                if (!string.IsNullOrEmpty(dir)) dirs.Add(dir.Trim().Trim('"'));
            }
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (IsWindows)
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                dirs.Add(Path.Combine(home, ".local", "bin"));
                dirs.Add(Path.Combine(home, ".claude", "local"));
                dirs.Add(Path.Combine(appData, "npm"));
                dirs.Add(Path.Combine(localAppData, "Programs", "claude"));
                dirs.Add(Path.Combine(home, ".bun", "bin"));
                dirs.Add(Path.Combine(home, "scoop", "shims"));
            }
            else
            {
                dirs.Add(Path.Combine(home, ".local", "bin"));
                dirs.Add(Path.Combine(home, ".claude", "local"));
                dirs.Add("/usr/local/bin");
                dirs.Add("/opt/homebrew/bin");
                dirs.Add(Path.Combine(home, ".npm-global", "bin"));
                dirs.Add(Path.Combine(home, ".bun", "bin"));
                dirs.Add("/usr/bin");
            }
            return dirs;
        }

        public static string Find()
        {
            string custom = TandemSettings.ClaudePath;
            if (!string.IsNullOrEmpty(custom))
            {
                custom = custom.Trim().Trim('"');
                if (File.Exists(custom)) return custom;
            }
            string[] names = IsWindows ? new[] { "claude.exe", "claude.cmd", "claude.bat" } : new[] { "claude" };
            foreach (string dir in SearchDirectories())
            {
                foreach (string name in names)
                {
                    try
                    {
                        string candidate = Path.Combine(dir, name);
                        if (File.Exists(candidate)) return candidate;
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            return null;
        }
    }
}
