using Unity.Netcode;
using UnityEngine;
using R3;
using Cysharp.Threading.Tasks;
using System.Collections.Generic;
using UnityEngine.AI;
using Unity.Multiplayer.Tools.NetworkSimulator.Runtime;

public class GameNetworkController : NetworkBehaviour
{
    public static GameNetworkController Instance { get; private set; }

    [Header("Interpolation Delay Settings")]
    [SerializeField] private float _initialInterpolationDelay = 0.1f; // 初期遅延
    [SerializeField] private float _jitterBuffer = 0.1f; // 100msの追加バッファ
    [SerializeField] private float _delaySmoothingSpeed = 2.0f; // 遅延変化の追従速度
    [SerializeField] private float _minInterpolationDelay = 0.1f; // 最小遅延
    [SerializeField] private float _maxInterpolationDelay = 1.0f; // 最大遅延

    [SerializeField] private NetworkSimulator _networkSimulator;

    public float CurrentInterpolationDelay { get; private set; }

    private float _rttCheckTimer = 0f;
    private const float RttCheckInterval = 1.0f; // 1秒ごとにRTTをチェック
    private float _targetInterpolationDelay;

    [SerializeField]
    private GameObject playerPrefab;

    private CompositeDisposable _conpositeDisposables;

    private HashSet<GameObject> _addNetworkPrefabs = new ();

    // 各ClientIdのロード完了状態を管理
    private readonly Dictionary<ulong, bool> _clientReadyStatus = new Dictionary<ulong, bool>();

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        CurrentInterpolationDelay = _initialInterpolationDelay;
        _targetInterpolationDelay = _initialInterpolationDelay;
        Debug.Log("GameNetworkController Awake");
    }

    public override void OnNetworkSpawn()
    {
        _addNetworkPrefabs.Clear();
        Debug.Log("GameNetworkController OnNetworkSpawn");
        SubscribeToNetworkEvents();

        if( !IsServer && _networkSimulator != null )
        {
            // クライアント側接続時に遅延シミュレーターをいれておく.
            _networkSimulator.enabled = true;
        }
    }

    public override void OnNetworkDespawn()
    {
        Debug.Log("GameNetworkController OnNetworkDespawn");
        UnSubscribeToNetworkEvents();

        foreach( var prefab in _addNetworkPrefabs)
        {
            NetworkManager.Singleton.RemoveNetworkPrefab(prefab);
        }
        _addNetworkPrefabs.Clear();
    }

    private void SubscribeToNetworkEvents()
    {
        Debug.Log("SubscribeToNetworkEvents");
        _conpositeDisposables?.Dispose();
        _conpositeDisposables = null;
        _conpositeDisposables = new CompositeDisposable();
        ConnectionManager.Instance.SceneEvent.Subscribe( (SceneEvent) =>
        {
            OnSceneEvent(SceneEvent);
        })
        .AddTo(_conpositeDisposables);
    }

    private void UnSubscribeToNetworkEvents()
    {
        _conpositeDisposables?.Dispose();
        _conpositeDisposables = null;
    }
    
    private void Update()
    {
        // クライアント側でのみ遅延計算を実行
        if (!IsServer && NetworkManager.Singleton != null && NetworkManager.Singleton.IsConnectedClient)
        {
            UpdateDynamicInterpolationDelay();
        }
    }

    private void OnSceneEvent(SceneEvent sceneEvent)
    {
        if ( sceneEvent.SceneEventType == SceneEventType.LoadEventCompleted )
        {
            if ( IsServer )
            {
                Debug.Log("CreatePlayers");
                // プレイヤー生成を開始.
                CreatePlayers().Forget();
            }
        };
    }

    private async UniTask CreatePlayers()
    {
        if(!IsServer) return;

        // まずはPlayerPrefabをロードを各クライアントに要求.
        _clientReadyStatus.Clear();

        Debug.Log("CreatePlayers IsServer");
        LoadPlayerPrefabRpc();

        float time = 0f;

        // 全員の準備完了を待機
        while (true)
        {
            bool allReady = true;
            foreach (var id in NetworkManager.Singleton.ConnectedClientsIds)
            {
                if (!_clientReadyStatus.TryGetValue(id, out bool ready) || !ready)
                {
                    allReady = false;
                    break;
                }
            }

            if (allReady)
            {
                Debug.Log($"CreatePlayers allReady");
                break;   
            }
            if (time > 30f)
            {
                Debug.LogError("CreatePlayers Timeout");
                // 準備エラーなので切断処理へ移行を検討する.
                return;
            }

            time = Time.unscaledDeltaTime;
            await UniTask.Yield();
        }

        // PlayerのSpawn処理へ.
        foreach( var id in NetworkManager.ConnectedClientsIds)
        {
            ExecuteSpawn(id, "");
        }
    }

    private void ExecuteSpawn(ulong clientId, string assetName)
    {
        Debug.Log($"ExecuteSpawn clientId:{clientId}");

        // まだチーム分けないので仮の初期位置割当.
        var team = GameConfig.Team.Team_A + (int)clientId % 2;
        var spawnPoint = transform;
        var gController = GameController.Instance;
        if ( gController!=null)
        {
            spawnPoint = gController.GetSpawnTransform(team);
        }
        Vector3 targetPosition = spawnPoint.position; 
        
        // 2. NavMesh上の正しい位置を検索
        // 第2引数(out hit): 結果を受け取る、第3引数(1.0f): 検索範囲の半径
        if (NavMesh.SamplePosition(targetPosition, out NavMeshHit hit, 2.0f, NavMesh.AllAreas))
        {
            targetPosition = hit.position;
        }

        GameObject prefab = playerPrefab;
        GameObject instance = Instantiate(prefab, targetPosition, Quaternion.identity);

        var netObj = instance.GetComponent<NetworkObject>();
        var networkPlayer = netObj.GetComponent<NetworkPlayer>();
        
        // PlayerObject として Spawn
        netObj.SpawnAsPlayerObject(clientId);

        networkPlayer.SetUpServer(team);
    }

    // PlayerPrefabのロード要求.
    [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
    private void LoadPlayerPrefabRpc(RpcParams rpcParams = default)
    {
        Debug.Log($"LoadPlayerPrefabRpc clientId:{OwnerClientId}");
        GameObject prefab = playerPrefab;
        
        // NetworkManagerのPrefabリストに登録しておく必要あり.
        // 実は接続前に確定させてセットしていないとだめだった模様.
        // いったんこの処理は残したまま、事前セットで運用しておく.
        if (!NetworkManager.Singleton.NetworkConfig.Prefabs.Contains(prefab))
        {
            NetworkManager.Singleton.AddNetworkPrefab(prefab);
            _addNetworkPrefabs.Add(prefab);
        }
        
        LoadedPlayerPrefabRpc();
    }

    // PlayerPrefabのロード完了通知.
    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    private void LoadedPlayerPrefabRpc(RpcParams rpcParams = default)
    {
        Debug.Log($"LoadPlayerPrefabRpc IsServer:{IsServer} id:{rpcParams.Receive.SenderClientId}");
        _clientReadyStatus[rpcParams.Receive.SenderClientId] = true;
    }

    private void UpdateDynamicInterpolationDelay()
    {
        // RTTを定期的にチェックして目標遅延時間を更新
        _rttCheckTimer += Time.deltaTime;
        if (_rttCheckTimer >= RttCheckInterval)
        {
            _rttCheckTimer = 0f;

            // サーバーへのRTTを取得 (ミリ秒)
            var currentRtt = NetworkManager.Singleton.NetworkConfig.NetworkTransport.GetCurrentRtt(NetworkManager.ServerClientId);

            // RTT(ms)を秒に変換し、ジッターバッファを加える
            float rttInSeconds = currentRtt / 1000f;
            float target = rttInSeconds + _jitterBuffer;

            // 最小・最大値でクランプ
            _targetInterpolationDelay = Mathf.Clamp(target, _minInterpolationDelay, _maxInterpolationDelay);
        }

        // 現在の遅延値をターゲットに向けて毎フレーム滑らかに変化させる
        CurrentInterpolationDelay = Mathf.Lerp(CurrentInterpolationDelay, _targetInterpolationDelay, Time.deltaTime * _delaySmoothingSpeed);
    }
}
