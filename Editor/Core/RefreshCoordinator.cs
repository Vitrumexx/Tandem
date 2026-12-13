using UnityEditor;

namespace Tandem
{
    internal static class RefreshCoordinator
    {
        static double due;

        public static bool Pending
        {
            get { return due > 0; }
        }

        public static void Request()
        {
            due = EditorApplication.timeSinceStartup + 0.75;
        }

        public static void Tick()
        {
            if (due <= 0) return;
            if (EditorApplication.timeSinceStartup < due) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            due = 0;
            AssetDatabase.Refresh();
        }
    }
}
