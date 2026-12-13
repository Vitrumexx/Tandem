using UnityEditor;

namespace Tandem
{
    internal static class TandemSettings
    {
        const string Prefix = "Tandem.";

        static volatile string claudePath = "";
        static volatile string model = "";
        static volatile int port = 47810;
        static volatile int humanClaimSeconds = 180;
        static volatile bool allowFileEdits = true;
        static volatile bool allowShell;
        static volatile bool allowSceneSave;
        static volatile bool selectionClaims = true;

        public static void Reload()
        {
            claudePath = EditorPrefs.GetString(Prefix + "ClaudePath", "");
            model = EditorPrefs.GetString(Prefix + "Model", "");
            port = EditorPrefs.GetInt(Prefix + "Port", 47810);
            humanClaimSeconds = EditorPrefs.GetInt(Prefix + "HumanClaimSeconds", 180);
            allowFileEdits = EditorPrefs.GetBool(Prefix + "AllowFileEdits", true);
            allowShell = EditorPrefs.GetBool(Prefix + "AllowShell", false);
            allowSceneSave = EditorPrefs.GetBool(Prefix + "AllowSceneSave", false);
            selectionClaims = EditorPrefs.GetBool(Prefix + "SelectionClaims", true);
        }

        public static string ClaudePath
        {
            get { return claudePath; }
            set { claudePath = value ?? ""; EditorPrefs.SetString(Prefix + "ClaudePath", claudePath); }
        }

        public static string Model
        {
            get { return model; }
            set { model = value ?? ""; EditorPrefs.SetString(Prefix + "Model", model); }
        }

        public static int Port
        {
            get { return port; }
            set { port = value < 1024 ? 47810 : value; EditorPrefs.SetInt(Prefix + "Port", port); }
        }

        public static int HumanClaimSeconds
        {
            get { return humanClaimSeconds; }
            set { humanClaimSeconds = value < 5 ? 5 : value; EditorPrefs.SetInt(Prefix + "HumanClaimSeconds", humanClaimSeconds); }
        }

        public static bool AllowFileEdits
        {
            get { return allowFileEdits; }
            set { allowFileEdits = value; EditorPrefs.SetBool(Prefix + "AllowFileEdits", value); }
        }

        public static bool AllowShell
        {
            get { return allowShell; }
            set { allowShell = value; EditorPrefs.SetBool(Prefix + "AllowShell", value); }
        }

        public static bool AllowSceneSave
        {
            get { return allowSceneSave; }
            set { allowSceneSave = value; EditorPrefs.SetBool(Prefix + "AllowSceneSave", value); }
        }

        public static bool SelectionClaims
        {
            get { return selectionClaims; }
            set { selectionClaims = value; EditorPrefs.SetBool(Prefix + "SelectionClaims", value); }
        }
    }
}
