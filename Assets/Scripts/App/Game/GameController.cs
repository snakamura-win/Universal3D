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
    private Dictionary<GameConfig.Team, List<NetworkPlayer>> _playerTeams = new ();
    public IReadOnlyList<NetworkPlayer> GetPlayers(GameConfig.Team team) 
    {
        if (_playerTeams.TryGetValue(team, out var list)) return list;
        return System.Array.Empty<NetworkPlayer>();
    }

    public IReadOnlyList<NetworkPlayer> GetAllyTeamWaves(GameConfig.Team team) => _playerTeams[team];
    public IReadOnlyList<NetworkPlayer> GetEnemyTeamMinionWaves(GameConfig.Team team) => _playerTeams[GameConfig.Utils.GetEnemyTeam(team)];

    protected override void Awake()
    {
        base.Awake();
        _waveController = gameObject.AddComponent<MinionWaveController>();
    }

    public void RegisterAndInitialPlayer(NetworkPlayer player)
    {
        _players.TryAdd( player.OwnerClientId, player);

        if(_playerTeams.TryGetValue(player.Team, out var list))
        {
            if (list.Contains(player)) return;
            list.Add(player);
        }
        else
        {
            _playerTeams.Add(player.Team, new List<NetworkPlayer>());
            _playerTeams[player.Team].Add(player);
        }

        // PlayerPrefabのSetup.
        var visuals = player.PlayerVisuals;
        if ( _playerPrefabs.Count == 2 )
        {
            var prefabId = player.Team - GameConfig.Team.Team_A;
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
        var spawnId = team - GameConfig.Team.Team_A;
        if( spawnId < _spawnPoint.Count)
        {
            return _spawnPoint[spawnId];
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