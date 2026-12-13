using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Tandem
{
    internal static class LogBuffer
    {
        sealed class Entry
        {
            public string type;
            public string text;
            public double time;
        }

        const string StateKey = "Tandem.LogBuffer";
        const int Capacity = 200;

        static readonly object Gate = new object();
        static List<Entry> entries = new List<Entry>();

        public static void Initialize()
        {
            string saved = SessionState.GetString(StateKey, "");
            if (!string.IsNullOrEmpty(saved))
            {
                try { entries = JsonConvert.DeserializeObject<List<Entry>>(saved) ?? new List<Entry>(); }
                catch (Exception) { entries = new List<Entry>(); }
            }
            Application.logMessageReceivedThreaded -= OnLog;
            Application.logMessageReceivedThreaded += OnLog;
            CompilationPipeline.compilationStarted -= OnCompilationStarted;
            CompilationPipeline.compilationStarted += OnCompilationStarted;
            CompilationPipeline.assemblyCompilationFinished -= OnAssemblyCompiled;
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
        }

        public static void Save()
        {
            lock (Gate)
            {
                SessionState.SetString(StateKey, JsonConvert.SerializeObject(entries));
            }
        }

        public static void Clear()
        {
            lock (Gate) entries.Clear();
        }

        public static string Read(int count, string filter)
        {
            var sb = new StringBuilder();
            lock (Gate)
            {
                var picked = new List<Entry>();
                for (int i = entries.Count - 1; i >= 0 && picked.Count < count; i--)
                {
                    if (Matches(entries[i].type, filter)) picked.Add(entries[i]);
                }
                picked.Reverse();
                double now = Clock.Now;
                foreach (var e in picked)
                {
                    sb.Append('[').Append(e.type).Append("] ");
                    sb.Append((int)Math.Max(0, now - e.time)).Append("s ago: ");
                    sb.AppendLine(e.text);
                }
            }
            if (sb.Length == 0) return "No matching console entries.";
            return sb.ToString();
        }

        static bool Matches(string type, string filter)
        {
            if (string.IsNullOrEmpty(filter) || filter == "all") return true;
            if (filter == "error") return type == "error" || type == "compile-error" || type == "exception";
            if (filter == "warning") return type == "warning" || type == "compile-warning";
            if (filter == "compile") return type.StartsWith("compile", StringComparison.Ordinal);
            return type == filter;
        }

        static void Add(string type, string text)
        {
            if (text == null) text = "";
            if (text.Length > 2000) text = text.Substring(0, 2000) + "...";
            lock (Gate)
            {
                entries.Add(new Entry { type = type, text = text, time = Clock.Now });
                if (entries.Count > Capacity) entries.RemoveRange(0, entries.Count - Capacity);
            }
        }

        static void OnLog(string condition, string stackTrace, LogType type)
        {
            switch (type)
            {
                case LogType.Error:
                case LogType.Assert:
                    Add("error", condition);
                    break;
                case LogType.Exception:
                    Add("exception", condition + "\n" + FirstLines(stackTrace, 4));
                    break;
                case LogType.Warning:
                    Add("warning", condition);
                    break;
                default:
                    Add("log", condition);
                    break;
            }
        }

        static string FirstLines(string text, int lines)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int index = -1;
            for (int i = 0; i < lines; i++)
            {
                int next = text.IndexOf('\n', index + 1);
                if (next < 0) return text;
                index = next;
            }
            return text.Substring(0, index);
        }

        static void OnCompilationStarted(object context)
        {
            lock (Gate)
            {
                entries.RemoveAll(e => e.type.StartsWith("compile", StringComparison.Ordinal));
            }
        }

        static void OnAssemblyCompiled(string assembly, CompilerMessage[] messages)
        {
            if (messages == null) return;
            foreach (var m in messages)
            {
                string type = m.type == CompilerMessageType.Error ? "compile-error" : "compile-warning";
                if (type == "compile-warning" && assembly.IndexOf("Tandem", StringComparison.Ordinal) < 0 && m.file != null && m.file.StartsWith("Packages", StringComparison.Ordinal)) continue;
                Add(type, m.file + "(" + m.line + "," + m.column + "): " + m.message);
            }
        }
    }
}
