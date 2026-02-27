using System.Collections.Generic;
using System.Linq;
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
    private int GetEnemyTeamId(int teamId) => (teamId + 1) % 2;

    private Dictionary<ulong, NetworkMinionWave> _minionWaves = new ();
    private Dictionary<int, List<NetworkMinionWave>> _minionTeams = new ();
    public IReadOnlyList<NetworkMinionWave> GetMinionWaves(int teamId) 
    {
        if (_minionTeams.TryGetValue(teamId, out var list)) return list;
        return System.Array.Empty<NetworkMinionWave>();
    }
    public IReadOnlyList<NetworkMinionWave> GetAllyTeamWaves(int teamId) => _minionTeams[teamId];
    public IReadOnlyList<NetworkMinionWave> GetEnemyTeamMinionWaves(int teamId) => _minionTeams[GetEnemyTeamId(teamId)];

    public void RegisterAndInitialMinionWave(NetworkMinionWave minionWave)
    {
        _minionWaves.TryAdd( minionWave.NetworkObjectId, minionWave);

        if(_minionTeams.TryGetValue(minionWave.TeamId, out var list))
        {
            if (list.Contains<NetworkMinionWave>(minionWave) ) return;
            list.Add(minionWave);
        }
        else
        {
            _minionTeams.Add(minionWave.TeamId, new List<NetworkMinionWave>());
            _minionTeams[minionWave.TeamId].Add(minionWave);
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
