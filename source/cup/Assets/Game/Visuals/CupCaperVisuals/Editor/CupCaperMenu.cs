#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace CupCaperVisuals.Editor
{
    public static class CupCaperMenu
    {
        [MenuItem("Tools/Cup Game/Setup/Cup Visuals/1 - Install In Open Scene")]
        public static void Install()
        {
            if (EditorApplication.isPlaying) { Debug.LogError("Stop Play mode before installing."); return; }
            if (GraphicsSettings.currentRenderPipeline != null)
            {
                Debug.LogError("This Cup Caper package is for Built-in. The active render pipeline is an SRP; use a matching package."); return;
            }
            CupCaperAssets.Check();
            var scene = SceneManager.GetActiveScene();
            var existing = UnityEngine.Object.FindObjectsOfType<CupCaperInstaller>(true).FirstOrDefault(x => x.gameObject.scene == scene);
            if (existing != null) { Selection.activeGameObject = existing.gameObject; Debug.Log("Cup Caper is already installed in this scene."); return; }
            var go = new GameObject("Cup Caper Visuals");
            Undo.RegisterCreatedObjectUndo(go, "Install Cup Caper Visuals");
            var installer = Undo.AddComponent<CupCaperInstaller>(go);
            var candidates = UnityEngine.Object.FindObjectsOfType<CupController>(true).Where(x => x.gameObject.scene == scene).ToArray();
            if (candidates.Length == 1) installer.target = candidates[0];
            Selection.activeGameObject = go; EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("Cup Caper Built-in installed. Save the scene (Ctrl+S), then Play. Runtime bootstrap and prebuilt scenes are supported.");
        }

        [MenuItem("Tools/Cup Game/Setup/Cup Visuals/2 - Validate Resources And Shaders")]
        public static void Validate()
        {
            try
            {
                CupCaperAssets.Check(); int errors = 0;
                foreach (string name in new[] { "Hand", "Nails", "Sleeve", "Glass" })
                {
                    Mesh m = CupCaperAssets.LoadMesh(name);
                    if (m.vertexCount < 3 || m.bounds.size.sqrMagnitude < .00001f) throw new InvalidDataException(name);
                    Debug.Log(name + ": " + m.vertexCount + " vertices, " + m.triangles.Length / 3 + " triangles");
                    UnityEngine.Object.DestroyImmediate(m);
                }
                foreach (string name in new[] { "Skin", "Optics", "Droplet", "Spill", "Water" })
                {
                    Shader shader = Resources.Load<Shader>("CupCaper/" + name);
                    foreach (var msg in ShaderUtil.GetShaderMessages(shader))
                    {
                        if (msg.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                        { errors++; Debug.LogError(name + ": " + msg.message + " (line " + msg.line + ")", shader); }
                        else Debug.LogWarning(name + ": " + msg.message, shader);
                    }
                }
                if (errors == 0) Debug.Log("Cup Caper resources read successfully; no currently reported shader errors. Play and a standalone build still need testing.");
            }
            catch (Exception e) { Debug.LogException(e); }
        }

        [MenuItem("Tools/Cup Game/Setup/Cup Visuals/3 - Remove From Open Scene")]
        public static void Remove()
        {
            if (EditorApplication.isPlaying) { Debug.LogError("Stop Play mode before removing."); return; }
            var scene = SceneManager.GetActiveScene();
            foreach (var item in UnityEngine.Object.FindObjectsOfType<CupCaperInstaller>(true))
                if (item.gameObject.scene == scene) Undo.DestroyObjectImmediate(item);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("Installer removed. The original CupGameFactory visuals are active again on the next Play.");
        }
    }
}
#endif
