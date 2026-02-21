using System;
using System.Collections.Generic;
using UnityEngine;
public class GameController : MonoSingleton<GameController>
{
    [SerializeField]
    private GameNetworkController _networkController;

    [SerializeField]
    private List<Material> _playerMat = new ();    

    private Dictionary<ulong, NetworkPlayerTest> _players = new ();

    public void RegisterAndInitialPlayer(ulong cliendId, NetworkPlayerTest player)
    {
        var isAdd = _players.TryAdd( player.OwnerClientId, player);
    }

    public void UnRegisterPlayer(ulong clientId)
    {
        _players.Remove(clientId);
    }

}
