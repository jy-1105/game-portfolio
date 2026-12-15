using System;
using System.Text;
using UnityEngine;

namespace CupCaper.Results
{
    /// <summary>
    /// UI と独立した、ローカルの自己ベストの保存（任意）。
    /// ゲームの実際の比較値と、ステージ・モード・ルールの版を含むスコープを渡す。
    /// 最初の有効な記録は基準として保存して false を返し、その後に厳密に上回ったときだけ true を返す。
    /// PlayerPrefs はローカルで暗号化されない。必要なら既存のセーブの仕組みを使う。
    /// </summary>
    public static class PersonalBestStore
    {
        private const string Prefix = "CupCaper.Results.PersonalBest.v1.";

        [Serializable]
        private sealed class Entry
        {
            public int version;
            public string scope;
            public bool higherIsBetter;
            public float value;
        }

        /// <summary>
        /// 既存の記録を厳密に上回り、保存に成功したときだけ true を返す。
        /// 同じ値・最初の基準・無効な値・壊れた記録・比較の向きの食い違いは false。
        /// </summary>
        public static bool TryRecord(string scopeKey, float value, bool higherIsBetter)
        {
            if (!ValidScope(scopeKey) || !Finite(value))
            {
                Debug.LogWarning("Cup Caper: personal best rejected. Supply a nonempty scope (maximum 256 characters) and a finite value.");
                return false;
            }

            string key = StorageKey(scopeKey);
            bool hadRecord = PlayerPrefs.HasKey(key);
            if (hadRecord)
            {
                Entry existing;
                if (!TryReadEntry(scopeKey, out existing))
                {
                    Debug.LogWarning("Cup Caper: the existing personal-best entry is invalid. It was not overwritten.");
                    return false;
                }
                if (existing.higherIsBetter != higherIsBetter)
                {
                    Debug.LogWarning("Cup Caper: personal-best comparison direction changed for this scope. Use a new rules-version scope or explicitly clear that scope.");
                    return false;
                }
                bool improved = higherIsBetter ? value > existing.value : value < existing.value;
                if (!improved)
                    return false;
            }

            var entry = new Entry { version = 1, scope = scopeKey, higherIsBetter = higherIsBetter, value = value };
            try
            {
                PlayerPrefs.SetString(key, JsonUtility.ToJson(entry));
                PlayerPrefs.Save();
                return hadRecord;
            }
            catch (PlayerPrefsException exception)
            {
                Debug.LogWarning("Cup Caper: the personal best could not be saved: " + exception.Message);
                return false;
            }
        }

        public static bool TryGet(string scopeKey, out float value, out bool higherIsBetter)
        {
            value = 0f;
            higherIsBetter = true;
            Entry entry;
            if (!TryReadEntry(scopeKey, out entry))
                return false;
            value = entry.value;
            higherIsBetter = entry.higherIsBetter;
            return true;
        }

        /// <summary>指定したスコープのこのパッケージの記録だけを消す。DeleteAll は呼ばない。</summary>
        public static void Clear(string scopeKey)
        {
            if (!ValidScope(scopeKey))
                return;
            PlayerPrefs.DeleteKey(StorageKey(scopeKey));
            PlayerPrefs.Save();
        }

        private static bool TryReadEntry(string scopeKey, out Entry entry)
        {
            entry = null;
            if (!ValidScope(scopeKey))
                return false;
            string key = StorageKey(scopeKey);
            if (!PlayerPrefs.HasKey(key))
                return false;
            try
            {
                entry = JsonUtility.FromJson<Entry>(PlayerPrefs.GetString(key));
                return entry != null && entry.version == 1 && entry.scope == scopeKey && Finite(entry.value);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static bool ValidScope(string scopeKey)
        {
            return !string.IsNullOrWhiteSpace(scopeKey) && scopeKey.Length <= 256;
        }

        private static bool Finite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static string StorageKey(string scopeKey)
        {
            // GetHashCode() ではなく符号化を使い、スコープを区別したまま、セッションをまたいでも同じキーにする。
            return Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(scopeKey));
        }
    }
}
