using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Tandem
{
    internal sealed class TranscriptItem
    {
        public string role;
        public string text;
        public string toolName;
        public string toolId;
        public string status;
        public int rev;
    }

    internal sealed class AgentState
    {
        public string id;
        public string name;
        public string token;
        public string sessionId;
        public string model;
        public int turn;
        public bool running;
        public int pid;
        public string outPath;
        public string errPath;
        public string donePath;
        public string pidPath;
        public long offset;
        public double startedAt;
        public double finishedAt;
        public double costUsd;
        public string lastPrompt;
        public List<string> queue = new List<string>();
        public List<TranscriptItem> transcript = new List<TranscriptItem>();
    }

    internal sealed class Agent
    {
        const int MaxTranscript = 400;

        public AgentState S;
        public int Version;
        public string Live = "";

        bool dirty;
        double lastSave;
        double doneSeenAt;

        public Agent(AgentState state)
        {
            S = state;
        }

        public string StatePath
        {
            get { return TandemPaths.AgentDir(S.id) + "/state.json"; }
        }

        public void Save()
        {
            try
            {
                File.WriteAllText(StatePath, JsonConvert.SerializeObject(S));
                dirty = false;
                lastSave = Clock.Now;
            }
            catch (Exception)
            {
            }
        }

        void Changed()
        {
            Version++;
            dirty = true;
        }

        TranscriptItem AddItem(string role, string text)
        {
            var item = new TranscriptItem { role = role, text = text ?? "" };
            S.transcript.Add(item);
            if (S.transcript.Count > MaxTranscript) S.transcript.RemoveRange(0, S.transcript.Count - MaxTranscript);
            Changed();
            return item;
        }

        public void Info(string text)
        {
            AddItem("info", text);
        }

        public void Send(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return;
            S.queue.Add(text);
            TranscriptItem item = AddItem("user", text);
            item.status = "queued";
        }

        public void NewChat()
        {
            if (S.running) Stop();
            S.sessionId = null;
            S.queue.Clear();
            S.transcript.Clear();
            S.costUsd = 0;
            Live = "";
            Changed();
            Save();
        }

        bool PreviousExited()
        {
            if (string.IsNullOrEmpty(S.donePath)) return true;
            if (File.Exists(S.donePath)) return true;
            return Clock.Now - S.finishedAt > 10;
        }

        public void Tick()
        {
            if (S.running) Pump();
            if (!S.running && S.queue.Count > 0 && PreviousExited())
            {
                string next = S.queue[0];
                S.queue.RemoveAt(0);
                StartTurn(next);
            }
            if (dirty && Clock.Now - lastSave > 1) Save();
        }

        static string WinQuote(string value)
        {
            return "\"" + value.Replace("%", "%%") + "\"";
        }

        static string ShQuote(string value)
        {
            return "'" + value.Replace("'", "'\\''") + "'";
        }

        string BuildAllowedTools()
        {
            var list = new List<string> { "Read", "Glob", "Grep" };
            if (TandemSettings.AllowFileEdits)
            {
                list.Add("Edit");
                list.Add("Write");
            }
            if (TandemSettings.AllowShell) list.Add("Bash");
            foreach (ToolDef tool in ToolRegistry.All) list.Add("mcp__" + McpProtocol.ServerName + "__" + tool.Name);
            return string.Join(",", list);
        }

        static string BuildDisallowedTools()
        {
            var list = new List<string>();
            if (!TandemSettings.AllowShell) list.Add("Bash");
            if (!TandemSettings.AllowFileEdits)
            {
                list.Add("Edit");
                list.Add("Write");
                list.Add("NotebookEdit");
            }
            return string.Join(",", list);
        }

        void WriteConfigs(string dir, string baseUrl)
        {
            var headers = new JObject { ["Authorization"] = "Bearer " + S.token };
            var mcp = new JObject
            {
                ["mcpServers"] = new JObject
                {
                    [McpProtocol.ServerName] = new JObject
                    {
                        ["type"] = "http",
                        ["url"] = baseUrl + "/mcp",
                        ["headers"] = headers
                    }
                }
            };
            File.WriteAllText(dir + "/mcp.json", mcp.ToString());

            var pre = new JObject
            {
                ["matcher"] = "Edit|Write|MultiEdit|NotebookEdit",
                ["hooks"] = new JArray
                {
                    new JObject
                    {
                        ["type"] = "http",
                        ["url"] = baseUrl + "/hooks/pre",
                        ["headers"] = headers.DeepClone(),
                        ["timeout"] = 20,
                        ["onFailure"] = "block"
                    }
                }
            };
            var post = new JObject
            {
                ["matcher"] = "Edit|Write|MultiEdit|NotebookEdit",
                ["hooks"] = new JArray
                {
                    new JObject
                    {
                        ["type"] = "http",
                        ["url"] = baseUrl + "/hooks/post",
                        ["headers"] = headers.DeepClone(),
                        ["timeout"] = 20
                    }
                }
            };
            var settings = new JObject
            {
                ["hooks"] = new JObject
                {
                    ["PreToolUse"] = new JArray { pre },
                    ["PostToolUse"] = new JArray { post }
                }
            };
            File.WriteAllText(dir + "/settings.json", settings.ToString());
            File.WriteAllText(dir + "/system.md", PromptBuilder.SystemPrompt(S.name), new UTF8Encoding(false));
        }

        void StartTurn(string text)
        {
            foreach (TranscriptItem item in S.transcript)
            {
                if (item.role == "user" && item.status == "queued" && item.text == text)
                {
                    item.status = null;
                    item.rev++;
                    break;
                }
            }
            Changed();

            string claude = ClaudeLocator.Find();
            if (claude == null)
            {
                AddItem("error", "Claude Code was not found on this computer. Install it from https://code.claude.com/docs, run \"claude\" once in a terminal to sign in, then press Send again. If it is installed in an unusual place, set the path in Tandem settings.");
                S.queue.Clear();
                return;
            }
            if (!BridgeServer.EnsureRunning())
            {
                AddItem("error", "Tandem could not open a local port for its editor bridge. Change the port in Tandem settings.");
                S.queue.Clear();
                return;
            }

            S.turn++;
            AgentManager.SetTurn(S.id, S.turn);
            string dir = TandemPaths.AgentDir(S.id);
            string baseUrl = "http://127.0.0.1:" + BridgeServer.Port;
            string stem = dir + "/turn-" + S.turn;
            string promptPath = stem + ".prompt.txt";
            S.outPath = stem + ".jsonl";
            S.errPath = stem + ".err.log";
            S.donePath = stem + ".done";
            S.pidPath = stem + ".pid";
            S.lastPrompt = text.Length > 160 ? text.Substring(0, 160) + "..." : text;

            try
            {
                WriteConfigs(dir, baseUrl);
                File.WriteAllText(promptPath, PromptBuilder.TurnPrompt(S.id, text), new UTF8Encoding(false));
                foreach (string stale in new[] { S.outPath, S.errPath, S.donePath, S.pidPath })
                {
                    if (File.Exists(stale)) File.Delete(stale);
                }
                CleanOldTurns(dir);

                bool windows = ClaudeLocator.IsWindows;
                Func<string, string> q = windows ? (Func<string, string>)WinQuote : ShQuote;
                var args = new StringBuilder();
                args.Append(" -p --output-format stream-json --verbose --include-partial-messages");
                args.Append(" --mcp-config ").Append(q(dir + "/mcp.json")).Append(" --strict-mcp-config");
                args.Append(" --settings ").Append(q(dir + "/settings.json"));
                args.Append(" --append-system-prompt-file ").Append(q(dir + "/system.md"));
                args.Append(" --allowedTools ").Append(q(BuildAllowedTools()));
                string disallowed = BuildDisallowedTools();
                if (disallowed.Length > 0) args.Append(" --disallowedTools ").Append(q(disallowed));
                if (TandemSettings.AllowFileEdits) args.Append(" --permission-mode acceptEdits");
                if (!string.IsNullOrEmpty(S.sessionId)) args.Append(" --resume ").Append(q(S.sessionId));
                if (!string.IsNullOrEmpty(TandemSettings.Model)) args.Append(" --model ").Append(q(TandemSettings.Model));

                ProcessStartInfo info;
                if (windows)
                {
                    string script = stem + ".cmd";
                    string lower = claude.ToLowerInvariant();
                    bool batch = lower.EndsWith(".cmd") || lower.EndsWith(".bat");
                    var sb = new StringBuilder();
                    sb.Append("@echo off\r\n");
                    sb.Append("chcp 65001 >nul\r\n");
                    sb.Append("cd /d ").Append(WinQuote(TandemPaths.ProjectRoot.Replace('/', '\\'))).Append("\r\n");
                    sb.Append(batch ? "call " : "").Append(WinQuote(claude)).Append(args);
                    sb.Append(" < ").Append(WinQuote(promptPath.Replace('/', '\\')));
                    sb.Append(" > ").Append(WinQuote(S.outPath.Replace('/', '\\')));
                    sb.Append(" 2> ").Append(WinQuote(S.errPath.Replace('/', '\\'))).Append("\r\n");
                    sb.Append("echo %errorlevel% > ").Append(WinQuote(S.donePath.Replace('/', '\\'))).Append("\r\n");
                    File.WriteAllText(script, sb.ToString(), new UTF8Encoding(false));
                    info = new ProcessStartInfo("cmd.exe", "/d /c \"" + script.Replace('/', '\\') + "\"");
                }
                else
                {
                    string script = stem + ".sh";
                    var sb = new StringBuilder();
                    sb.Append("#!/bin/sh\n");
                    sb.Append("cd ").Append(ShQuote(TandemPaths.ProjectRoot)).Append("\n");
                    sb.Append(ShQuote(claude)).Append(args);
                    sb.Append(" < ").Append(ShQuote(promptPath));
                    sb.Append(" > ").Append(ShQuote(S.outPath));
                    sb.Append(" 2> ").Append(ShQuote(S.errPath)).Append(" &\n");
                    sb.Append("child=$!\n");
                    sb.Append("echo $child > ").Append(ShQuote(S.pidPath)).Append("\n");
                    sb.Append("wait $child\n");
                    sb.Append("echo $? > ").Append(ShQuote(S.donePath)).Append("\n");
                    File.WriteAllText(script, sb.ToString(), new UTF8Encoding(false));
                    info = new ProcessStartInfo("/bin/sh", "\"" + script + "\"");
                }
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                info.WorkingDirectory = TandemPaths.ProjectRoot;
                string claudeDir = Path.GetDirectoryName(claude);
                string existing = info.EnvironmentVariables.ContainsKey("PATH") ? info.EnvironmentVariables["PATH"] : "";
                info.EnvironmentVariables["PATH"] = claudeDir + Path.PathSeparator + existing + Path.PathSeparator + string.Join(Path.PathSeparator.ToString(), ClaudeLocator.SearchDirectories().ToArray());

                Process process = Process.Start(info);
                S.pid = process != null ? process.Id : 0;
            }
            catch (Exception e)
            {
                AddItem("error", "Could not start Claude Code: " + e.Message);
                S.queue.Clear();
                return;
            }

            S.running = true;
            S.offset = 0;
            S.startedAt = Clock.Now;
            doneSeenAt = 0;
            Live = "";
            AgentManager.SetBusy(S.id, true);
            Changed();
            Save();
        }

        static void CleanOldTurns(string dir)
        {
            try
            {
                var files = new List<string>(Directory.GetFiles(dir, "turn-*"));
                if (files.Count < 40) return;
                files.Sort((a, b) => File.GetLastWriteTimeUtc(a).CompareTo(File.GetLastWriteTimeUtc(b)));
                for (int i = 0; i < files.Count - 24; i++) File.Delete(files[i]);
            }
            catch (Exception)
            {
            }
        }

        public void Stop()
        {
            if (!S.running) return;
            try
            {
                if (ClaudeLocator.IsWindows)
                {
                    if (S.pid > 0)
                    {
                        var kill = new ProcessStartInfo("taskkill", "/PID " + S.pid + " /T /F") { UseShellExecute = false, CreateNoWindow = true };
                        Process.Start(kill);
                    }
                }
                else
                {
                    int child = 0;
                    if (File.Exists(S.pidPath)) int.TryParse(File.ReadAllText(S.pidPath).Trim(), out child);
                    if (child > 0)
                    {
                        var kill = new ProcessStartInfo("/bin/kill", "-INT " + child) { UseShellExecute = false, CreateNoWindow = true };
                        Process.Start(kill);
                    }
                }
            }
            catch (Exception)
            {
            }
            S.queue.Clear();
            foreach (TranscriptItem item in S.transcript)
            {
                if (item.status == "queued" || item.status == "running")
                {
                    item.status = "cancelled";
                    item.rev++;
                }
            }
            AddItem("info", "Stopped.");
            Finish();
        }

        void Finish()
        {
            S.running = false;
            S.finishedAt = Clock.Now;
            Live = "";
            AgentManager.SetBusy(S.id, false);
            Ownership.ReleaseOwner(S.id);
            Changed();
            Save();
        }

        void Pump()
        {
            bool sawResult = false;
            if (File.Exists(S.outPath))
            {
                try
                {
                    using (var stream = new FileStream(S.outPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        long available = stream.Length - S.offset;
                        if (available > 0)
                        {
                            int toRead = (int)Math.Min(available, 8 * 1024 * 1024);
                            var buffer = new byte[toRead];
                            stream.Seek(S.offset, SeekOrigin.Begin);
                            int read = 0;
                            while (read < toRead)
                            {
                                int n = stream.Read(buffer, read, toRead - read);
                                if (n <= 0) break;
                                read += n;
                            }
                            int last = Array.LastIndexOf(buffer, (byte)'\n', read - 1);
                            if (last >= 0)
                            {
                                string chunk = Encoding.UTF8.GetString(buffer, 0, last);
                                S.offset += last + 1;
                                foreach (string raw in chunk.Split('\n'))
                                {
                                    string line = raw.Trim();
                                    if (line.Length == 0 || line[0] != '{') continue;
                                    JObject e;
                                    try { e = JObject.Parse(line); }
                                    catch (Exception) { continue; }
                                    if (HandleEvent(e)) sawResult = true;
                                }
                                dirty = true;
                            }
                        }
                    }
                }
                catch (IOException)
                {
                }
            }

            if (sawResult)
            {
                Finish();
                return;
            }

            if (File.Exists(S.donePath))
            {
                if (doneSeenAt == 0)
                {
                    doneSeenAt = Clock.Now;
                    return;
                }
                if (Clock.Now - doneSeenAt < 0.5) return;
                string error = "";
                try { if (File.Exists(S.errPath)) error = File.ReadAllText(S.errPath).Trim(); }
                catch (Exception) { }
                if (error.Length > 1500) error = error.Substring(error.Length - 1500);
                AddItem("error", "Claude Code exited without finishing the turn." + (error.Length > 0 ? "\n" + error : " Run \"claude\" in a terminal to check that it starts and that you are signed in."));
                Finish();
            }
        }

        static string Summarize(string toolName, JToken input)
        {
            var obj = input as JObject;
            if (obj == null) return "";
            JToken file = obj["file_path"] ?? obj["path"] ?? obj["pattern"] ?? obj["command"];
            if (file != null && !toolName.StartsWith("mcp__", StringComparison.Ordinal)) return file.ToString();
            string text = obj.ToString(Formatting.None);
            return text.Length > 220 ? text.Substring(0, 220) + "..." : text;
        }

        static string ShortToolName(string name)
        {
            string prefix = "mcp__" + McpProtocol.ServerName + "__";
            return name != null && name.StartsWith(prefix, StringComparison.Ordinal) ? name.Substring(prefix.Length) : name;
        }

        static string ResultText(JToken content)
        {
            if (content == null) return "";
            if (content.Type == JTokenType.String) return content.ToString();
            var array = content as JArray;
            if (array == null) return "";
            var sb = new StringBuilder();
            foreach (JToken block in array)
            {
                if (block.Value<string>("type") == "text") sb.Append(block.Value<string>("text"));
            }
            return sb.ToString();
        }

        bool HandleEvent(JObject e)
        {
            string type = e.Value<string>("type");
            JToken parent = e["parent_tool_use_id"];
            bool top = parent == null || parent.Type == JTokenType.Null;
            switch (type)
            {
                case "system":
                {
                    string subtype = e.Value<string>("subtype");
                    if (subtype == "init")
                    {
                        string session = e.Value<string>("session_id");
                        if (!string.IsNullOrEmpty(session)) S.sessionId = session;
                        S.model = e.Value<string>("model");
                        var servers = e["mcp_servers"] as JArray;
                        if (servers != null)
                        {
                            foreach (JToken server in servers)
                            {
                                if (server.Value<string>("name") != McpProtocol.ServerName) continue;
                                string status = server.Value<string>("status");
                                if (status != "connected" && status != "pending")
                                    AddItem("error", "The agent could not connect to the Tandem editor bridge (status: " + status + "). Scene tools are unavailable in this turn.");
                            }
                        }
                        Changed();
                    }
                    else if (subtype == "api_retry")
                    {
                        AddItem("info", "Claude API is retrying (" + e.Value<string>("error") + ", attempt " + e.Value<int>("attempt") + ").");
                    }
                    return false;
                }
                case "stream_event":
                {
                    if (!top) return false;
                    var ev = e["event"] as JObject;
                    if (ev == null) return false;
                    if (ev.Value<string>("type") == "content_block_delta")
                    {
                        var delta = ev["delta"] as JObject;
                        if (delta != null && delta.Value<string>("type") == "text_delta")
                        {
                            Live += delta.Value<string>("text");
                            Version++;
                        }
                    }
                    return false;
                }
                case "assistant":
                {
                    var message = e["message"] as JObject;
                    var content = message != null ? message["content"] as JArray : null;
                    if (content == null) return false;
                    foreach (JToken block in content)
                    {
                        string blockType = block.Value<string>("type");
                        if (blockType == "text" && top)
                        {
                            string text = block.Value<string>("text");
                            if (!string.IsNullOrWhiteSpace(text)) AddItem("assistant", text.Trim());
                            Live = "";
                        }
                        else if (blockType == "tool_use")
                        {
                            string name = block.Value<string>("name");
                            TranscriptItem item = AddItem("tool", Summarize(name ?? "", block["input"]));
                            item.toolName = ShortToolName(name);
                            item.toolId = block.Value<string>("id");
                            item.status = "running";
                        }
                    }
                    return false;
                }
                case "user":
                {
                    var message = e["message"] as JObject;
                    var content = message != null ? message["content"] as JArray : null;
                    if (content == null) return false;
                    foreach (JToken block in content)
                    {
                        if (block.Value<string>("type") != "tool_result") continue;
                        string id = block.Value<string>("tool_use_id");
                        bool isError = block.Value<bool?>("is_error") ?? false;
                        for (int i = S.transcript.Count - 1; i >= 0; i--)
                        {
                            TranscriptItem item = S.transcript[i];
                            if (item.role != "tool" || item.toolId != id) continue;
                            string result = ResultText(block["content"]);
                            bool conflict = result.StartsWith("CONFLICT", StringComparison.Ordinal) || result.IndexOf("CONFLICT:", StringComparison.Ordinal) >= 0;
                            item.status = conflict ? "conflict" : (isError ? "error" : "done");
                            if (isError || conflict)
                            {
                                if (result.Length > 400) result = result.Substring(0, 400) + "...";
                                item.text = item.text + "\n" + result;
                            }
                            item.rev++;
                            Changed();
                            break;
                        }
                    }
                    return false;
                }
                case "result":
                {
                    string session = e.Value<string>("session_id");
                    if (!string.IsNullOrEmpty(session)) S.sessionId = session;
                    S.costUsd = e.Value<double?>("total_cost_usd") ?? S.costUsd;
                    bool isError = e.Value<bool?>("is_error") ?? false;
                    if (isError)
                    {
                        string text = e.Value<string>("result");
                        if (string.IsNullOrEmpty(text)) text = "The turn ended with an error (" + e.Value<string>("subtype") + ").";
                        string shown = text;
                        if (text.IndexOf("authenticat", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("/login", StringComparison.OrdinalIgnoreCase) >= 0)
                            shown += "\nClaude Code is not signed in. Run \"claude\" in a terminal, sign in with /login, then send the message again.";
                        TranscriptItem last = S.transcript.Count > 0 ? S.transcript[S.transcript.Count - 1] : null;
                        if (last != null && last.role == "assistant" && last.text.Trim() == text.Trim())
                        {
                            last.role = "error";
                            last.text = shown;
                            last.rev++;
                        }
                        else AddItem("error", shown);
                    }
                    foreach (TranscriptItem item in S.transcript)
                    {
                        if (item.status == "running")
                        {
                            item.status = "done";
                            item.rev++;
                        }
                    }
                    Changed();
                    return true;
                }
            }
            return false;
        }
    }
}
