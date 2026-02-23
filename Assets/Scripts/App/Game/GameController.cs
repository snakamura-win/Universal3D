using System.Collections.Generic;
using UnityEngine;
public class GameController : MonoSingleton<GameController>
{
    [SerializeField]
    private GameNetworkController _networkController;

    [SerializeField]
    private List<GameObject> _playerPrefabs = new ();

    [SerializeField]
    private List<Transform> _spawnPoint = new ();

    private Dictionary<ulong, NetworkPlayer> _players = new ();

    public void RegisterAndInitialPlayer(ulong cliendId, NetworkPlayer player)
    {
        var isAdd = _players.TryAdd( player.OwnerClientId, player);

        var visuals = player.PlayerVisuals;

        // 本実装ではセットすべきPrefabはclientIdに紐づいて事前に登録されている.
        // いまは仮でシーンに指したprefabを利用.
        if ( _playerPrefabs.Count == 2 )
        {
            var prefabId = (int)(cliendId) % 2;
            var prefab = _playerPrefabs[prefabId];

            visuals.SetUp(prefab);  
        };
      
    }

    public void UnRegisterPlayer(ulong clientId)
    {
        _players.Remove(clientId);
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

}
