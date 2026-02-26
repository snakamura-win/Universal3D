using System.Collections.Generic;
using System.Linq;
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

    public Transform GetSpawnTransform( int temaNo )
    {
        if ( _spawnPoint.Count > temaNo )
        {
            temaNo = 0; // テストしやすいように一旦0をいれておく.
            return _spawnPoint[temaNo];
        }

        return transform;
    }

    public void SpawnMinionWave(int teamId, int laneId)
    {
        if (!_networkController.IsServer) return;

        if (_minionWavePrefab == null)
        {
            Debug.LogError("MinionWavePrefab is not assigned in GameController.");
            return;
        }

        // サーバー側で生成してSpawnOwner割当.
        var waveInstance = Instantiate(_minionWavePrefab);

        var path = MinionWaveController.GetLane(teamId, laneId);

        // Variableの初期化.
        // ここで初期化しておくと各クライアントのNetworkSpawn時に初期値としてわたる.
        for( int i = 0; i < NetworkMinionWave.MaxMinions; ++i)
        {
            var unit = waveInstance.WaveData.GetUnitCopy(i);
            unit.Hp = 99;
            unit.Position = path.First<Transform>().position;
            unit.IsDead = false;
        }

        Debug.Log($"SpawnMinionWave teamId:{teamId} laneId:{laneId} Pos:{path.First<Transform>().position}");
        
        waveInstance.NetworkObject.SpawnWithOwnership(NetworkManager.Singleton.LocalClientId);

        // 初期化パラメータをPRCでおくる.
        // Variableに含まない定常的なデータはRPCでおくる.
        waveInstance.InitializeClientRpc(teamId,laneId);
    }
}