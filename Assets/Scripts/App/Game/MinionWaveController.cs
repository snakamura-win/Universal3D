using System.Collections.Generic;
using System.Linq;
using Unity.Services.Matchmaker.Models;
using Unity.VisualScripting;
using UnityEngine;

public class MinionWaveController : MonoBehaviour
{
    private IReadOnlyList<Transform> TopLane => GameController.Instance.TopLane;
    private IReadOnlyList<Transform> MiddleLane => GameController.Instance.MiddleLane;
    private IReadOnlyList<Transform> BottomLane => GameController.Instance.BottomLane;

    public IReadOnlyList<Transform> GetLane(int taam, int laneId)
    {
        var list = TopLane;
        switch (laneId)
        {
            case 0: list = TopLane; break;
            case 1: list = MiddleLane; break;
            case 2: list = BottomLane; break;
            default: return null;
        }

        if (taam==1)
        {
            list = list.Reverse().ToList();
        }
        return list;
    }

    private float _timer = 20f;
    private float MinionWaveInterval = 30f;

    private Dictionary<ulong, NetworkMinionWave> _minionWaves = new ();

    public void RegisterAndInitialMinionWave(NetworkMinionWave minionWave)
    {
        var isAdd = _minionWaves.TryAdd( minionWave.NetworkObjectId, minionWave);

        // ミニオンにレーンを割り当てる.
        var teamId = minionWave.TeamId;
        var laneId = minionWave.LaneId;

        var gnController = GameNetworkController.Instance;
        if (gnController.IsServer )
        {
            // レーンの決定.
            var laneList = GetLane(teamId, laneId);
            minionWave.SetUpServer(laneList);
        }
    }

    public void UnRegisterMinionWave(NetworkMinionWave minionWave)
    {
        _minionWaves.Remove(minionWave.NetworkObjectId);
    }

    public void Update()
    {
        var gameController = GameController.Instance;
        var nmController = GameNetworkController.Instance;

        if (!nmController.IsServer) return;

        _timer += Time.deltaTime;
        if ( _timer > MinionWaveInterval )
        {
            // 各レーンのミニオンを生成.
            Debug.Log($"SpawnMinionWave timer:{_timer} now:{Time.time}");
            for(int i = 0; i < 2; ++i ) // team
            {
                for(int j = 0; j < 3; ++j ) // lane
                {
                    gameController.SpawnMinionWave(i,j);
                }
            }
            
            _timer = 0;
        }
    }
    
}
