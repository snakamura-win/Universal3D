using UnityEngine;

public class AssetLoaderExample : MonoBehaviour
{
    private AssetHolder holder;

    private async void Start()
    {
        // シーン中は holder を保持
        holder = new AssetHolder(AddressableAssetLoader.Instance);

        // PrefabA をロード（依存 Material も自動解決）
        await holder.LoadAsync("Prefabs/Cube", obj =>
        {
            var prefab = obj as GameObject;
            if (prefab != null)
                Instantiate(prefab);
        });

        // holder.Dispose() はシーン終了時にまとめて呼ぶ
    }

    private void OnDestroy()
    {
        holder?.Dispose();
        holder = null;
    }
}
