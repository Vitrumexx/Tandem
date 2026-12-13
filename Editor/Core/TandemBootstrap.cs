using UnityEditor;

namespace Tandem
{
    [InitializeOnLoad]
    internal static class TandemBootstrap
    {
        static double lastTick;

        static TandemBootstrap()
        {
            TandemPaths.Initialize();
            TandemSettings.Reload();
            MainThread.Initialize();
            LogBuffer.Initialize();
            Ownership.Initialize();
            Trash.Initialize();
            HumanTracker.Initialize();
            ToolCatalog.RegisterAll();
            AgentManager.Initialize();

            AssemblyReloadEvents.beforeAssemblyReload -= OnBeforeReload;
            AssemblyReloadEvents.beforeAssemblyReload += OnBeforeReload;
            EditorApplication.quitting -= OnQuit;
            EditorApplication.quitting += OnQuit;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;

            if (AgentManager.AnyRunning) BridgeServer.EnsureRunning();
        }

        static void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            if (now - lastTick < 0.1) return;
            lastTick = now;
            AgentManager.Tick();
            RefreshCoordinator.Tick();
            HumanTracker.Tick();
            Journal.SaveDirty();
        }

        static void OnBeforeReload()
        {
            BridgeServer.Stop();
            AgentManager.SaveAll();
            Journal.SaveDirty();
            Ownership.Save();
            LogBuffer.Save();
        }

        static void OnQuit()
        {
            AgentManager.StopAll();
            BridgeServer.Stop();
            Trash.PurgeAll();
        }
    }
}
