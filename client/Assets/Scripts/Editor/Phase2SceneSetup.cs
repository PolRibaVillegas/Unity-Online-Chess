using System.Collections.Generic;
using System.IO;
using ChessClient.App;
using ChessClient.Screens;
using ChessClient.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace ChessClient.EditorTools
{
    /// <summary>Creates the game's scenes and registers them in the build settings.</summary>
    public static class Phase2SceneSetup
    {
        private const string Folder = "Assets/Scenes";

        [MenuItem("Chess/Create Phase 2 Scenes")]
        private static void CreateScenes()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            Directory.CreateDirectory(Folder);

            var buildScenes = new List<EditorBuildSettingsScene>
            {
                // The first scene in this list is the one a build starts with.
                CreateScene<BootScreen>(SceneNames.Boot, false),
                CreateScene<LoginScreen>(SceneNames.Login, false),
                CreateScene<MainScreen>(SceneNames.Main, false),
                CreateScene<GameScreen>(SceneNames.Game, true)
            };

            EditorBuildSettings.scenes = buildScenes.ToArray();
            AssetDatabase.SaveAssets();
            EditorSceneManager.OpenScene(PathOf(SceneNames.Boot));
            Debug.Log("Phase 2 scenes are ready.");
        }

        private static string PathOf(string sceneName) => Folder + "/" + sceneName + ".unity";

        // Existing scenes are kept as they are, so running the menu again loses no work.
        private static EditorBuildSettingsScene CreateScene<TScreen>(string sceneName, bool needsLight)
            where TScreen : MonoBehaviour
        {
            string path = PathOf(sceneName);
            if (!File.Exists(path))
            {
                Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                CreateCamera();
                if (needsLight) CreateGlobalLight();
                new GameObject(typeof(TScreen).Name).AddComponent<TScreen>();

                EditorSceneManager.SaveScene(scene, path);
            }

            return new EditorBuildSettingsScene(path, true);
        }

        private static void CreateCamera()
        {
            var host = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
            host.tag = "MainCamera";
            host.transform.position = new Vector3(0f, 0f, -10f);

            var camera = host.GetComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Theme.Background;
        }

        // The URP 2D renderer lights sprites, so the board gets a plain global light.
        private static void CreateGlobalLight()
        {
            var light = new GameObject("Global Light 2D").AddComponent<Light2D>();
            light.lightType = Light2D.LightType.Global;
        }
    }
}
