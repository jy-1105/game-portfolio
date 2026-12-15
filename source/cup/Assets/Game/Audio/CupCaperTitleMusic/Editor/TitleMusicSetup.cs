#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CupCaper.TitleMusic.Editor
{
    /// <summary>開いているタイトルシーンに BGM だけを追加する。</summary>
    public static class TitleMusicSetup
    {
        private const string ClipPath = "Assets/Game/Audio/CupCaperTitleMusic/Audio/CupCaper_Title_Loop.wav";
        private const string ControllerTypeName = "CupCaper.TitleUI.TitleScreenController";
        private const string ChildName = "Title BGM";

        [MenuItem("Tools/Cup Game/Setup/Add Title BGM")]
        public static void AddTitleBgm()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                ShowMessage("Play モードを終了し、Title シーンを開いてから実行してください。");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded || EditorSceneManager.IsPreviewScene(scene))
            {
                ShowMessage("通常の Title シーンを開いてから実行してください。プレビュー内では実行できません。");
                return;
            }

            // タイトル UI にコンパイル時に依存しないよう、アクティブなシーンだけを調べる。
            MonoBehaviour titleController = null;
            int controllerCount = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (behaviour != null && behaviour.GetType().FullName == ControllerTypeName)
                    {
                        titleController = behaviour;
                        controllerCount++;
                    }
                }
            }

            if (controllerCount != 1)
            {
                ShowMessage(controllerCount == 0
                    ? "このシーンに TitleScreenController がありません。既存の Title シーンを開き、アクティブにしてから実行してください。ゲームシーンには追加しません。"
                    : "TitleScreenController が複数あります。重複したタイトル UI を確認し、1 個にしてから実行してください。");
                return;
            }

            if (!titleController.isActiveAndEnabled)
            {
                ShowMessage("TitleScreenController または親オブジェクトが無効です。既存のタイトル UI を有効にしてから実行してください。");
                return;
            }

            Transform titleRoot = titleController.transform;
            Transform target = null;
            int matchingChildren = 0;
            for (int i = 0; i < titleRoot.childCount; i++)
            {
                Transform child = titleRoot.GetChild(i);
                if (child.name == ChildName)
                {
                    target = child;
                    matchingChildren++;
                }
            }

            if (matchingChildren > 1)
            {
                ShowMessage("Title BGM が複数あります。重複を確認してから実行してください。");
                return;
            }

            AudioSource source = null;
            if (target != null)
            {
                AudioSource[] existingSources = target.GetComponents<AudioSource>();
                if (existingSources.Length > 1)
                {
                    ShowMessage("既存の Title BGM に複数の AudioSource があります。変更せずに終了しました。");
                    return;
                }

                if (existingSources.Length == 1)
                    source = existingSources[0];

                // 別の音源が割り当て済みなら上書きしない。
                if (source != null && source.clip != null && AssetDatabase.GetAssetPath(source.clip) != ClipPath)
                {
                    ShowMessage("既存の Title BGM に別の音源があります。上書きしていません。手動で既存の設定を確認してください。");
                    return;
                }
            }

            // 名前を変えた既存の音源があっても、二重に鳴らさない。
            foreach (AudioSource existing in titleRoot.GetComponentsInChildren<AudioSource>(true))
            {
                if (existing != source && existing.clip != null && AssetDatabase.GetAssetPath(existing.clip) == ClipPath)
                {
                    Selection.activeGameObject = existing.gameObject;
                    EditorGUIUtility.PingObject(existing.gameObject);
                    ShowMessage("このタイトル UI には同じ BGM が既にあります。既存の AudioSource を選択しました。追加していません。");
                    return;
                }
            }

            AudioClip clip = PrepareClip();
            if (clip == null)
                return;

            Undo.IncrementCurrentGroup();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add Cup Caper Title BGM");

            if (target == null)
            {
                GameObject musicObject = new GameObject(ChildName);
                Undo.RegisterCreatedObjectUndo(musicObject, "Create Title BGM");
                // シーンが複数開いていても、確認したタイトルの子にする。
                Undo.SetTransformParent(musicObject.transform, titleRoot, "Parent Title BGM");
                musicObject.transform.localPosition = Vector3.zero;
                musicObject.transform.localRotation = Quaternion.identity;
                musicObject.transform.localScale = Vector3.one;
                target = musicObject.transform;
            }

            if (source == null)
                source = Undo.AddComponent<AudioSource>(target.gameObject);

            Undo.RecordObject(target.gameObject, "Enable Title BGM");
            target.gameObject.SetActive(true);
            Undo.RecordObject(source, "Configure Title BGM");
            source.enabled = true;
            source.clip = clip;
            source.playOnAwake = true;
            source.loop = true;
            source.spatialBlend = 0f;
            source.volume = 0.55f;
            source.pitch = 1f;
            source.dopplerLevel = 0f;
            source.mute = false;
            source.ignoreListenerVolume = false;
            source.ignoreListenerPause = false;

            // 全体の音量とシーン遷移は TitleScreenController に任せる。
            // DontDestroyOnLoad は使わないので、シーンが閉じると BGM も止まる。
            EditorUtility.SetDirty(source);
            EditorUtility.SetDirty(target.gameObject);
            PrefabUtility.RecordPrefabInstancePropertyModifications(source);
            PrefabUtility.RecordPrefabInstancePropertyModifications(target.gameObject);
            EditorSceneManager.MarkSceneDirty(scene);
            Undo.CollapseUndoOperations(undoGroup);

            Selection.activeGameObject = target.gameObject;
            EditorGUIUtility.PingObject(target.gameObject);
            Debug.Log("Cup Caper: Title BGM を設定しました。Title シーンを保存してください。シーンの作成・切り替え・自動保存・Build Settings の変更は行っていません。", source);
        }

        private static AudioClip PrepareClip()
        {
            AudioImporter importer = AssetImporter.GetAtPath(ClipPath) as AudioImporter;
            if (importer == null)
            {
                ShowMessage("BGM の WAV が見つかりません。Assets/Game/Audio/CupCaperTitleMusic をコピーした後、インポートの完了を待ってください。\n" + ClipPath);
                return null;
            }

            // このパッケージの WAV だけを設定し、他の音源には触れない。
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            bool changed = importer.forceToMono || !settings.preloadAudioData ||
                settings.loadType != AudioClipLoadType.DecompressOnLoad ||
                settings.compressionFormat != AudioCompressionFormat.PCM ||
                settings.sampleRateSetting != AudioSampleRateSetting.PreserveSampleRate;

            if (changed)
            {
                settings.loadType = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.PCM;
                settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
                settings.preloadAudioData = true;
                importer.forceToMono = false;
                importer.defaultSampleSettings = settings;
                importer.SaveAndReimport();
            }

            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(ClipPath);
            if (clip == null)
                ShowMessage("WAV を AudioClip として読み込めません。Console と音源の Import Settings を確認してください。");
            return clip;
        }

        private static void ShowMessage(string message)
        {
            EditorUtility.DisplayDialog("Cup Caper — Title BGM", message, "OK");
        }
    }
}
#endif
