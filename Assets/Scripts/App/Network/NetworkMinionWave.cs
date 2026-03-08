using System.Collections.Generic;
using System.Linq;
using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

public enum MinionState
{
    InValid = 0,
    Idle,
    Moving,
    MovingAttackPosition,
    Attacking,
    Dead,
};

public struct MinionWaveInitialData : INetworkSerializable, IEquatable<MinionWaveInitialData>
{
    private byte TeamId;
    public GameConfig.Team Team => (GameConfig.Team)TeamId;

    public byte LaneId;
    public GameConfig.Lane Lane => (GameConfig.Lane)LaneId;

    public MinionWaveInitialData( GameConfig.Team Team, GameConfig.Lane Lane)
    {
        TeamId = (byte)Team;
        LaneId = (byte)Lane;
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref TeamId);
        serializer.SerializeValue(ref LaneId);
    }

    public bool Equals(MinionWaveInitialData other)
    {
        return TeamId == other.TeamId && LaneId == other.LaneId;
    }

    public bool InValid()
    {
        // Teamだけのチェックで簡易チェック.
        return (Team==GameConfig.Team.Team_InValid);
    }
}

// 1部隊のミニオンを一つの塊として同期させる.
public struct MinionWaveData : INetworkSerializable, IEquatable<MinionWaveData>
{
    public float ServerTime;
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
        serializer.SerializeValue(ref ServerTime);
        serializer.SerializeValue(ref Unit0);
        serializer.SerializeValue(ref Unit1);
        serializer.SerializeValue(ref Unit2);
    }

    // 送るごとにServerTimeは更新するのでServerTimeのみでEquals判定.
    public bool Equals(MinionWaveData other)
    {
        return ServerTime == other.ServerTime;
    }

    public bool InValid()
    {
        return (Unit0.State == MinionState.InValid);
    }
}

public class NetworkMinionWave : NetworkBehaviour
{
    public const int MaxMinions = 3;

    public const float SearchRange = 5f; // 敵を見つける範囲
    public const float AttackRange = 3f;  // この範囲内に入ったら攻撃を開始する距離

    [SerializeField] private GameObject _minionPrefab;
    [SerializeField] private float _moveSpeed = 1.0f;

    [SerializeField]
    private List<MinionBehaviour> _minionBehaviours;

    private readonly NetworkVariable<MinionWaveInitialData> _initialData = new(writePerm: NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<MinionWaveData> _netWaveData = new(writePerm: NetworkVariableWritePermission.Server);
    public MinionWaveData WaveData => _netWaveData.Value;

    private IReadOnlyList<Transform> _lanePath;

    private GameConfig.Team _team;
    public GameConfig.Team Team => _team;
    private GameConfig.Lane _lane;
    public GameConfig.Lane Lane => _lane;

    private MinionBehaviour _leaderMinion;
    
    private NavMeshPath _waveNavMeshPath;
    private int _wavePathCornerIndex;
    private int _lanePathIndex;

    // サーバーサイドキャッシュと同期設定
    private MinionWaveData _serverCacheWaveData;
    private float _serverSyncTimer;
    private const float ServerSyncInterval = 0.05f; // 1秒間に20回同期(50msec間隔.)
    private bool _forceSync; // 即時同期フラグ

    // Serverで生成時に初期化.
    public void SetUpServer(GameConfig.Team team, GameConfig.Lane lane)
    {
        Debug.Log($"InitialWaveData team:{team} lane:{lane}");
        var gController = GameController.Instance;
        var MinionWaveController = gController.MinionWaveController;

        _lanePath = MinionWaveController.GetLane(team, lane);

        // 初期化専用のNetworkVariableの初期化(ここでのみ値を変更します)
        _initialData.Value = new MinionWaveInitialData(team, lane);

        Debug.Log($"InitialWaveData team:{team} lane:{lane}");
        // waveDataの初期化.
        InitialWaveData();

        // サーバーキャッシュを初期化
        _serverCacheWaveData = _netWaveData.Value;

        // ミニオンのサーバー側初期化.
        for(int i =0; i < MaxMinions; ++i)
        {
            _minionBehaviours[i].InitializeAI(_moveSpeed);
        }
        
        // 陣形とリーダーの初期化
        RefreshFormation();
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

            Debug.Log($"minion[{i}]:spawnPos team:{Team} lane:{Lane}");
            waveData.SetUnit(i, new MinionUnitData(spawnPos, 100, MinionState.Idle));
        }
        waveData.ServerTime = NetworkManager.Singleton.ServerTime.TimeAsFloat;
        _netWaveData.Value = waveData;
    }

    public override void OnNetworkSpawn()
    {
        // Spawn時にすでにNetworkVariableがセットせれているかをチェック.
        if ( _initialData.Value.InValid() || _netWaveData.Value.InValid())
        {
            // まだセットされていないようであれば購読する.
            _initialData.OnValueChanged += OnInitialDataChanged;
            _netWaveData.OnValueChanged += OnInitialDataChanged;
        }
        else
        {
            Debug.Log("OnNetworkSpawn.InitializeClient");
            // すでにセットされていれば初期化処理へ.
            InitializeClient();
        }

        // 変数更新時のイベントを購読
        _netWaveData.OnValueChanged += OnWaveDataChanged;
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
        if (_team != GameConfig.Team.Team_InValid )
        {
            // すでに初期データがセットされていたらなにもしない.
            return;
        }

        Debug.Log($"InitializeClient");

        _team = _initialData.Value.Team;
        _lane = _initialData.Value.Lane;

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

            // 2Pカラーの割当.
            if(Team == GameConfig.Team.Team_B)
            {
                var minionColor = go.GetComponent<MinionColor>();
                if ( minionColor != null )
                {
                    minionColor.ChangeTeam2Color();
                }
            }
        }

        Debug.Log($"InitializeClient team:{Team} lane:{Lane}");
    }

    private void OnInitialDataChanged<T>( T oldData, T newData)
    {
        if( !_initialData.Value.InValid() && !_netWaveData.Value.InValid() )
        {
            InitializeClient();

            // 初期購読がおわったので監視をはずす.
            _initialData.OnValueChanged -= OnInitialDataChanged;
            _netWaveData.OnValueChanged -= OnInitialDataChanged;
        }
    }

    private void OnWaveDataChanged(MinionWaveData oldData, MinionWaveData newData)
    {
        // 各ミニオンへデータの変化を通知する
        for (int i = 0; i < MaxMinions; i++)
        {
            _minionBehaviours[i].OnSynchronizeData(oldData.GetUnitCopy(i), newData.GetUnitCopy(i), newData.ServerTime);
        }
    }

    private void Update()
    {
        if (IsServer) UpdateServerTick();
    }

    private void UpdateServerTick()
    {
        // サーバー側の処理はキャッシュに対して行う
        var currentData = _serverCacheWaveData;
        
        // リーダーが不在、または死亡している場合は再選出
        if (_leaderMinion == null || currentData.GetUnitCopy(_leaderMinion.Index).IsDead)
        {
            RefreshFormation();
        }

        // 索敵と攻撃ロジック
        ITarget targetEnemy = null;

        if (_leaderMinion != null && !currentData.GetUnitCopy(_leaderMinion.Index).IsDead)
        {
            // リーダーによる索敵
            targetEnemy = FindNearestEnemy(_leaderMinion.transform.position, SearchRange);
        }

        bool isEngaging = targetEnemy != null;

        // リーダーの移動目標地点を算出 (攻撃中は移動しない)
        if (!isEngaging && _leaderMinion != null && !currentData.GetUnitCopy(_leaderMinion.Index).IsDead)
        {
            UpdateWavePathLogic(_leaderMinion.transform.position, out var leaderTargetPos, out var leaderIsMoving);
            _leaderMinion.SetLeaderMoveTarget(leaderTargetPos, !leaderIsMoving);
        }

        bool allFinished = true; // 全員到着フラグ

        for (int i = 0; i < MaxMinions; i++)
        {
            var behaviour = _minionBehaviours[i];
            var unitData = currentData.GetUnitCopy(i);

            if (unitData.IsDead) continue;

            // 個別のAIロジックを実行。引数で索敵結果を渡す
            behaviour.OnUpdateAI(ref unitData, targetEnemy);

            // 2. 個別の到着判定を確認 (Behaviour側にプロパティを追加)
            if (!behaviour.HasReachedDestination) 
            {
                allFinished = false; 
            }

            // 3. データ反映
            currentData.SetUnit(i, unitData);
        }

        // 変更をキャッシュに書き戻す
        _serverCacheWaveData = currentData;

        // 全員が目的地に到着（または死亡）していたら部隊を削除
        if (allFinished)
        {
            // Netcodeのルールに基づき、サーバー側でDespawnを実行
            GetComponent<NetworkObject>().Despawn();
            return; // Despawn後は何もしない
        }

        // --- 定期的なネットワーク同期 ---
        _serverSyncTimer += Time.unscaledDeltaTime;
        if (_forceSync || _serverSyncTimer >= ServerSyncInterval)
        {
            while(_serverSyncTimer >= ServerSyncInterval)
            {
                _serverSyncTimer -= ServerSyncInterval;
                if ( _serverSyncTimer < 0f )
                {
                    _serverSyncTimer = 0f;
                }
            }
  
            _forceSync = false;
            // NetworkVariableは内部で値の変更をチェックし、変更があった場合のみ送信します。
            // そのため、ここでの明示的な比較は不要です。
            _serverCacheWaveData.ServerTime = NetworkManager.Singleton.ServerTime.TimeAsFloat;
            _netWaveData.Value = _serverCacheWaveData;
        }
    }

    // 索敵ロジック
    private ITarget FindNearestEnemy(Vector3 center, float range)
    {
        var enemyWaves = GameController.Instance.MinionWaveController.GetEnemyTeamMinionWaves(Team);

        ITarget nearest = null;
        float minSqrDist = range * range;

        // 1. 敵ミニオンの検索
        if (enemyWaves != null)
        {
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
        }

        // 開発時に一人接続するときは敵プレイヤーいない。
        if ( NetworkConfig.MatchingHostPlayerMax >= 2 )
        {
            // 2. 敵プレイヤーの検索
            var enemyPlayers = GameController.Instance.GetEnemyTeamPlayers(Team);
            if (enemyPlayers != null)
            {
                foreach (var player in enemyPlayers)
                {
                    if (player == null || !player.IsSpawned || player.IsDead) continue;

                    float sqrDist = Vector3.SqrMagnitude(player.transform.position - center);
                    if (sqrDist < minSqrDist)
                    {
                        minSqrDist = sqrDist;
                        nearest = player;
                    }
                }
            }
        }

        return nearest;
    }

    // 外部からダメージを適用するためのメソッド
    public void ApplyDamage(int index, int damage)
    {
        if (!IsServer) return;

        // キャッシュデータを取得して更新する
        var data = _serverCacheWaveData;
        var unit = data.GetUnitCopy(index);
        
        if (unit.IsDead) return;

        unit.Hp -= damage;
        if (unit.Hp <= 0)
        {
            unit.Hp = 0;
            unit.State = MinionState.Dead;
            _forceSync = true;
        }

        data.SetUnit(index, unit);
        _serverCacheWaveData = data;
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