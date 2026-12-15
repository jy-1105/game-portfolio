#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// エディタ起動時に "Customer" タグの存在を確認し、無ければ自動で追加する。
/// </summary>
[InitializeOnLoad]
public class AutoFixTags
{
    static AutoFixTags()
    {
        CheckAndAddTag("Customer");
    }

    static void CheckAndAddTag(string tagName)
    {
        SerializedObject tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        SerializedProperty tagsProp = tagManager.FindProperty("tags");

        bool found = false;
        for (int i = 0; i < tagsProp.arraySize; i++)
        {
            SerializedProperty t = tagsProp.GetArrayElementAtIndex(i);
            if (t.stringValue.Equals(tagName))
            {
                found = true;
                break;
            }
        }

        if (!found)
        {
            tagsProp.InsertArrayElementAtIndex(tagsProp.arraySize);
            SerializedProperty n = tagsProp.GetArrayElementAtIndex(tagsProp.arraySize - 1);
            n.stringValue = tagName;
            tagManager.ApplyModifiedProperties();

            Debug.Log($"[AutoFixTags] タグ '{tagName}' を追加しました。");
        }
    }
}
#endif
