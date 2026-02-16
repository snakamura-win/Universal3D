using App;
using UnityEngine;
using UnityEngine.InputSystem;

public class GamePlayer : MonoBehaviour
{
    [SerializeField]
    NetworkPlayer _networkPlayer;

    public bool IsServer => _networkPlayer.IsServer;
    public bool IsClient => _networkPlayer.IsClient;
    public bool IsHost => _networkPlayer.IsHost;
    public bool IsOwner => _networkPlayer.IsOwner;
    public ulong OwnerClientId => _networkPlayer.OwnerClientId;
    
    private bool IsClientSpawn = false;
    private bool IsClientReady = false;

    private MeshRenderer _renderer = null;

    public void Awake()
    {
        _renderer = GetComponentInChildren<MeshRenderer>();
    }

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    public void Initialize()
    {
        if (IsServer)
        {
            // 初期はいったんランダム_
            _networkPlayer.transform.position = new Vector3(Random.Range(-3f, 3f), 1f, Random.Range(-3f, 3f));
        }

        if (_networkPlayer.IsClient)
        {
            IsClientSpawn = true;

            // クライアントは準備整うまで表示をやめる_
            _renderer.enabled= false;
        }
    }

    public void UpdatePlayer()
    {
        if (IsClient && IsClientSpawn && IsClientReady && !_renderer.enabled)
        {
            // Spawn済み && 初期パラメータセット済みなら描画開始_
            _renderer.enabled= true;

            // カメラもここでアタッチする_
            var playerCamera = gameObject.AddComponent<PlayerCamera>();
            var playerInput = gameObject.GetComponent<PlayerInput>();
            playerCamera.SetInput(playerInput);
            playerCamera.target = transform;
            playerCamera.cameraToControl = Camera.main;
        }
    }

    public void SyncPlayerFirstPosition(Vector3 pos)
    {
        if( !IsClientReady )
        {
            _networkPlayer.transform.position = pos;
            IsClientReady = true;
        }

        Debug.Log($"SyncPlayerFirstPositionRpc:{pos} ClientId:{this.OwnerClientId}");
    }

    public void SyncPlayerMoveTarget(Vector3 targetPos)
    {
        // 経路計算のためのTargetPosを受け取って経路計算を行う.
        var controller = GetComponent<PlayerController>();
        controller.SetTragetPos(targetPos);
    }
}
