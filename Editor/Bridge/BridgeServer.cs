using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace Tandem
{
    internal static class BridgeServer
    {
        const string PortKey = "Tandem.BridgePort";

        static HttpListener listener;
        static Thread thread;
        static volatile bool running;
        static volatile int port;

        public static bool Running
        {
            get { return running; }
        }

        public static int Port
        {
            get { return port; }
        }

        public static bool EnsureRunning()
        {
            if (running) return true;
            int preferred = SessionState.GetInt(PortKey, TandemSettings.Port);
            for (int i = 0; i < 20; i++)
            {
                int candidate = i == 0 ? preferred : TandemSettings.Port + i - 1;
                try
                {
                    var l = new HttpListener();
                    l.Prefixes.Add("http://127.0.0.1:" + candidate + "/");
                    l.Start();
                    listener = l;
                    port = candidate;
                    break;
                }
                catch (Exception)
                {
                    listener = null;
                }
            }
            if (listener == null)
            {
                Debug.LogError("[Tandem] Could not open a local port for the editor bridge.");
                return false;
            }
            SessionState.SetInt(PortKey, port);
            running = true;
            thread = new Thread(Loop) { IsBackground = true, Name = "Tandem Bridge" };
            thread.Start();
            return true;
        }

        public static void Stop()
        {
            running = false;
            try
            {
                if (listener != null)
                {
                    listener.Stop();
                    listener.Close();
                }
            }
            catch (Exception)
            {
            }
            listener = null;
        }

        static void Loop()
        {
            HttpListener local = listener;
            while (running && local != null)
            {
                HttpListenerContext context;
                try { context = local.GetContext(); }
                catch (Exception) { break; }
                ThreadPool.QueueUserWorkItem(state => Handle((HttpListenerContext)state), context);
            }
        }

        static void Handle(HttpListenerContext context)
        {
            try
            {
                Route(context);
            }
            catch (Exception e)
            {
                try { Respond(context, 500, new JObject { ["error"] = e.Message }.ToString()); }
                catch (Exception) { }
            }
        }

        static void Route(HttpListenerContext context)
        {
            HttpListenerRequest request = context.Request;
            string path = request.Url.AbsolutePath.TrimEnd('/');

            if (path == "/health")
            {
                Respond(context, 200, "{\"ok\":true}");
                return;
            }

            string origin = request.Headers["Origin"];
            if (!string.IsNullOrEmpty(origin) && !origin.StartsWith("http://127.0.0.1", StringComparison.OrdinalIgnoreCase) && !origin.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase))
            {
                Respond(context, 403, "{\"error\":\"forbidden origin\"}");
                return;
            }

            string agent = Authorize(request);
            if (agent == null)
            {
                Respond(context, 401, "{\"error\":\"unauthorized\"}");
                return;
            }

            if (path == "/mcp")
            {
                if (request.HttpMethod != "POST")
                {
                    context.Response.AddHeader("Allow", "POST");
                    Respond(context, 405, "{\"error\":\"method not allowed\"}");
                    return;
                }
                string reply = McpProtocol.Handle(agent, ReadBody(request));
                if (reply == null) Respond(context, 202, null);
                else Respond(context, 200, reply);
                return;
            }

            if (path == "/hooks/pre" || path == "/hooks/post")
            {
                JObject body;
                try { body = JObject.Parse(ReadBody(request)); }
                catch (Exception) { body = new JObject(); }
                JObject result = path == "/hooks/pre" ? FileGuard.Pre(agent, body) : FileGuard.Post(agent, body);
                Respond(context, 200, result.ToString(Newtonsoft.Json.Formatting.None));
                return;
            }

            Respond(context, 404, "{\"error\":\"not found\"}");
        }

        static string Authorize(HttpListenerRequest request)
        {
            string header = request.Headers["Authorization"];
            if (string.IsNullOrEmpty(header) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
            return AgentManager.AgentByToken(header.Substring(7).Trim());
        }

        static string ReadBody(HttpListenerRequest request)
        {
            using (var reader = new StreamReader(request.InputStream, Encoding.UTF8))
            {
                return reader.ReadToEnd();
            }
        }

        static void Respond(HttpListenerContext context, int status, string json)
        {
            HttpListenerResponse response = context.Response;
            response.StatusCode = status;
            if (json == null)
            {
                response.ContentLength64 = 0;
                response.Close();
                return;
            }
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            response.ContentType = "application/json";
            response.ContentLength64 = bytes.Length;
            response.OutputStream.Write(bytes, 0, bytes.Length);
            response.OutputStream.Close();
            response.Close();
        }
    }
}
