using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using CupCaper.GoalDelivery;
using UnityEditor;
using UnityEngine;

namespace CupCaper.GoalDelivery.Editor
{
    public static class CupGoalClearIntegration
    {
        const string Hook = "CupCaper.GoalDelivery.CupGoalResultGate.TryBegin(this, ShowPlacedGoalResult)";
        const string PresenterName = "GameResultPresenter";
        const string Commit = @"committedIsNewBest\s*=\s*RecordPersonalBest\s*\(\s*committedResult\s*\)\s*;";
        const string Hide = @"(?<indent>^[ \t]*)if\s*\(\s*hud\s*!=\s*null\s*\)\s*hud\.gameObject\.SetActive\s*\(false\)\s*;\s*foreach\s*\(\s*GameObject\s+go\s+in\s+hideOnResult\s*\)\s*if\s*\(\s*go\s*!=\s*null\s*\)\s*go\.SetActive\s*\(false\)\s*;";
        const string Delay = @"if\s*\(\s*showDelaySeconds\s*>\s*0f\s*\)\s*StartCoroutine\s*\(\s*ShowResultAfterDelay\s*\(\s*\)\s*\)\s*;\s*else\s*ShowResultScreen\s*\(\s*\)\s*;";
        const string Marker = @"^(?<indent>[ \t]*)IEnumerator\s+ShowResultAfterDelay\s*\(";

        [MenuItem("Tools/Cup Goal/Install Table Delivery")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Exit Play Mode before installing table delivery.");
            var paths = AssetDatabase.FindAssets(PresenterName + " t:MonoScript", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(p => Path.GetFileName(p) == PresenterName + ".cs")
                .Where(p => AssetDatabase.LoadAssetAtPath<MonoScript>(p).GetClass() == typeof(GameResultPresenter))
                .ToArray();
            if (paths.Length != 1)
                throw new InvalidOperationException("Could not uniquely identify the active GameResultPresenter script.");

            string path = Path.GetFullPath(paths[0]);
            byte[] bytes = File.ReadAllBytes(path);
            bool bom = bytes.Length >= 3 && bytes[0] == 0xef && bytes[1] == 0xbb && bytes[2] == 0xbf;
            var utf8 = new UTF8Encoding(bom, true);
            int offset = bom ? 3 : 0;
            string before = utf8.GetString(bytes, offset, bytes.Length - offset);
            string after = Apply(before);
            if (after == before)
            {
                Debug.Log("Cup Goal: table delivery is already installed.");
                return;
            }

            // Stage edits beside the source so replacement is a same-volume operation.
            string temp = path + "." + Guid.NewGuid().ToString("N") + "~";
            try
            {
                File.WriteAllText(temp, after, utf8);
                if (!File.ReadAllBytes(path).SequenceEqual(bytes))
                    throw new IOException("GameResultPresenter changed during installation. Run the command again.");
                File.Replace(temp, path, null);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            AssetDatabase.ImportAsset(paths[0], ImportAssetOptions.ForceUpdate);
            Debug.Log("Cup Goal: installed home and hospital table delivery.");
        }

        internal static string Apply(string input)
        {
            if (input.Contains(Hook) && input.Contains("void ShowPlacedGoalResult()") &&
                input.Contains("void HideDuringGoalResult()"))
                return input;
            if (input.Contains("CupGoalResultGate") || input.Contains("ShowPlacedGoalResult") ||
                input.Contains("HideDuringGoalResult"))
                throw new InvalidOperationException("A partial or conflicting result hook already exists. The source was left intact.");

            var options = RegexOptions.Multiline | RegexOptions.CultureInvariant;
            // A narrow structural match protects local result, rank and record customizations.
            // A changed presentation contract must be reviewed; never replace a whole donor script.
            var pattern = new Regex("(?<commit>" + Commit + @")(?<gap>\s+)(?<hide>" + Hide +
                                    @")(?<tail>\s+" + Delay + @")", options);
            var matches = pattern.Matches(input);
            var marker = new Regex(Marker, options);
            if (matches.Count != 1 || marker.Matches(input).Count != 1)
                throw new InvalidOperationException("GameResultPresenter has a different presentation flow. No source files were changed.");
            var m = matches[0];
            string newline = input.Contains("\r\n") ? "\r\n" : "\n";
            string indent = m.Groups["indent"].Value;
            string block = m.Groups["hide"].Value;
            string modified = pattern.Replace(input, match => match.Groups["commit"].Value + newline + newline +
                indent + "if (" + Hook + ") return;" + newline + indent + "HideDuringGoalResult();" + match.Groups["tail"].Value, 1);

            return marker.Replace(modified, match =>
            {
                string methodIndent = match.Groups["indent"].Value;
                return string.Join(newline, new[] {
                    methodIndent + "void ShowPlacedGoalResult()", methodIndent + "{",
                    indent + "if (leaving || !isActiveAndEnabled) return;",
                    indent + "HideDuringGoalResult();", indent + "ShowResultScreen();", methodIndent + "}", "",
                    methodIndent + "void HideDuringGoalResult()", methodIndent + "{",
                    block, methodIndent + "}", "", match.Value
                });
            }, 1);
        }
    }
}
