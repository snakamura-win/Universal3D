using System;
using System.Threading.Tasks;

/// <summary>
/// AddressableAssetLoader 用 Interface
/// - 拡張性・テスト容易性確保のため
/// </summary>
public interface IAddressableAssetLoader : IService
{
    Task<T> LoadAsync<T>(string address, Action<T> onLoaded = null) where T : UnityEngine.Object;
    void Unload(string address);
    void UnloadAll();
}
