using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem.Utilities;
public class GameController : MonoSingleton<GameController>
{
    [SerializeField]
    private GameNetworkController _networkController;

    [SerializeField]
    private List<Material> _playerMat = new ();

    [SerializeField]
    private List<Transform> _spawnPoint = new ();

    private Dictionary<ulong, NetworkPlayerTest> _players = new ();

    public void RegisterAndInitialPlayer(ulong cliendId, NetworkPlayerTest player)
    {
        var isAdd = _players.TryAdd( player.OwnerClientId, player);
    }

    public void UnRegisterPlayer(ulong clientId)
    {
        _players.Remove(clientId);
    }

    public Transform GetSpawnTransform( int temaNo )
    {
        if ( _spawnPoint.Count > temaNo )
        {
            return _spawnPoint[temaNo];
        }

        return transform;
    }

}
