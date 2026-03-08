using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

public class MinionWaveController : MonoBehaviour
{
    private IReadOnlyList<Transform> TopLane => GameController.Instance.TopLane;
    private IReadOnlyList<Transform> MiddleLane => GameController.Instance.MiddleLane;
    private IReadOnlyList<Transform> BottomLane => GameController.Instance.BottomLane;

    public IReadOnlyList<Transform> GetLane(GameConfig.Team taam, GameConfig.Lane lane)
    {
        var list = TopLane;
        switch (lane)
        {
            case GameConfig.Lane.Lane_Top: list = TopLane; break;
            case GameConfig.Lane.Lane_Middle: list = MiddleLane; break;
            case GameConfig.Lane.Lane_Bottom: list = BottomLane; break;
            default: return null;
        }

        if (taam==GameConfig.Team.Team_A)
        {
            list = list.Reverse().ToList();
        }
        return list;
    }

    private float _timer = 20f;
    private float MinionWaveInterval = 30f;
    private GameConfig.Team GetEnemyTeam(GameConfig.Team team)
    {
        if (team == GameConfig.Team.Team_A )
        {
            return GameConfig.Team.Team_B;
        }
        else
        {
            return GameConfig.Team.Team_A;
        }
    }

    private Dictionary<ulong, NetworkMinionWave> _minionWaves = new ();
    private Dictionary<GameConfig.Team, List<NetworkMinionWave>> _minionTeams = new ();
    public IReadOnlyList<NetworkMinionWave> GetMinionWaves(GameConfig.Team team) 
    {
        if (_minionTeams.TryGetValue(team, out var list)) return list;
        return System.Array.Empty<NetworkMinionWave>();
    }
    public IReadOnlyList<NetworkMinionWave> GetAllyTeamWaves(GameConfig.Team team) => _minionTeams[team];
    public IReadOnlyList<NetworkMinionWave> GetEnemyTeamMinionWaves(GameConfig.Team team) => _minionTeams[GetEnemyTeam(team)];

    public void RegisterAndInitialMinionWave(NetworkMinionWave minionWave)
    {
        _minionWaves.TryAdd( minionWave.NetworkObjectId, minionWave);

        if(_minionTeams.TryGetValue(minionWave.Team, out var list))
        {
            if (list.Contains<NetworkMinionWave>(minionWave) ) return;
            list.Add(minionWave);
        }
        else
        {
            _minionTeams.Add(minionWave.Team, new List<NetworkMinionWave>());
            _minionTeams[minionWave.Team].Add(minionWave);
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
                    gameController.SpawnMinionWave(
                        (GameConfig.Team)(i+GameConfig.Team.Team_A),
                        (GameConfig.Lane)(j+GameConfig.Lane.Lane_Top));
                }
            }
            
            _timer = 0;
        }
    }
    
}
