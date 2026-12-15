using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace CupCaper.GameplaySFX.Editor
{
    public static class GameplaySfxSetup
    {
        private const string Root = "Assets/Game/Audio/CupCaperGameplaySFX";
        private const string Menu = "Tools/Cup Game/Setup/Create Gameplay SFX Players";

        [MenuItem(Menu, false, 120)]
        public static void CreatePlayers()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (!AssetDatabase.IsValidFolder(Root + "/Audio"))
            {
                Debug.LogError("Cup Caper: copy the complete Assets/Game/Audio/CupCaperGameplaySFX folder into this project first.");
                return;
            }
            GameObject root = null;
            try
            {
                ImportOwnClips();
                root = new GameObject("CupCaper Gameplay SFX (connect to your player)");
                var waterObject = new GameObject("Cup water SFX - 2D");
                waterObject.transform.SetParent(root.transform, false);
                var water = waterObject.AddComponent<CupWaterSfxPlayer>();
                var footstepObject = new GameObject("Footstep SFX - move under feet");
                footstepObject.transform.SetParent(root.transform, false);
                var feet = footstepObject.AddComponent<FootstepSfxPlayer>();
                int missing = 0;
                water.lightSloshClips = Bank("Water/Slosh_Light_", 3, ref missing);
                water.heavySloshClips = Bank("Water/Slosh_Heavy_", 3, ref missing);
                water.smallSpillClips = Bank("Water/Spill_Small_", 3, ref missing);
                water.largeSpillClips = Bank("Water/Spill_Large_", 3, ref missing);
                water.spillEndClips = Bank("Water/Spill_End_", 2, ref missing);
                water.cupTouchClips = Bank("Water/Cup_Touch_", 2, ref missing);
                water.spillLoopClip = Clip("Water/Spill_Loop.wav", ref missing);
                water.refillLoopClip = Clip("Water/Refill_Loop.wav", ref missing);
                feet.woodClips = Bank("Footsteps/Run_Wood_", 6, ref missing);
                feet.tileClips = Bank("Footsteps/Run_Tile_", 4, ref missing);
                feet.carpetClips = Bank("Footsteps/Run_Carpet_", 4, ref missing);
                feet.volume = .65f;
                feet.spatialBlend = 1f;
                feet.minDistance = 1f;
                feet.maxDistance = 12f;
                Undo.RegisterCreatedObjectUndo(root, "Create Cup Caper gameplay SFX players");
                EditorSceneManager.MarkSceneDirty(root.scene);
                Selection.activeGameObject = root;
                if (missing > 0)
                    Debug.LogWarning("Cup Caper: " + missing + " expected WAV files are missing. Available clips " +
                        "were assigned; check the folder contents and Inspector arrays.", root);
                Debug.Log("Cup Caper: gameplay SFX players created. Connect their methods to real cup/water and " +
                    "foot-contact events. Move the footstep object under the relevant character's feet, or set " +
                    "Spatial Blend to 0 for first-person 2D playback. No automatic playback or scene save.", root);
            }
            catch (Exception exception)
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                Debug.LogException(exception);
            }
        }

        [MenuItem(Menu, true)]
        private static bool CanCreate() { return !EditorApplication.isPlayingOrWillChangePlaymode; }

        private static AudioClip[] Bank(string prefix, int count, ref int missing)
        {
            var clips = new AudioClip[count];
            for (int i = 0; i < count; i++) clips[i] = Clip(prefix + (i + 1).ToString("00") + ".wav", ref missing);
            return clips;
        }

        private static AudioClip Clip(string path, ref int missing)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(Root + "/Audio/" + path);
            if (clip == null) missing++;
            return clip;
        }

        private static void ImportOwnClips()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:AudioClip", new[] { Root + "/Audio" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) continue;
                var importer = AssetImporter.GetAtPath(path) as AudioImporter;
                if (importer == null) continue;
                var settings = importer.defaultSampleSettings;
                settings.loadType = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.PCM;
                settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
                settings.preloadAudioData = true;
                importer.defaultSampleSettings = settings;
                importer.loadInBackground = false;
                importer.forceToMono = false;  // 元の WAV はすでにモノラル
                importer.SaveAndReimport();
            }
        }
    }
}
