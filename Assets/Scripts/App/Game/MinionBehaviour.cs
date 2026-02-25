using UnityEngine;

public enum MinionServerState
{
    Initial = 0,
    Moving = 1,
    Attack = 2,
    Dead = 3
};

public class MinionBehaviour : MonoBehaviour
{
    private int _hp;
    public int HP => _hp;
    
    private MinionServerState _state;
    public MinionServerState State => _state;

    private bool _isLeader;
    public bool IsLeader => _isLeader;

    private NetworkMinionWave _networkMinionWave;

    public void SetUp( NetworkMinionWave networkMinionWave, bool isLeader )
    {
        _networkMinionWave = networkMinionWave;
        _isLeader = isLeader;
    }

    // Update is called once per frame
    void Update()
    {
        
    }
}
