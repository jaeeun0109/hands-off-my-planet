#if UNITY_EDITOR
using System.IO;
using System.Linq;
using HandsOffMyPlanet.Gameplay;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HandsOffMyPlanet.EditorTools
{
    /// <summary>
    /// Map_Wave2~5 도안 씬의 Map/Village를 프리팹(Assets/Prefabs/WaveVillages)으로 만들고
    /// Map_Wave1의 VillageLayouts에 연결. 도안을 고쳤으면 메뉴에서 다시 실행.
    /// </summary>
    public static class WaveVillageBuilder
    {
        const string Folder = "Assets/Prefabs/WaveVillages";
        const string MainScene = "Assets/Scenes/Map_Wave1.unity";

        [MenuItem("HandsOffMyPlanet/Build Wave Villages")]
        public static void Build()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("Stop play mode first"); return; }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Directory.CreateDirectory(Folder);

            var main = EditorSceneManager.OpenScene(MainScene, OpenSceneMode.Single);
            var prefabs = new GameObject[5];
            for (int w = 2; w <= 5; w++)
            {
                var path = "Assets/Scenes/Map_Wave" + w + ".unity";
                if (!File.Exists(path)) continue;
                var s = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                var map = s.GetRootGameObjects().FirstOrDefault(g => g.name == "Map");
                var village = map ? map.transform.Find("Village") : null;
                if (village)
                {
                    var copy = Object.Instantiate(village.gameObject);
                    copy.name = "Village_Wave" + w;
                    SceneManagerMove(copy, main);
                    // pose under Map, as in the design (VillageLayouts instantiates it under Map)
                    copy.transform.localPosition = village.localPosition;
                    copy.transform.localRotation = village.localRotation;
                    copy.transform.localScale = village.localScale;
                    prefabs[w - 1] = PrefabUtility.SaveAsPrefabAsset(copy, Folder + "/Village_Wave" + w + ".prefab");
                    Object.DestroyImmediate(copy);
                }
                EditorSceneManager.CloseScene(s, true);
            }

            var systems = GameObject.Find("GameSystems");
            if (!systems) { Debug.LogError("No GameSystems in " + MainScene); return; }
            var layouts = systems.GetComponent<VillageLayouts>() ?? systems.AddComponent<VillageLayouts>();
            Undo.RecordObject(layouts, "Wave villages");
            layouts.villages = prefabs;
            var director = systems.GetComponent<WaveDirector>();
            if (director) director.layouts = layouts;
            EditorUtility.SetDirty(layouts);
            if (director) EditorUtility.SetDirty(director);
            EditorSceneManager.MarkSceneDirty(main);
            EditorSceneManager.SaveScene(main);
            Debug.Log("Wave villages built: " + string.Join(", ", prefabs.Select(p => p ? p.name : "-")));
        }

        static void SceneManagerMove(GameObject go, UnityEngine.SceneManagement.Scene s) =>
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, s);
    }
}
#endif
