using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Tandem
{
    internal static class Trash
    {
        public const string RootName = "__TandemTrash";

        public static void Initialize()
        {
            EditorApplication.playModeStateChanged -= OnPlayMode;
            EditorApplication.playModeStateChanged += OnPlayMode;
        }

        static void OnPlayMode(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingEditMode) PurgeAll();
        }

        public static bool IsTrashRoot(GameObject go)
        {
            return go != null && go.transform.parent == null && go.name == RootName;
        }

        public static bool IsTrash(GameObject go)
        {
            if (go == null) return false;
            Transform t = go.transform;
            while (t.parent != null) t = t.parent;
            return t.name == RootName;
        }

        static GameObject RootFor(Scene scene, bool create)
        {
            if (!scene.IsValid() || !scene.isLoaded) scene = SceneManager.GetActiveScene();
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name == RootName) return root;
            }
            if (!create) return null;
            var go = new GameObject(RootName);
            if (go.scene != scene) SceneManager.MoveGameObjectToScene(go, scene);
            go.hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor;
            go.SetActive(false);
            return go;
        }

        public static void Put(GameObject go)
        {
            Scene scene = go.scene;
            GameObject root = RootFor(scene, true);
            HumanTracker.MarkAgent(root);
            go.transform.SetParent(root.transform, true);
            SetFlags(go.transform, HideFlags.DontSaveInEditor);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        public static void TakeOut(GameObject go)
        {
            SetFlags(go.transform, HideFlags.None);
        }

        static void SetFlags(Transform t, HideFlags flags)
        {
            t.gameObject.hideFlags = flags;
            for (int i = 0; i < t.childCount; i++) SetFlags(t.GetChild(i), flags);
        }

        public static void Purge(GameObject go)
        {
            if (go == null || !IsTrash(go) || IsTrashRoot(go)) return;
            Object.DestroyImmediate(go);
        }

        public static void PurgeAll()
        {
            for (int s = 0; s < SceneManager.sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded) continue;
                var doomed = new List<GameObject>();
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.name == RootName) doomed.Add(root);
                }
                foreach (var root in doomed) Object.DestroyImmediate(root);
            }
        }
    }
}
