using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEditor;

namespace Tandem
{
    internal static class Actors
    {
        public const string Human = "human";
    }

    internal sealed class ClaimInfo
    {
        public bool isFile;
        public int objectId;
        public string path;
        public string owner;
        public string label;
        public string reason;
        public double remaining;
    }

    internal sealed class ConflictException : Exception
    {
        public ConflictException(string message) : base(message)
        {
        }
    }

    internal static class Ownership
    {
        sealed class Claim
        {
            public string owner;
            public string label;
            public double time;
            public double expires;
        }

        sealed class Persisted
        {
            public Dictionary<int, Claim> objects;
            public Dictionary<string, Claim> files;
            public Dictionary<int, double> humanObjectTouch;
            public Dictionary<string, string> agentHashes;
        }

        const string StateKey = "Tandem.Ownership";

        static readonly object Gate = new object();
        static Dictionary<int, Claim> objects = new Dictionary<int, Claim>();
        static Dictionary<string, Claim> files = new Dictionary<string, Claim>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<int, double> humanObjectTouch = new Dictionary<int, double>();
        static Dictionary<string, string> agentHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<int, string> selection = new Dictionary<int, string>();
        static int version;

        public static Func<string, bool> IsActorBusy = id => false;
        public static Func<string, string> NameOf = id => id;

        public static int Version
        {
            get { return version; }
        }

        public static void Initialize()
        {
            string saved = SessionState.GetString(StateKey, "");
            if (string.IsNullOrEmpty(saved)) return;
            try
            {
                var p = JsonConvert.DeserializeObject<Persisted>(saved);
                if (p == null) return;
                lock (Gate)
                {
                    if (p.objects != null) objects = p.objects;
                    if (p.files != null) files = new Dictionary<string, Claim>(p.files, StringComparer.OrdinalIgnoreCase);
                    if (p.humanObjectTouch != null) humanObjectTouch = p.humanObjectTouch;
                    if (p.agentHashes != null) agentHashes = new Dictionary<string, string>(p.agentHashes, StringComparer.OrdinalIgnoreCase);
                }
            }
            catch (Exception)
            {
            }
        }

        public static void Save()
        {
            lock (Gate)
            {
                var p = new Persisted { objects = objects, files = files, humanObjectTouch = humanObjectTouch, agentHashes = agentHashes };
                SessionState.SetString(StateKey, JsonConvert.SerializeObject(p));
            }
        }

        static bool Live(Claim c)
        {
            if (c.owner == Actors.Human) return c.expires > Clock.Now;
            return IsActorBusy(c.owner);
        }

        static string Describe(Claim c)
        {
            int ago = (int)Math.Max(0, Clock.Now - c.time);
            if (c.owner == Actors.Human) return "edited by the user " + ago + "s ago";
            return "being worked on by agent \"" + NameOf(c.owner) + "\"";
        }

        public static void SetSelection(Dictionary<int, string> selected)
        {
            lock (Gate)
            {
                selection = selected;
                version++;
            }
        }

        public static string OwnerOfObject(int id, string asking, out string reason)
        {
            lock (Gate)
            {
                if (asking != Actors.Human && TandemSettings.SelectionClaims && selection.ContainsKey(id))
                {
                    reason = "currently selected by the user";
                    return Actors.Human;
                }
                Claim c;
                if (objects.TryGetValue(id, out c) && c.owner != asking && Live(c))
                {
                    reason = Describe(c);
                    return c.owner;
                }
            }
            reason = null;
            return null;
        }

        public static void TouchObject(string owner, int id, string label)
        {
            double now = Clock.Now;
            lock (Gate)
            {
                objects[id] = new Claim { owner = owner, label = label, time = now, expires = now + TandemSettings.HumanClaimSeconds };
                if (owner == Actors.Human) humanObjectTouch[id] = now;
                version++;
            }
        }

        public static double LastHumanTouch(int id)
        {
            lock (Gate)
            {
                double t;
                return humanObjectTouch.TryGetValue(id, out t) ? t : 0;
            }
        }

        public static string OwnerOfFile(string path, string asking, out string reason)
        {
            lock (Gate)
            {
                Claim c;
                if (files.TryGetValue(path, out c) && c.owner != asking && Live(c))
                {
                    reason = Describe(c);
                    return c.owner;
                }
            }
            reason = null;
            return null;
        }

        public static void TouchFile(string owner, string path, double time)
        {
            lock (Gate)
            {
                files[path] = new Claim { owner = owner, label = path, time = time, expires = time + TandemSettings.HumanClaimSeconds };
                version++;
            }
        }

        public static void RememberAgentHash(string path, string hash)
        {
            lock (Gate) agentHashes[path] = hash;
        }

        public static bool IsAgentHash(string path, string hash)
        {
            lock (Gate)
            {
                string known;
                return agentHashes.TryGetValue(path, out known) && known == hash;
            }
        }

        public static void ReleaseObject(int id)
        {
            lock (Gate)
            {
                objects.Remove(id);
                version++;
            }
        }

        public static void ReleaseFile(string path)
        {
            lock (Gate)
            {
                files.Remove(path);
                version++;
            }
        }

        public static void ReleaseOwner(string owner)
        {
            lock (Gate)
            {
                var objectKeys = new List<int>();
                foreach (var kv in objects) if (kv.Value.owner == owner) objectKeys.Add(kv.Key);
                foreach (int k in objectKeys) objects.Remove(k);
                var fileKeys = new List<string>();
                foreach (var kv in files) if (kv.Value.owner == owner) fileKeys.Add(kv.Key);
                foreach (string k in fileKeys) files.Remove(k);
                version++;
            }
        }

        public static void Prune()
        {
            lock (Gate)
            {
                var deadObjects = new List<int>();
                foreach (var kv in objects) if (!Live(kv.Value)) deadObjects.Add(kv.Key);
                foreach (int k in deadObjects) objects.Remove(k);
                var deadFiles = new List<string>();
                foreach (var kv in files) if (!Live(kv.Value)) deadFiles.Add(kv.Key);
                foreach (string k in deadFiles) files.Remove(k);
                if (deadObjects.Count > 0 || deadFiles.Count > 0) version++;
            }
        }

        public static List<ClaimInfo> Snapshot()
        {
            var list = new List<ClaimInfo>();
            double now = Clock.Now;
            lock (Gate)
            {
                if (TandemSettings.SelectionClaims)
                {
                    foreach (var kv in selection)
                        list.Add(new ClaimInfo { objectId = kv.Key, owner = Actors.Human, label = kv.Value, reason = "selected", remaining = -1 });
                }
                foreach (var kv in objects)
                {
                    if (!Live(kv.Value)) continue;
                    if (kv.Value.owner == Actors.Human && selection.ContainsKey(kv.Key)) continue;
                    list.Add(new ClaimInfo
                    {
                        objectId = kv.Key,
                        owner = kv.Value.owner,
                        label = kv.Value.label,
                        reason = kv.Value.owner == Actors.Human ? "edited" : "agent working",
                        remaining = kv.Value.owner == Actors.Human ? kv.Value.expires - now : -1
                    });
                }
                foreach (var kv in files)
                {
                    if (!Live(kv.Value)) continue;
                    list.Add(new ClaimInfo
                    {
                        isFile = true,
                        path = kv.Key,
                        owner = kv.Value.owner,
                        label = kv.Key,
                        reason = kv.Value.owner == Actors.Human ? "edited" : "agent working",
                        remaining = kv.Value.owner == Actors.Human ? kv.Value.expires - now : -1
                    });
                }
            }
            return list;
        }
    }
}
