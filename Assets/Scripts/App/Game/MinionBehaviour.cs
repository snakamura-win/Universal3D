using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using System.Collections.Generic;
using System;

[System.Serializable]
public struct MinionUnitData : INetworkSerializable, IEquatable<MinionUnitData>
{
    public Vector3 Position;
    public int Hp;

    private byte _state;
    public MinionState State
    {
        get{
            return (MinionState)_state;
        }
        set{
            _state = (byte)value;
        }
    }

    public MinionUnitData( Vector3 position, int hp, MinionState state)
    {
        Position = position;
        Hp = hp;
        _state = (byte)state;
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Position);
        serializer.SerializeValue(ref Hp);
        serializer.SerializeValue(ref _state);
    }

    public bool Equals(MinionUnitData other)
    {
        return Position == other.Position &&
               Hp == other.Hp &&
               _state == other._state;
    }

    public bool IsDead => State == MinionState.Dead;
}

public class MinionBehaviour : MonoBehaviour, ITarget
{
    private int _index;
    public int Index => _index;
    private NetworkMinionWave _parent;
    public MinionUnitData GetUnitCopy() => _parent.WaveData.GetUnitCopy(_index);

    private Vector3 _lastPosition;

    private struct StateSnapshot
    {
        public MinionUnitData UnitData;
        public float ServerTime;
    }
    private readonly List<StateSnapshot> _snapshots = new();

    // サーバーサイドAI用変数
    private Vector3 _targetPos;
    private float _speed;
    
    private bool _isLeader;
    private MinionBehaviour _leaderMinion;
    private Vector3 _formationOffset;
    public Vector3 TargetPosition => _targetPos;
    
    // 攻撃用
    private NavMeshPath _attackPath;
    private int _attackPathCornerIndex;
    private ITarget _currentAttackTarget;
    private Vector3 _attackDestination;
    private float _attackTimer;
    private const float AttackInterval = 1.0f;
    private const float RotationSpeed = 10f;

    // HPバー.
    private HPBarUI _hpUi;

    public void SetUp(NetworkMinionWave parent, int index)
    {
        _parent = parent;
        _index = index;
        _attackPath = new NavMeshPath();

        // 生成時に初期位置をセット.
        transform.position = GetUnitCopy().Position;
        _lastPosition = transform.position;

        // HPバーと連結.
        var hpBarMananger = HPBarManager.Instance;
        if( hpBarMananger != null )
        {
            _hpUi = hpBarMananger.GetHPBar(transform, new Vector3(0f,1.5f,0f));
        }

        // 初期スナップショットを追加
        if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsServer)
        {
            _snapshots.Add(new StateSnapshot { UnitData = GetUnitCopy(), ServerTime = _parent.WaveData.ServerTime });
        }
    }
    
    // データの同期通知を受け取る
    public void OnSynchronizeData(MinionUnitData oldData, MinionUnitData newData, float serverTime)
    {
        // HPの変化検知
        if (oldData.Hp != newData.Hp)
        {
            // HPバーの更新など
            if (_hpUi != null)
            {
                _hpUi.SetHP((float)newData.Hp, 100f);
                if ( newData.Hp <= 0 || newData.IsDead )
                {
                    HPBarManager.Instance?.ReleaseBar(_hpUi);
                    _hpUi = null;
                }
            }
            
            // ダメージ演出など
            if (newData.Hp < oldData.Hp)
            {
                // PlayDamageEffect();
            }
        }

        // 死亡検知
        if (!oldData.IsDead && newData.IsDead)
        {
            // 死亡時処理（パーティクル再生、SEなど）
            // PlayDeathEffect();
        }

        // Stateの変化検知が必要であればここに記述

        // クライアント補間用のスナップショット保存
        if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsServer)
        {
            _snapshots.Add(new StateSnapshot { UnitData = newData, ServerTime = serverTime });

            // 古いスナップショットを削除 (適当なバッファサイズ、例えば2秒分=40個程度)
            if (_snapshots.Count > 40)
            {
                _snapshots.RemoveAt(0);
            }
        }
    }

    public bool HasReachedDestination { get; private set; }
    public bool IsDead => GetUnitCopy().IsDead;

    // 役割の設定
    public void SetRole(bool isLeader, MinionBehaviour leader, Vector3 offset)
    {
        _isLeader = isLeader;
        _leaderMinion = leader;
        _formationOffset = offset;

        // リーダーになった際の経路計算トリガーはWave側で行うため削除
    }

    // Damage処理
    public void SetDamage(int damage)
    {
        // 親のNetworkMinionWaveにダメージ適用を依頼する
        if (_parent != null)
        {
            _parent.ApplyDamage(_index, damage);
        }
    }

    // Wave側からリーダーの移動先を指定する
    public void SetLeaderMoveTarget(Vector3 target, bool isFinished)
    {
        if (!_isLeader) return;
        
        _targetPos = target;
        HasReachedDestination = isFinished;
    }

    // サーバー: AIの初期化
    public void InitializeAI(float speed)
    {
        _speed = speed;
        HasReachedDestination = false;
    }

    // サーバー: 毎フレームの個別判断ロジック
    public void OnUpdateAI(ref MinionUnitData data, ITarget waveTarget)
    {
        if (data.IsDead) return;

        // --- 1. 戦闘状態の判断と実行 ---
        if (waveTarget != null)
        {
            float distSqr = (transform.position - waveTarget.transform.position).sqrMagnitude;

            // 攻撃範囲内にいるか？
            if (distSqr <= NetworkMinionWave.AttackRange * NetworkMinionWave.AttackRange)
            {
                // 【攻撃状態】
                data.State = MinionState.Attacking;
                transform.LookAt(waveTarget.transform); // 敵の方向を向く

                _attackTimer += Time.deltaTime;
                if (_attackTimer >= AttackInterval)
                {
                    _attackTimer = 0f;
                    int damage = UnityEngine.Random.Range(10, 51);
                    waveTarget.SetDamage(damage);
                }
            }
            else
            {
                // 【攻撃位置へ移動状態】
                data.State = MinionState.MovingAttackPosition;
                _attackTimer = 0f; // 移動中は攻撃タイマーリセット

                // ターゲットが変わったか、パスがない場合は再計算
                if (_currentAttackTarget != waveTarget || _attackPath.status != NavMeshPathStatus.PathComplete || _attackPath.corners.Length == 0)
                {
                    CalculateAttackPath(waveTarget);
                }

                // 計算した攻撃用パスに沿って移動
                if (_attackPath.corners.Length > _attackPathCornerIndex)
                {
                    Vector3 targetCorner = _attackPath.corners[_attackPathCornerIndex];
                    transform.position = Vector3.MoveTowards(transform.position, targetCorner, _speed * Time.deltaTime);
                    data.Position = transform.position;

                    if (Vector3.Distance(transform.position, targetCorner) < 0.2f)
                    {
                        _attackPathCornerIndex++;
                    }
                }
            }
            return; // 戦闘ロジックを実行したのでここで終了
        }

        // --- 2. 非戦闘状態（通常のレーン移動） ---
        _attackTimer = 0f;
        if (data.State == MinionState.Attacking || data.State == MinionState.MovingAttackPosition)
        {
            // 戦闘状態から復帰
            _currentAttackTarget = null;
            if(_attackPath != null) _attackPath.ClearCorners();
            data.State = MinionState.Idle;
        }

        if (HasReachedDestination)
        {
            data.State = MinionState.Idle;
            return;
        }

        if (_isLeader)
        {
            transform.position = Vector3.MoveTowards(transform.position, _targetPos, _speed * Time.deltaTime);
            data.Position = transform.position;
            data.State = MinionState.Moving;
        }
        else
        {
            if (_leaderMinion != null)
            {
                Vector3 leaderDir = (_leaderMinion.TargetPosition - _leaderMinion.transform.position).normalized;
                if (leaderDir == Vector3.zero) leaderDir = transform.forward;

                Quaternion leaderRot = Quaternion.LookRotation(leaderDir);
                Vector3 targetPos = _leaderMinion.transform.position + (leaderRot * _formationOffset);
                transform.position = Vector3.MoveTowards(transform.position, targetPos, _speed * Time.deltaTime);
                data.Position = transform.position;
                data.State = MinionState.Moving;

                if (_leaderMinion.HasReachedDestination && Vector3.Distance(transform.position, targetPos) < 0.2f)
                {
                    HasReachedDestination = true;
                    data.State = MinionState.Idle;
                }
            }
        }
    }

    private void CalculateAttackPath(ITarget target)
    {
        _currentAttackTarget = target;

        // ターゲットの周囲に、お互いが重ならないランダムな位置を計算
        float randomAngle = UnityEngine.Random.Range(0, 2 * Mathf.PI);
        float randomDist = UnityEngine.Random.Range(2.5f, 4.0f);
        Vector3 offset = new Vector3(Mathf.Cos(randomAngle) * randomDist, 0, Mathf.Sin(randomAngle) * randomDist);
        Vector3 desiredPos = target.transform.position + offset;

        // NavMesh上で最も近い有効な位置を探す
        if (NavMesh.SamplePosition(desiredPos, out NavMeshHit hit, 2.0f, NavMesh.AllAreas))
        {
            _attackDestination = hit.position;
        }
        else
        {
            // 見つからなければターゲットの現在地をそのまま使う
            _attackDestination = target.transform.position;
        }

        // 現在地から目的地までの経路を計算
        NavMesh.CalculatePath(transform.position, _attackDestination, NavMesh.AllAreas, _attackPath);
        _attackPathCornerIndex = 1; // 0番目は現在地なので1から開始
    }

    private void Update()
    {
        // サーバー・クライアント共通: 見た目の同期
        if (_parent == null) return;

        var data = GetUnitCopy();
        if (data.IsDead) { 
            var rendereres = GetComponentsInChildren<Renderer>();
            foreach (var renderer in rendereres)
            {
                renderer.enabled = false;
            }
            
            /* 死亡演出 */
            return;
        }

        // サーバー上では transform.position は AI ですでに動いているが、
        // クライアント上ではこの SmoothDamp でサーバー位置を追いかける
        if (!NetworkManager.Singleton.IsServer)
        {
            UpdateInterpolation();
        }

        // 進行方向に向く処理 (ローカルでの見た目制御)
        // 攻撃中はサーバー側でLookAtが実行されるため、移動中のみこちらで制御します。
        if (data.State == MinionState.Moving || data.State == MinionState.MovingAttackPosition)
        {
            Vector3 movementDirection = transform.position - _lastPosition;
            movementDirection.y = 0f;

            // 十分な移動量がある場合のみ向きを変えることで、ターゲット付近での不自然な反転を防ぎます。
            if (movementDirection.sqrMagnitude > 0.0001f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(movementDirection);
                // Slerpを使用して滑らかに回転させます。
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, Time.deltaTime * RotationSpeed);
            }
        }

        // 次のフレームのために現在位置を保存します。
        _lastPosition = transform.position;

        // 共通演出: 移動アニメーションなど
        // animator.SetInteger("State", data.State);
    }

    private void UpdateInterpolation()
    {
        if (_snapshots.Count == 0) return;

        // 補間遅延時間の取得
        float interpolationDelay = GameNetworkController.Instance != null ? GameNetworkController.Instance.CurrentInterpolationDelay : 0.1f;
        
        // 現在描画すべきサーバー時刻
        float renderTime = (float)NetworkManager.Singleton.ServerTime.Time - interpolationDelay;

        // 1. バッファの範囲外チェック
        // まだデータが届いていない未来の時間 -> 最新の位置へ
        if (renderTime >= _snapshots[_snapshots.Count - 1].ServerTime)
        {
            transform.position = _snapshots[_snapshots.Count - 1].UnitData.Position;
            return;
        }
        // データが古すぎる -> 最古の位置へ
        if (renderTime <= _snapshots[0].ServerTime)
        {
            transform.position = _snapshots[0].UnitData.Position;
            return;
        }

        // 2. 補間計算 (線形補間)
        for (int i = 0; i < _snapshots.Count - 1; i++)
        {
            if (_snapshots[i].ServerTime <= renderTime && renderTime <= _snapshots[i + 1].ServerTime)
            {
                StateSnapshot start = _snapshots[i];
                StateSnapshot end = _snapshots[i + 1];
                float t = (renderTime - start.ServerTime) / (end.ServerTime - start.ServerTime);
                transform.position = Vector3.Lerp(start.UnitData.Position, end.UnitData.Position, t);
                return;
            }
        }
    }

    public void OnDestroy()
    {
        if ( _hpUi != null )
        {
            var hpBarMananger = HPBarManager.Instance;
            if( hpBarMananger != null )
            {
                hpBarMananger.ReleaseBar(_hpUi);
            }
            _hpUi = null;
        }        
    }
}