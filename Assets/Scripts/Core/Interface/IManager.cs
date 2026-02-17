using System.Threading.Tasks;
using Cysharp.Threading.Tasks;

public interface IManager
{
    // 初期化処理（Boot時に呼ばれる）
    UniTask InitializeAsync(System.Threading.CancellationToken externalCt);
    
    // 終了処理（アプリ終了時や破棄時に呼ばれる）
    void Shutdown();
}