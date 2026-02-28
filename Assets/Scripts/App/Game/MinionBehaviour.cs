using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

[System.Serializable]
public struct MinionUnitData : INetworkSerializable
{
    public Vector3 Position;
    public int Hp;
    public MinionState State;
    public bool IsDead;

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Position);
        serializer.SerializeValue(ref Hp);
        serializer.SerializeValue(ref State);
        serializer.SerializeValue(ref IsDead);
    }
}

public class MinionBehaviour : MonoBehaviour
{
    private int _index;
    public int Index => _index;
    private NetworkMinionWave _parent;
    public MinionUnitData GetUnitCopy() => _parent.WaveData.GetUnitCopy(_index);

    private Vector3 _smoothVelocity;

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
    private MinionBehaviour _currentAttackTarget;
    private Vector3 _attackDestination;
    private float _attackTimer;
    private const float AttackInterval = 1.0f;

    public void SetUp(NetworkMinionWave parent, int index)
    {
        _parent = parent;
        _index = index;
        _attackPath = new NavMeshPath();
        _smoothVelocity = Vector3.zero;

        // 生成時に初期位置をセット.
        transform.position = GetUnitCopy().Position;
        Debug.Log($"MinionBehaviour SetUp index:{_index} pos:{transform.position}");
    }
    
    public bool HasReachedDestination { get; private set; }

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
    public void OnUpdateAI(ref MinionUnitData data, MinionBehaviour waveTarget)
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
                    int damage = Random.Range(10, 51);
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

    private void CalculateAttackPath(MinionBehaviour target)
    {
        _currentAttackTarget = target;

        // ターゲットの周囲に、お互いが重ならないランダムな位置を計算
        float randomAngle = Random.Range(0, 2 * Mathf.PI);
        float randomDist = Random.Range(2.5f, 4.0f);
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
            var renderer = GetComponentInChildren<Renderer>();
            if (renderer != null) renderer.enabled = false;
            
            /* 死亡演出 */
            return;
        }

        // サーバー上では transform.position は AI ですでに動いているが、
        // クライアント上ではこの SmoothDamp でサーバー位置を追いかける
        if (!NetworkManager.Singleton.IsServer)
        {
            transform.position = Vector3.SmoothDamp(
                transform.position, 
                data.Position, 
                ref _smoothVelocity, 
                0.1f
            );
        }

        // 共通演出: 移動アニメーションなど
        // animator.SetInteger("State", data.State);
    }
}