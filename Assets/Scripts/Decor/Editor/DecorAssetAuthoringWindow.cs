#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>Registers actual art against a permanent inventory id without editing scene files.</summary>
public sealed class DecorAssetAuthoringWindow : EditorWindow
{
    int _index;
    GameObject _prefab;
    Sprite _thumbnail;
    string _source = "";
    string _license = "";
    string _attribution = "";
    Vector2 _scroll;

    [MenuItem("NEOSPACE/Decor/Register production asset")]
    static void Open() => GetWindow<DecorAssetAuthoringWindow>("Decor asset");

    void OnGUI()
    {
        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        EditorGUILayout.LabelField("Register an actual decor asset", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Models are supplied separately. Select the inventory family, then assign its reviewed production prefab and thumbnail. The new definition starts unavailable until you validate it and enable Ready.", MessageType.Info);
        var entries = DecorLibrary.Entries;
        if (entries.Count == 0)
        {
            EditorGUILayout.HelpBox("The inventory catalogue is unavailable.", MessageType.Error);
            EditorGUILayout.EndScrollView();
            return;
        }
        var names = new string[entries.Count];
        for (int i = 0; i < entries.Count; i++) names[i] = entries[i].ChecklistNumber.ToString("00") + "  " + entries[i].Name;
        _index = EditorGUILayout.Popup("Inventory item", Mathf.Clamp(_index, 0, entries.Count - 1), names);
        EditorGUILayout.SelectableLabel(entries[_index].Id, GUILayout.Height(EditorGUIUtility.singleLineHeight));
        _prefab = (GameObject)EditorGUILayout.ObjectField("Production prefab", _prefab, typeof(GameObject), false);
        _thumbnail = (Sprite)EditorGUILayout.ObjectField("Thumbnail", _thumbnail, typeof(Sprite), false);
        _source = EditorGUILayout.TextField("Source / author", _source);
        _license = EditorGUILayout.TextField("Redistribution licence", _license);
        _attribution = EditorGUILayout.TextField("Required attribution", _attribution);
        string resourcePath = _prefab ? ResourcePath(AssetDatabase.GetAssetPath(_prefab)) : null;
        if (_prefab && string.IsNullOrEmpty(resourcePath))
            EditorGUILayout.HelpBox("Store the prefab in Assets/Resources/Decor/Prefabs (or another Resources folder) so saved designs can resolve it in a player build.", MessageType.Error);
        using (new EditorGUI.DisabledScope(!_prefab || string.IsNullOrEmpty(resourcePath)))
            if (GUILayout.Button("Create definition")) Create(entries[_index], resourcePath);
        if (GUILayout.Button("Validate all decor definitions")) DecorLibraryValidation.ValidateMenu();
        EditorGUILayout.EndScrollView();
    }

    void Create(DecorAssetDefinition source, string path)
    {
        string folder = "Assets/Resources/Decor/Definitions";
        Directory.CreateDirectory(folder);
        AssetDatabase.Refresh();
        var asset = CreateInstance<DecorAssetOverride>();
        asset.Definition = JsonUtility.FromJson<DecorAssetDefinition>(JsonUtility.ToJson(source));
        asset.Definition.PrefabResourcePath = path;
        asset.Definition.Ready = false;
        asset.Definition.MissingReason = "Awaiting production asset validation";
        asset.Definition.Source = _source;
        asset.Definition.License = _license;
        asset.Definition.Attribution = _attribution;
        asset.Thumbnail = _thumbnail;
        string assetPath = folder + "/" + source.Id.Substring("neospace.decor.".Length) + ".asset";
        if (AssetDatabase.LoadAssetAtPath<DecorAssetOverride>(assetPath))
        {
            DestroyImmediate(asset);
            EditorUtility.DisplayDialog("Definition already exists", "Edit the existing definition for " + source.Name + " to preserve its permanent identifier.", "OK");
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<DecorAssetOverride>(assetPath);
            return;
        }
        AssetDatabase.CreateAsset(asset, assetPath);
        AssetDatabase.SaveAssets();
        DecorLibrary.Reload();
        Selection.activeObject = asset;
        EditorGUIUtility.PingObject(asset);
    }

    static string ResourcePath(string path)
    {
        const string marker = "/Resources/";
        int index = path.IndexOf(marker, StringComparison.Ordinal);
        if (index < 0) return null;
        string resource = path.Substring(index + marker.Length);
        string extension = Path.GetExtension(resource);
        return extension.Length > 0 ? resource.Substring(0, resource.Length - extension.Length) : resource;
    }
}
#endif
