using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
public class GameController : MonoSingleton<GameController>
{
    [SerializeField]
    private GameNetworkController _networkController;

    [SerializeField]
    private List<GameObject> _playerPrefabs = new ();

    [SerializeField]
    private List<Transform> _spawnPoint = new ();

    [SerializeField]
    private List<Transform> _topLane = new ();
    public IReadOnlyList<Transform> TopLane => _topLane;

    [SerializeField]
    private List<Transform> _middleLane = new ();
    public IReadOnlyList<Transform> MiddleLane => _middleLane;

    [SerializeField]
    private List<Transform> _bottomLane = new ();
    public IReadOnlyList<Transform> BottomLane => _bottomLane;

    [SerializeField]
    private NetworkMinionWave _minionWavePrefab;

    private MinionWaveController _waveController;
    public MinionWaveController MinionWaveController => _waveController;

    private Dictionary<ulong, NetworkPlayer> _players = new ();

    protected override void Awake()
    {
        base.Awake();
        _waveController = gameObject.AddComponent<MinionWaveController>();
    }

    public void RegisterAndInitialPlayer(NetworkPlayer player)
    {
        var isAdd = _players.TryAdd( player.OwnerClientId, player);

        var visuals = player.PlayerVisuals;

        // 本実装ではセットすべきPrefabはclientIdに紐づいて事前に登録されている.
        // いまは仮でシーンに指したprefabを利用.
        if ( _playerPrefabs.Count == 2 )
        {
            var prefabId = (int)(player.OwnerClientId) % 2;
            var prefab = _playerPrefabs[prefabId];

            visuals.SetUp(prefab);  
        };
    }

    public void UnRegisterPlayer(NetworkPlayer player)
    {
        _players.Remove(player.OwnerClientId);
    }

    public Transform GetSpawnTransform( GameConfig.Team team )
    {
        if( team == GameConfig.Team.Team_A )
        {
            return _spawnPoint[0];
        }
        else if (team == GameConfig.Team.Team_B)
        {
            return _spawnPoint[1];
        }

        return transform;
    }

    public void SpawnMinionWave(GameConfig.Team team, GameConfig.Lane lane)
    {
        if (!_networkController.IsServer) return;

        if (_minionWavePrefab == null)
        {
            Debug.LogError("MinionWavePrefab is not assigned in GameController.");
            return;
        }

        // サーバー側で生成してSpawnOwner割当.
        var waveInstance = Instantiate(_minionWavePrefab);
        Debug.Log($"SpawnWithOwnership team:{team} lane:{lane}");
        waveInstance.NetworkObject.SpawnWithOwnership(NetworkManager.Singleton.LocalClientId);
        
        Debug.Log($"SetUpServer team:{team} lane:{lane}");
        // サーバー側の初期化処理.
        waveInstance.SetUpServer(team, lane);
        //Debug.Log($"SpawnMinionWave team:{team} lane:{lane}");
    }
}