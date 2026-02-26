using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;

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
    [SerializeField] private float _moveSpeed = 2.0f;

    public const int MaxMinions = 3;

    private readonly NetworkVariable<MinionWaveData> _netWaveData = new(writePerm: NetworkVariableWritePermission.Server);
    public MinionWaveData WaveData => _netWaveData.Value;

    private IReadOnlyList<Transform> _lanePath;

    private int _teamId;
    public int TeamId => _teamId;
    private int _laneId;
    public int LaneId => _laneId;

    private Vector3 _endPos;

    // 個体Behaviourの参照リスト
    private List<MinionBehaviour> _minionBehaviours = new();

    // Serverで生成時に初期化.
    public void SetUpServer(IReadOnlyList<Transform> lanePath)
    {
        if (!IsServer) return;

        _lanePath = lanePath;

        // SetUpServer内での配置計算例
        float spacing = 2f; // ミニオン間の距離
        Vector3[] offsets = new Vector3[]
        {
            new Vector3(0, 0, 0),               // リーダー（中央先頭）
            new Vector3(0, 0, -spacing),        // 2番目
            new Vector3(0, 0, -2*spacing)       // 3番目
        };

        var initialData = new MinionWaveData();
        for (int i = 0; i < MaxMinions; i++)
        {
            var startPos = _lanePath.First<Transform>().position;
            var endPos = _lanePath.Last<Transform>().position;

            // 目標地点(endPos)への向きを考慮してオフセットを回転させる
            Vector3 direction = (endPos - startPos).normalized;
            Quaternion rotation = Quaternion.LookRotation(direction);
            Vector3 spawnPos = startPos + (rotation * offsets[i]);
            spawnPos.y = startPos.y;

            _endPos = endPos;

            Debug.Log($"NetworkMinionWave SetUpServer spawnPos[{i}]:{spawnPos}");

            initialData.SetUnit(i, new MinionUnitData { Position = spawnPos, Hp = 100 });
        }
        _netWaveData.Value = initialData;
    }

    public override void OnNetworkSpawn()
    {
        // 変数更新時のイベントを購読
        _netWaveData.OnValueChanged += OnWaveDataChanged;
        _netWaveData.OnValueChanged += OnFirstDataChanged;
        Debug.Log($"NetworkMinionWave OnNetworkSpawn waveData:{_netWaveData.Value.GetUnitCopy(0).Position}");

    }

    public override void OnNetworkDespawn()
    {
        // 変数更新時のイベントを購読
        _netWaveData.OnValueChanged -= OnWaveDataChanged;
        _netWaveData.OnValueChanged -= OnFirstDataChanged;
        
        var gController = GameController.Instance;
        if (gController != null && IsServer)
        {
            // GameControllerから各種パラメータをセット.
            // Variableの変更がはいります。
            gController.MinionWaveController.UnRegisterMinionWave(this);
        }
    }

    private void OnFirstDataChanged(MinionWaveData oldData, MinionWaveData newData)
    {
        // 初回同期対応.
        for (int i = 0; i < MaxMinions; i++)
        {
            var go = Instantiate(_minionPrefab, transform);
            var behaviour = go.AddComponent<MinionBehaviour>();
            behaviour.SetUp(this, i);
            _minionBehaviours.Add(behaviour);

            Debug.Log($"NetworkMinionWave OnFirstDataChanged spawnPos[{i}]:{newData.GetUnitCopy(i).Position}");

            if ( IsServer )
            {
                // 各個体に初期目標パスを与える
                behaviour.InitializeAI(_lanePath, _moveSpeed);
            }
        }

        _netWaveData.OnValueChanged -= OnFirstDataChanged;
    }

    private void OnWaveDataChanged(MinionWaveData oldData, MinionWaveData newData)
    {
        // パラメータの同期が走ったときによばれる.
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

    // 経路補正 (Server -> OtherClient)
    [Rpc(SendTo.Everyone, Delivery = RpcDelivery.Reliable)]
    public void InitializeClientRpc(int teamId, int laneId)
    {
        _teamId = teamId;
        _laneId = laneId;

        var gController = GameController.Instance;
        if (gController != null && IsServer)
        {
            // GameControllerで登録&SetUpServerが呼ばれVariableに変更がはいる.
            gController.MinionWaveController.RegisterAndInitialMinionWave(this);
        }
    }

    // 経路補正 (Client -> Server)
    [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
    public void ReadyClientRpc(RpcParams rpcParams = default)
    {
        // クライアント側で準備できたらサーバーへ通知.
    }
}