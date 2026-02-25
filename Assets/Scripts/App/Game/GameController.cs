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
    private List<Transform> _MinionWaveRoot = new ();

    [SerializeField]
    private NetworkMinionWave _minionWavePrefab;

    private Dictionary<ulong, NetworkPlayer> _players = new ();
    private Dictionary<ulong, NetworkMinionWave> _minionWaves = new ();

    private float _timer = 0;
    private float MinionWaveInterval = 30f;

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

    public void RegisterAndInitialMinionWave(NetworkMinionWave minionWave)
    {
        var isAdd = _minionWaves.TryAdd( minionWave.NetworkObjectId, minionWave);
        //minionWave.SetUp(_MinionWaveRoot[0].position, _MinionWaveRoot[1].position);
    }

    public void UnRegisterMinionWave(NetworkMinionWave minionWave)
    {
        _minionWaves.Remove(minionWave.NetworkObjectId);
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

    public void Update()
    {
        _timer += Time.deltaTime;
        if ( _timer > MinionWaveInterval )
        {
            Debug.Log($"SpawnMinionWave timer:{_timer} now:{Time.time}");
            SpawnMinionWave();
            
            _timer = 0;
        }
    }

    public void SpawnMinionWave()
    {
        if (!_networkController.IsServer) return;

        if (_minionWavePrefab == null)
        {
            Debug.LogError("MinionWavePrefab is not assigned in GameController.");
            return;
        }

        // 1. Spawn with Host as owner
        var waveInstance = Instantiate(_minionWavePrefab, transform);
        waveInstance.NetworkObject.SpawnWithOwnership(NetworkManager.Singleton.LocalClientId);
        waveInstance.SetUpServer(_MinionWaveRoot[0].position, _MinionWaveRoot[1].position);
    }
}