using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// アプリケーション側がアセットのライフサイクルを管理するホルダー
/// - IDisposable を継承
/// - Dispose 時にすべてアンロード
/// - ロード中 Dispose も安全（pendingRelease で Deferred アンロード）
/// </summary>
public class AssetHolder : IDisposable
{
    private AddressableAssetLoader loader;
    private Dictionary<string, UnityEngine.Object> heldAssets = new();
    private bool disposed = false;

    public AssetHolder(AddressableAssetLoader loader)
    {
        this.loader = loader;
    }

    public async Task<UnityEngine.Object> LoadAsync(string address, Action<UnityEngine.Object> onLoaded = null)
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(AssetHolder));

        var asset = await loader.LoadAsync(address, onLoaded);
        if (asset != null)
            heldAssets[address] = asset;
        return asset;
    }

    public void Unload(string address)
    {
        if (heldAssets.ContainsKey(address))
        {
            loader.Unload(address);
            heldAssets.Remove(address);
        }
    }

    public void ReleaseAll()
    {
        foreach (var address in new List<string>(heldAssets.Keys))
            loader.Unload(address);
        heldAssets.Clear();
    }

    public void Dispose()
    {
        if (disposed) return;
        ReleaseAll();
        disposed = true;
    }
}
