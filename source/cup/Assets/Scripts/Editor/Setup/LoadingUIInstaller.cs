using System.Linq;
using CupCaper.LoadingUI;
using CupCaper.LoadingUI.Editor;
using CupCaper.MenuUI;
using CupCaper.TitleUI;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// 結果画面のフォントとマテリアルを使ってロード画面を生成し、タイトルのシーン遷移に設定する。
public static class LoadingUIInstaller
{
    const string ResultPrefabPath = "Assets/Game/UI/CupCaperResultUI_White/Prefabs/CupCaperAnimatedResults.prefab";
    const string FontSourceObject = "Skip label";
    const string TitleScenePath = "Assets/Scenes/Title.unity";

    [MenuItem("Tools/Cup Game/Setup/Install Loading UI (Title)")]
    public static void Install()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("LoadingUIInstaller: leave Play Mode first.");
            return;
        }

        GameObject resultPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ResultPrefabPath);
        TMP_Text fontSource = resultPrefab == null ? null : resultPrefab.GetComponentsInChildren<TMP_Text>(true)
            .FirstOrDefault(t => t.gameObject.name == FontSourceObject);
        if (fontSource == null || fontSource.font == null)
        {
            Debug.LogError("LoadingUIInstaller: result screen text '" + FontSourceObject + "' not found in " + ResultPrefabPath);
            return;
        }

        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        GameObject prefab = CupLoadingUIBuilder.BuildPrefab(fontSource, false);
        CupLoadingOverlay overlay = prefab != null ? prefab.GetComponent<CupLoadingOverlay>() : null;
        if (overlay == null)
        {
            Debug.LogError("LoadingUIInstaller: the builder did not produce a CupLoadingOverlay prefab.");
            return;
        }

        Scene scene = EditorSceneManager.OpenScene(TitleScenePath, OpenSceneMode.Single);
        TitleScreenController title = Object.FindObjectOfType<TitleScreenController>(true);
        if (title == null)
        {
            Debug.LogError("LoadingUIInstaller: TitleScreenController not found in " + TitleScenePath);
            return;
        }

        Undo.RecordObject(title, "Wire loading UI");
        title.loadingOverlayPrefab = overlay;
        if (title.menu == null) title.menu = Object.FindObjectOfType<CupMenuController>(true);
        EditorUtility.SetDirty(title);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        Debug.Log("LoadingUIInstaller: " + CupLoadingUIBuilder.PrefabPath + " built with " + fontSource.font.name +
                  " and wired to TitleScreenController (menu: " + (title.menu != null ? title.menu.name : "none") + ").", title);
    }
}
