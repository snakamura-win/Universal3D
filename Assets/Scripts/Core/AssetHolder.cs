using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// アプリケーション側がアセットのライフサイクルを管理するホルダー
/// - IDisposable 継承
/// - Dispose 時にまとめてアンロード
/// - LoadAsync 中でも Dispose 安全
/// - UnityEngine.Object 統一
/// </summary>
public class AssetHolder : IDisposable
{
    private AddressableAssetLoader loader;
    private Dictionary<string, UnityEngine.Object> heldAssets = new();

    private bool disposed = false;

    // ロード中で Dispose 待ち / Unload 待ちのアセット
    private HashSet<string> pendingReleaseAssets = new();
    private HashSet<string> loadingAssets = new();

    public AssetHolder(AddressableAssetLoader loader)
    {
        this.loader = loader;
    }

    /// <summary>
    /// アセットロード
    /// - 同期コールバックのみ
    /// - LoadAsync 中 Dispose / Unload でも安全
    /// - ただし、Load中にUnloadが呼ばれていた場合はコールバックは未実行になります
    /// - ロード失敗時はnullを返す
    /// </summary>
    public async Task<UnityEngine.Object> LoadAsync(string address, Action<UnityEngine.Object> onLoaded = null)
    {
        if (disposed)
            throw new ObjectDisposedException(nameof(AssetHolder));

        UnityThreadGuard.EnsureMainThread();

        // 同一アドレスが既にロード中または保持中の場合は例外
        if (loadingAssets.Contains(address) || heldAssets.ContainsKey(address))
        throw new InvalidOperationException($"Address '{address}' is already loaded or loading in this AssetHolder.");

        if( !loadingAssets.Contains(address))
        {
            loadingAssets.Add(address);
        }

        var asset = await loader.LoadAsync(address, obj =>
        {
            // Unloadされていたらコールバックよばない。
            if (!pendingReleaseAssets.Contains(address))
            {
                try { onLoaded?.Invoke(obj); }
                catch (Exception ex) { Debug.LogError($"Callback exception for {address}: {ex}"); }
            }
        });

        // ロード完了後に保持
        if (asset != null)
            heldAssets[address] = asset;

        // Dispose / Unload 待ちは必ず処理
        if (pendingReleaseAssets.Contains(address))
        {
            InternalUnload(address);
        }
        
        pendingReleaseAssets.Remove(address);
        loadingAssets.Remove(address);

        return asset;
    }

    /// <summary>
    /// ユーザー向け個別アンロード
    /// - ロード中でも安全
    /// </summary>
    public void Unload(string address)
    {
        UnityThreadGuard.EnsureMainThread();

        InternalUnload(address);
    }

    /// <summary>
    /// 内部アンロード処理
    /// - ロード中なら pendingRelease に登録
    /// - ロード済みなら即アンロード
    /// </summary>
    private void InternalUnload(string address)
    {
        // ロード中かどうかで分岐
        if (loadingAssets.Contains(address))
        {
            // ロード完了後にアンロード
            pendingReleaseAssets.Add(address);
        }
        else
        {
            // ロード済みなら即アンロード
            loader.Unload(address);
            heldAssets.Remove(address);
            pendingReleaseAssets.Remove(address);
        }
    }

    /// <summary>
    /// Dispose 時にすべてのアセットをアンロード
    /// - ロード中のものは pendingRelease に登録
    /// </summary>
    private void ReleaseAll()
    {
        foreach (var address in new List<string>(heldAssets.Keys))
            InternalUnload(address);

        heldAssets.Clear();
        disposed = true;
    }

    /// <summary>
    /// ユーザー向けまとめてアンロード
    /// </summary>
    public void Dispose()
    {
        if (disposed)
            return;

        ReleaseAll();
    }
}
