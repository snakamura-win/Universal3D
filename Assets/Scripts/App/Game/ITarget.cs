using UnityEngine;
using Unity.Netcode;
using System;

public struct NetworkTargetData : INetworkSerializable, IEquatable<NetworkTargetData>
{
    public ulong NetworkObjectId;
    public int TargetIndex; // -1: Root Object (Player), >=0: Sub Object (Minion)

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref NetworkObjectId);
        serializer.SerializeValue(ref TargetIndex);
    }

    public bool Equals(NetworkTargetData other)
    {
        return NetworkObjectId == other.NetworkObjectId && TargetIndex == other.TargetIndex;
    }
}

public interface ITarget
{
    Transform transform { get; }
    bool IsDead { get; }
    void SetDamage(int damage);
    NetworkTargetData GetTargetData();
}