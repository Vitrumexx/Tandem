using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace Tandem
{
    internal static class AgentManager
    {
        static readonly List<Agent> Agents = new List<Agent>();
        static readonly ConcurrentDictionary<string, string> TokenToId = new ConcurrentDictionary<string, string>();
        static readonly ConcurrentDictionary<string, string> Names = new ConcurrentDictionary<string, string>();
        static readonly ConcurrentDictionary<string, bool> Busy = new ConcurrentDictionary<string, bool>();
        static readonly ConcurrentDictionary<string, int> Turns = new ConcurrentDictionary<string, int>();
        static int version;

        public static IReadOnlyList<Agent> All
        {
            get { return Agents; }
        }

        public static int Version
        {
            get { return version; }
        }

        public static bool AnyRunning
        {
            get
            {
                foreach (Agent a in Agents) if (a.S.running) return true;
                return false;
            }
        }

        static string IndexPath
        {
            get { return TandemPaths.DataRoot + "/agents.json"; }
        }

        public static void Initialize()
        {
            Ownership.IsActorBusy = IsBusy;
            Ownership.NameOf = NameOf;
            Journal.TurnOf = TurnOf;
            Agents.Clear();
            List<string> ids = null;
            if (File.Exists(IndexPath))
            {
                try { ids = JsonConvert.DeserializeObject<List<string>>(File.ReadAllText(IndexPath)); }
                catch (Exception) { ids = null; }
            }
            if (ids == null) return;
            foreach (string id in ids)
            {
                string file = TandemPaths.AgentDir(id) + "/state.json";
                if (!File.Exists(file)) continue;
                try
                {
                    var state = JsonConvert.DeserializeObject<AgentState>(File.ReadAllText(file));
                    if (state == null || string.IsNullOrEmpty(state.id)) continue;
                    if (state.queue == null) state.queue = new List<string>();
                    if (state.transcript == null) state.transcript = new List<TranscriptItem>();
                    Track(new Agent(state));
                    Journal.Load(state.id);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[Tandem] Could not load agent " + id + ": " + e.Message);
                }
            }
        }

        static void Track(Agent agent)
        {
            Agents.Add(agent);
            TokenToId[agent.S.token] = agent.S.id;
            Names[agent.S.id] = agent.S.name;
            Busy[agent.S.id] = agent.S.running;
            Turns[agent.S.id] = agent.S.turn;
            version++;
        }

        static void SaveIndex()
        {
            var ids = new List<string>();
            foreach (Agent a in Agents) ids.Add(a.S.id);
            try { File.WriteAllText(IndexPath, JsonConvert.SerializeObject(ids)); }
            catch (Exception) { }
        }

        public static Agent Create(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) name = "Agent " + (Agents.Count + 1);
            var state = new AgentState
            {
                id = Guid.NewGuid().ToString("N").Substring(0, 8),
                name = name.Trim(),
                token = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")
            };
            var agent = new Agent(state);
            Track(agent);
            Journal.Load(state.id);
            agent.Save();
            SaveIndex();
            return agent;
        }

        public static void Rename(Agent agent, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            agent.S.name = name.Trim();
            Names[agent.S.id] = agent.S.name;
            agent.Save();
            version++;
        }

        public static void Remove(Agent agent)
        {
            agent.Stop();
            Agents.Remove(agent);
            string removed;
            bool wasBusy;
            int turn;
            TokenToId.TryRemove(agent.S.token, out removed);
            Names.TryRemove(agent.S.id, out removed);
            Busy.TryRemove(agent.S.id, out wasBusy);
            Turns.TryRemove(agent.S.id, out turn);
            Ownership.ReleaseOwner(agent.S.id);
            Journal.Accept(agent.S.id);
            Journal.Forget(agent.S.id);
            try { Directory.Delete(TandemPaths.AgentDir(agent.S.id), true); }
            catch (Exception) { }
            SaveIndex();
            version++;
        }

        public static Agent Get(string id)
        {
            foreach (Agent a in Agents) if (a.S.id == id) return a;
            return null;
        }

        public static string AgentByToken(string token)
        {
            string id;
            return token != null && TokenToId.TryGetValue(token, out id) ? id : null;
        }

        public static string NameOf(string id)
        {
            if (id == Actors.Human) return "user";
            string name;
            return id != null && Names.TryGetValue(id, out name) ? name : id;
        }

        public static bool IsBusy(string id)
        {
            bool busy;
            return id != null && Busy.TryGetValue(id, out busy) && busy;
        }

        public static void SetBusy(string id, bool busy)
        {
            Busy[id] = busy;
            version++;
        }

        public static int TurnOf(string id)
        {
            int turn;
            return id != null && Turns.TryGetValue(id, out turn) ? turn : 0;
        }

        public static void SetTurn(string id, int turn)
        {
            Turns[id] = turn;
        }

        public static List<string> Describe(string excludeId)
        {
            var lines = new List<string>();
            foreach (Agent a in Agents)
            {
                if (a.S.id == excludeId) continue;
                if (a.S.running) lines.Add("\"" + a.S.name + "\" is working on: " + (a.S.lastPrompt ?? "").Replace('\n', ' '));
                else lines.Add("\"" + a.S.name + "\" is idle");
            }
            return lines;
        }

        public static void Tick()
        {
            for (int i = 0; i < Agents.Count; i++) Agents[i].Tick();
        }

        public static void SaveAll()
        {
            foreach (Agent a in Agents) a.Save();
        }

        public static void StopAll()
        {
            foreach (Agent a in Agents) a.Stop();
        }
    }
}
