using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;
using System.IO;
using System.Collections.Generic;

public class AutoAddressableBuilder
{
    [MenuItem("Tools/Auto Addressable Setup")]
    public static void SetupAddressables()
    {
        string rootFolder = "Assets/AssetBundles";
        var settings = AddressableAssetSettingsDefaultObject.Settings;
        if (settings == null)
        {
            Debug.LogError("AddressableAssetSettings not found. Please create Addressables Settings first.");
            return;
        }

        // Local グループ作成
        var localGroup = settings.FindGroup("Local");
        if (localGroup == null)
        {
            localGroup = settings.CreateGroup("Local", false, false, false, new List<AddressableAssetGroupSchema> { new BundledAssetGroupSchema() });
            var schema = localGroup.GetSchema<BundledAssetGroupSchema>();

            // 1file=1Asset
            schema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackSeparately;
        }

        // Remote グループ作成
        var remoteGroup = settings.FindGroup("Remote");
        if (remoteGroup == null)
        {
            remoteGroup = settings.CreateGroup("Remote", false, false, false, new List<AddressableAssetGroupSchema> { new BundledAssetGroupSchema() });
            var schema = remoteGroup.GetSchema<BundledAssetGroupSchema>();
            // 1file=1Asset
            schema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackSeparately;
            schema.BuildPath.SetVariableByName(settings, "LocalBuildPath");
            schema.LoadPath.SetVariableByName(settings, "LocalLoadPath"); // 開発初期はここでOK
        }

        // アセット登録
        string[] allAssets = Directory.GetFiles(rootFolder, "*.*", SearchOption.AllDirectories);
        foreach (var filePath in allAssets)
        {
            if (filePath.EndsWith(".meta")) continue;
            string assetPath = filePath.Replace("\\", "/");

            // すでに登録済みならスキップ
            if (settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(assetPath)) != null) continue;

            // グループ選択（例: Prefab は Remote, それ以外は Local）
            AddressableAssetGroup targetGroup = assetPath.EndsWith(".prefab") ? remoteGroup : localGroup;

            // Addressable に追加
            var entry = settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(assetPath), targetGroup);

            // Address = rootFolder 以下の相対パス + ファイル名（拡張子なし）
            string relativePath = assetPath.Substring(rootFolder.Length + 1); // "Assets/AssetBundles/" の次から
            string address = Path.ChangeExtension(relativePath, null).Replace("\\", "/"); // 拡張子削除＆パス区切り統一
            entry.address = address;
        }

        AssetDatabase.SaveAssets();
        Debug.Log("Addressables setup completed.");
    }
}