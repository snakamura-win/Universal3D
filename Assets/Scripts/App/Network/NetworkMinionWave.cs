using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

public struct MinionWaveData : INetworkSerializable
{
    // Fixed fields for max 6 minions to avoid dynamic array serialization issues
    private MinionUnitData Unit0, Unit1, Unit2;

    public MinionUnitData GetUnitCopy(int index)
    {
        switch (index)
        {
            case 0: return Unit0;
            case 1: return Unit1;
            case 2: return Unit2;
            default : throw new System.IndexOutOfRangeException();
        }
    }

    public void SetUnit(int index, MinionUnitData unit)
    {
        switch (index)
        {
            case 0: Unit0 = unit; break;
            case 1: Unit1 = unit; break;
            case 2: Unit2 = unit; break;
        }
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Unit0);
        serializer.SerializeValue(ref Unit1);
        serializer.SerializeValue(ref Unit2);
    }
}

public class NetworkMinionWave : NetworkBehaviour
{
    [SerializeField] private GameObject _minionPrefab;
    [SerializeField] private float _moveSpeed = 3.5f;

    private const int MaxMinions = 3;
    private readonly NetworkVariable<MinionWaveData> _netWaveData = new(writePerm: NetworkVariableWritePermission.Server);
    public MinionWaveData WaveData => _netWaveData.Value;

    // 個体Behaviourの参照リスト
    private List<MinionBehaviour> _minionBehaviours = new();

    public override void OnNetworkSpawn()
    {
        for (int i = 0; i < MaxMinions; i++)
        {
            var go = Instantiate(_minionPrefab, transform);
            var behaviour = go.AddComponent<MinionBehaviour>();
            behaviour.SetUp(this, i);
            _minionBehaviours.Add(behaviour);
        }
    }

    public void SetUpServer(Vector3 startPos, Vector3 endPos)
    {
        if (!IsServer) return;

        var initialData = new MinionWaveData();
        for (int i = 0; i < MaxMinions; i++)
        {
            Vector3 spawnPos = startPos + (Random.insideUnitSphere * 2f);
            spawnPos.y = startPos.y;

            // 各個体に初期目標パスを与える
            _minionBehaviours[i].InitializeAI(spawnPos, endPos, _moveSpeed);

            initialData.SetUnit(i, new MinionUnitData { Position = spawnPos, Hp = 100 });
        }
        _netWaveData.Value = initialData;
    }

    private void Update()
    {
        if (IsServer) UpdateServerTick();
    }

    private void UpdateServerTick()
    {
        var currentData = _netWaveData.Value;
        bool changed = false;
        bool allFinished = true; // 全員到着フラグ

        for (int i = 0; i < _minionBehaviours.Count; i++)
        {
            var behaviour = _minionBehaviours[i];
            var unitData = currentData.GetUnitCopy(i);

            if (unitData.IsDead) continue;

            // 1. 個別のAIロジックを実行
            behaviour.OnUpdateAI(ref unitData); 

            // 2. 個別の到着判定を確認 (Behaviour側にプロパティを追加)
            if (!behaviour.HasReachedDestination) 
            {
                allFinished = false; 
            }

            // 3. データ反映
            currentData.SetUnit(i, unitData);
            changed = true;
        }

        if (changed) _netWaveData.Value = currentData;

        // 全員が目的地に到着（または死亡）していたら部隊を削除
        if (allFinished)
        {
            // Netcodeのルールに基づき、サーバー側でDespawnを実行
            GetComponent<NetworkObject>().Despawn();
        }
    }
}