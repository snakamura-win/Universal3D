using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

/// <summary>
/// Singleton Service で管理する Addressable Asset Loader
/// - 依存は Addressables が自動解決
/// - 全て UnityEngine.Object として扱う
/// - 同期コールバックのみ
/// </summary>
public class AddressableAssetLoader
{
    #region Singleton
    private static AddressableAssetLoader _instance;
    public static AddressableAssetLoader Instance => _instance ??= new AddressableAssetLoader();
    private AddressableAssetLoader() { }
    #endregion

    private class LoadedAsset
    {
        public AsyncOperationHandle<UnityEngine.Object> handle;
        public int refCount = 0;
        public bool pendingRelease = false;
        public List<Action<UnityEngine.Object>> callbacks = new();
    }

    private readonly Dictionary<string, LoadedAsset> loadedAssets = new();

    /// <summary>
    /// アセットロード
    /// - 依存は Addressables が内部で解決
    /// - 同期コールバックのみ
    /// </summary>
    public async Task<UnityEngine.Object> LoadAsync(string address, Action<UnityEngine.Object> onLoaded = null)
    {
        if (!loadedAssets.TryGetValue(address, out var asset))
        {
            asset = new LoadedAsset { refCount = 1 };
            loadedAssets[address] = asset;

            // 本体ロード（依存は内部で解決）
            var handle = Addressables.LoadAssetAsync<UnityEngine.Object>(address);
            asset.handle = handle;
            await handle.Task;

            if (asset.handle.Status != AsyncOperationStatus.Succeeded)
            {
                Debug.LogError($"Failed to load Addressable: {address}");
                loadedAssets.Remove(address);
                return null;
            }

            // 同期コールバック
            if (onLoaded != null)
                asset.callbacks.Add(onLoaded);

            foreach (var cb in asset.callbacks)
            {
                try { cb?.Invoke(asset.handle.Result); }
                catch (Exception ex) { Debug.LogError($"Callback exception for {address}: {ex}"); }
            }
            asset.callbacks.Clear();

            if (asset.pendingRelease && asset.refCount <= 0)
                ReleaseAsset(address, asset);

            return asset.handle.Result;
        }
        else
        {
            asset.refCount++;
            if (asset.handle.IsDone)
                onLoaded?.Invoke(asset.handle.Result);
            else if (onLoaded != null)
                asset.callbacks.Add(onLoaded);

            return asset.handle.Result;
        }
    }

    private void ReleaseAsset(string address, LoadedAsset asset)
    {
        if (asset.handle.IsValid())
            Addressables.Release(asset.handle);
        loadedAssets.Remove(address);
    }

    /// <summary>
    /// アンロード
    /// - ロード中なら pendingRelease フラグを立てる
    /// </summary>
    public void Unload(string address)
    {
        if (!loadedAssets.TryGetValue(address, out var asset)) return;

        asset.refCount--;
        if (asset.refCount <= 0)
        {
            if (asset.handle.IsDone)
                ReleaseAsset(address, asset);
            else
                asset.pendingRelease = true;
        }
    }

    public void UnloadAll()
    {
        foreach (var address in new List<string>(loadedAssets.Keys))
            Unload(address);
    }
}
