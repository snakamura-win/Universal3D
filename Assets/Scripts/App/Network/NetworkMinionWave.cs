using System.Collections.Generic;
using System.Linq;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

public enum MinionState
{
    Idle = 0,
    Moving,
    Attacking,
    Dead,
};

public struct MinionWaveInitialData : INetworkSerializable
{
    public int TeamId;
    public int LaneId;

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref TeamId);
        serializer.SerializeValue(ref LaneId);
    }
}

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
    public const int MaxMinions = 3;
    public const float AttackRange = 10f; //攻撃・索敵範囲.
    public const float FollowRange = 5f;  // 

    [SerializeField] private GameObject _minionPrefab;
    [SerializeField] private float _moveSpeed = 2.0f;

    [SerializeField]
    private List<MinionBehaviour> _minionBehaviours;

    private readonly NetworkVariable<MinionWaveInitialData> _initialData = new(writePerm: NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<MinionWaveData> _netWaveData = new(writePerm: NetworkVariableWritePermission.Server);
    public MinionWaveData WaveData => _netWaveData.Value;

    private IReadOnlyList<Transform> _lanePath;

    private int _teamId;
    public int TeamId => _teamId;
    private int _laneId;
    public int LaneId => _laneId;

    private MinionBehaviour _leaderMinion;
    
    private NavMeshPath _waveNavMeshPath;
    private int _wavePathCornerIndex;
    private int _lanePathIndex;

    private float _attackTimer = 0f;
    private float _attackInterval = 1f;

    // Serverで生成時に初期化.
    public void SetUpServer(int teamId, int laneId)
    {
        var gController = GameController.Instance;
        var MinionWaveController = gController.MinionWaveController;

        _lanePath = MinionWaveController.GetLane(teamId, laneId);

        // 初期化専用のNetworkVariableの初期化(ここでのみ値を変更します)
        _initialData.Value = new MinionWaveInitialData { TeamId = teamId, LaneId = laneId };

        // waveDataの初期化.
        InitialWaveData();

        // ミニオンのサーバー側初期化.
        for(int i =0; i < MaxMinions; ++i)
        {
            _minionBehaviours[i].InitializeAI(_moveSpeed);
        }
        
        // 陣形とリーダーの初期化
        RefreshFormation();

        // Hostのクライアンとの初期化はここで.
        InitializeClient();
    }

    private void InitialWaveData()
    {
        // SetUpServer内での配置計算例
        float spacing = 2f; // ミニオン間の距離
        Vector3[] offsets = new Vector3[]
        {
            new Vector3(0, 0, 0),               // リーダー（中央先頭）
            new Vector3(0, 0, -spacing),        // 2番目
            new Vector3(0, 0, -2*spacing)       // 3番目
        };

        var waveData = new MinionWaveData();
        for (int i = 0; i < MaxMinions; i++)
        {
            var startPos = _lanePath.First<Transform>().position;
            var endPos = _lanePath.Last<Transform>().position;

            // 目標地点(endPos)への向きを考慮してオフセットを回転させる
            Vector3 direction = (endPos - startPos).normalized;
            Quaternion rotation = Quaternion.LookRotation(direction);
            Vector3 spawnPos = startPos + (rotation * offsets[i]);
            spawnPos.y = startPos.y;

            Debug.Log($"NetworkMinionWave SetUpServer spawnPos[{i}]:{spawnPos}");

            waveData.SetUnit(i, new MinionUnitData { Position = spawnPos, Hp = 100, State = MinionState.Idle, IsDead = false});
        }

         _netWaveData.Value = waveData;
    }

    public override void OnNetworkSpawn()
    {
        // 変数更新時のイベントを購読
        _netWaveData.OnValueChanged += OnWaveDataChanged;
        Debug.Log($"NetworkMinionWave OnNetworkSpawn waveData:{_netWaveData.Value.GetUnitCopy(0).Position}");

        if ( !IsServer )
        {
            InitializeClient();
        }

    }

    public override void OnNetworkDespawn()
    {
        // 変数更新時のイベントを購読
        _netWaveData.OnValueChanged -= OnWaveDataChanged;
        
        var gController = GameController.Instance;
        if (gController != null && IsServer)
        {
            // GameControllerから各種パラメータをセット.
            // Variableの変更がはいります。
            gController.MinionWaveController.UnRegisterMinionWave(this);
        }
    }

    public void InitializeClient()
    {
        _teamId = _initialData.Value.TeamId;
        _laneId = _initialData.Value.LaneId;

        var gController = GameController.Instance;
        if (gController != null && IsServer)
        {
            // GameControllerで登録&SetUpServerが呼ばれVariableに変更がはいる.
            gController.MinionWaveController.RegisterAndInitialMinionWave(this);
        }

        for(int i = 0; i < _minionBehaviours.Count; i++)
        {
            var behaviour = _minionBehaviours[i];
            behaviour.SetUp(this,i);
            // ミニオンのvisual生成.
            var go = Instantiate(_minionPrefab, behaviour.transform);
        }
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
        
        // リーダーが不在、または死亡している場合は再選出
        if (_leaderMinion == null || currentData.GetUnitCopy(_leaderMinion.Index).IsDead)
        {
            RefreshFormation();
        }

        // 索敵と攻撃ロジック
        bool isAttacking = false;
        MinionBehaviour targetEnemy = null;

        if (_leaderMinion != null && !currentData.GetUnitCopy(_leaderMinion.Index).IsDead)
        {
            // リーダーによる索敵
            targetEnemy = FindNearestEnemy(_leaderMinion.transform.position, AttackRange);
            
            if (targetEnemy != null)
            {
                Debug.Log($"FindEnemy hit enemy:{targetEnemy}");
                isAttacking = true;
                
                // 攻撃タイマー更新
                _attackTimer += Time.deltaTime;
                if (_attackTimer >= _attackInterval)
                {
                    _attackTimer = 0f;
                    int damage = UnityEngine.Random.Range(10, 51);
                    targetEnemy.SetDamage(damage);
                    Debug.Log($"SetDamage enemy:{targetEnemy} Hp:{targetEnemy.GetUnitCopy().Hp}");
                }
            }
            else
            {
                // 敵がいない場合はタイマーリセット
                _attackTimer = 0f;
            }
        }

        // リーダーの移動目標地点を算出 (攻撃中は移動しない)
        Vector3 leaderTargetPos = Vector3.zero;
        bool leaderIsMoving = false;
        if (!isAttacking && _leaderMinion != null && !currentData.GetUnitCopy(_leaderMinion.Index).IsDead)
        {
            UpdateWavePathLogic(_leaderMinion.transform.position, out leaderTargetPos, out leaderIsMoving);
            _leaderMinion.SetLeaderMoveTarget(leaderTargetPos, !leaderIsMoving);
        }

        bool changed = false;
        bool allFinished = true; // 全員到着フラグ

        for (int i = 0; i < _minionBehaviours.Count; i++)
        {
            var behaviour = _minionBehaviours[i];
            var unitData = currentData.GetUnitCopy(i);

            if (unitData.IsDead) continue;

            // 状態の更新
            if (isAttacking)
            {
                unitData.State = MinionState.Attacking; // Attacking
            }
            else
            {
                // 攻撃対象がいなくなった、またはリーダー交代などで攻撃中断の場合はIdleに戻す
                if (unitData.State == MinionState.Attacking)
                {
                    unitData.State = MinionState.Idle;
                }
            }

            // 1. 個別のAIロジックを実行 (攻撃中は移動ロジックをスキップ)
            if (!isAttacking)
            {
                behaviour.OnUpdateAI(ref unitData); 
            }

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

    // 索敵ロジック
    private MinionBehaviour FindNearestEnemy(Vector3 center, float range)
    {
        var enemyWaves = GameController.Instance.MinionWaveController.GetEnemyTeamMinionWaves(TeamId);
        if (enemyWaves == null) return null;

        MinionBehaviour nearest = null;
        float minSqrDist = range * range;

        foreach (var wave in enemyWaves)
        {
            if (wave == null || !wave.IsSpawned) continue;

            // 各Waveの生存ミニオンをチェック
            for (int i = 0; i < MaxMinions; i++)
            {
                var unitData = wave.WaveData.GetUnitCopy(i);
                if (unitData.IsDead) continue;

                // 距離チェック
                float sqrDist = Vector3.SqrMagnitude(unitData.Position - center);
                if (sqrDist < minSqrDist)
                {
                    minSqrDist = sqrDist;
                    nearest = wave.GetMinionBehaviour(i);
                }
            }
        }

        return nearest;
    }

    // 外部からダメージを適用するためのメソッド
    public void ApplyDamage(int index, int damage)
    {
        if (!IsServer) return;

        // 最新のデータを取得して更新する
        var data = _netWaveData.Value;
        var unit = data.GetUnitCopy(index);
        
        if (unit.IsDead) return;

        unit.Hp -= damage;
        if (unit.Hp <= 0)
        {
            unit.Hp = 0;
            unit.IsDead = true;
        }

        data.SetUnit(index, unit);
        _netWaveData.Value = data;
    }

    public MinionBehaviour GetMinionBehaviour(int index)
    {
        if (index >= 0 && index < _minionBehaviours.Count)
        {
            return _minionBehaviours[index];
        }
        return null;
    }

    // Wave全体の経路進行ロジック
    private void UpdateWavePathLogic(Vector3 currentLeaderPos, out Vector3 targetPos, out bool isMoving)
    {
        targetPos = currentLeaderPos;
        isMoving = false;

        if (_lanePath == null || _lanePath.Count == 0) return;
        
        // 最終目的地を超えている場合
        if (_lanePathIndex >= _lanePath.Count) return;

        // 経路が未計算、または無効な場合は計算する
        if (_waveNavMeshPath == null || _waveNavMeshPath.status != NavMeshPathStatus.PathComplete || _waveNavMeshPath.corners.Length == 0)
        {
            CalculatePathToNextWaypoint(currentLeaderPos);
            if (_waveNavMeshPath.status != NavMeshPathStatus.PathComplete) return;
        }

        // 現在目指すべきコーナーを取得
        // corners[0]は通常スタート地点なので、corners[1]以降を目指す
        Vector3 currentTargetCorner = _waveNavMeshPath.corners[_wavePathCornerIndex];
        
        // コーナーに到達したか判定
        if (Vector3.Distance(currentLeaderPos, currentTargetCorner) < 0.5f)
        {
            _wavePathCornerIndex++;
            
            // パスの終端（＝現在のLanePathターゲット）に到達したか
            if (_wavePathCornerIndex >= _waveNavMeshPath.corners.Length)
            {
                _lanePathIndex++;
                if (_lanePathIndex < _lanePath.Count)
                {
                    // 次のウェイポイントへ経路再計算
                    CalculatePathToNextWaypoint(currentLeaderPos);
                    // 計算直後はコーナーインデックスをリセット済み
                    if (_waveNavMeshPath.corners.Length > 0)
                    {
                        targetPos = _waveNavMeshPath.corners[_wavePathCornerIndex];
                        isMoving = true;
                    }
                }
                else
                {
                    // 全行程終了
                    isMoving = false;
                }
            }
            else
            {
                targetPos = _waveNavMeshPath.corners[_wavePathCornerIndex];
                isMoving = true;
            }
        }
        else
        {
            targetPos = currentTargetCorner;
            isMoving = true;
        }
    }

    private void CalculatePathToNextWaypoint(Vector3 startPos)
    {
        if (_lanePathIndex >= _lanePath.Count) return;

        if (_waveNavMeshPath == null) _waveNavMeshPath = new NavMeshPath();

        NavMesh.CalculatePath(startPos, _lanePath[_lanePathIndex].position, NavMesh.AllAreas, _waveNavMeshPath);

        // コーナーインデックスのリセット
        // corners[0]は現在地(startPos)に近い場所になるため、移動先は1から
        _wavePathCornerIndex = 1;
        
        // パスが短すぎる（すでにゴール上など）場合のガード
        if (_wavePathCornerIndex >= _waveNavMeshPath.corners.Length) _wavePathCornerIndex = 0;
    }

    // 陣形と役割の再構築
    private void RefreshFormation()
    {
        _leaderMinion = null;
        
        // 生存しているミニオンを抽出
        var aliveMinions = new List<MinionBehaviour>();
        for(int i = 0; i < _minionBehaviours.Count; i++)
        {
            if (!_netWaveData.Value.GetUnitCopy(i).IsDead)
            {
                aliveMinions.Add(_minionBehaviours[i]);
            }
        }

        if (aliveMinions.Count == 0) return;

        // リーダーが変わる可能性があるため、経路を再計算させる
        _waveNavMeshPath = null;

        // 先頭をリーダーに設定
        _leaderMinion = aliveMinions[0];
        _leaderMinion.SetRole(true, null, Vector3.zero);

        // 残りをフォロワーに設定
        for(int i = 1; i < aliveMinions.Count; i++)
        {
            float spacing = 2.0f;
            // 単純に後ろへ並べるオフセット (必要に応じてV字などに変更可)
            Vector3 offset = new Vector3(0, 0, -spacing * i);
            aliveMinions[i].SetRole(false, _leaderMinion, offset);
        }
    }
}