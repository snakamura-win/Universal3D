using Unity.Netcode;
using UnityEngine;

public struct MinionUnitData : INetworkSerializable
{
    // Fixed fields for max 6 minions to avoid dynamic array serialization issues
    public Vector3 Position;
    public int Hp;

    public bool IsLeader;

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Position);
        serializer.SerializeValue(ref Hp);
        serializer.SerializeValue(ref IsLeader);
    }
}

public class MinionBehaviour : MonoBehaviour
{
    private int _index;
    private NetworkMinionWave _networkMinionWave;
    private MinionUnitData MinionUnitData => _networkMinionWave.WaveData.GetUnitCopy(_index);
    public Vector3 ServerPosition => MinionUnitData.Position;
    public int HP => MinionUnitData.Hp;
    public bool IsLeader => MinionUnitData.IsLeader;
    private Vector3 _smoothDampVelocity;
    
    public void SetUp( NetworkMinionWave networkMinionWave, int index )
    {
        _networkMinionWave = networkMinionWave;
        _index = index;
    }

    public void SetPosition( Vector3 position )
    {
        var unitData = MinionUnitData;
        unitData.Position = position;
        _networkMinionWave.WaveData.SetUnit(_index, unitData);
    }
    
    public void SetHP( int hp )
    {
        var unitData = MinionUnitData;
        unitData.Hp = hp;
        _networkMinionWave.WaveData.SetUnit(_index, unitData);
    }

    public void SetLeader( bool isLeader )
    {
        var unitData = MinionUnitData;
        unitData.IsLeader = isLeader;
        _networkMinionWave.WaveData.SetUnit(_index, unitData);
    }

    public void UpdateClient( float smoothTime)
    {
        // ミニオンをサーバーから受け取った位置に補完する.
        transform.position = Vector3.SmoothDamp(
            transform.position,
            ServerPosition,
            ref _smoothDampVelocity,
            smoothTime
        );
    }
}
