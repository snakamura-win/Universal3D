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

    public void SetUp(NetworkMinionWave parent, int index)
    {
        _parent = parent;
        _index = index;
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
    public void OnUpdateAI(ref MinionUnitData data)
    {
        if (data.IsDead) return;
        
        // 攻撃中(State=2)の場合は移動ロジックを行わない
        if (data.State == MinionState.Attacking) return;

        if (HasReachedDestination) return;

        if (_isLeader)
        {
            // リーダー: Waveから指定された直近のターゲットへ移動
            // 経路計算ロジックはWave側に移譲済み
            transform.position = Vector3.MoveTowards(transform.position, _targetPos, _speed * Time.deltaTime);
            
            data.Position = transform.position;
            data.State = MinionState.Moving; // Moving
            
            // 到着判定はWave側で行い、SetLeaderMoveTarget経由でHasReachedDestinationが更新される
        }
        else
        {
            // フォロワー: リーダーを追従 (NavMesh不使用)
            if (_leaderMinion != null)
            {
                // リーダーの進行方向（ターゲットへの向き）を基準にオフセット位置を計算
                Vector3 leaderDir = (_leaderMinion.TargetPosition - _leaderMinion.transform.position).normalized;
                if (leaderDir == Vector3.zero) leaderDir = transform.forward;

                Quaternion leaderRot = Quaternion.LookRotation(leaderDir);
                Vector3 targetPos = _leaderMinion.transform.position + (leaderRot * _formationOffset);

                transform.position = Vector3.MoveTowards(transform.position, targetPos, _speed * Time.deltaTime);
                
                data.Position = transform.position;
                data.State = MinionState.Moving;

                // リーダーが到着済みで、かつ自分も定位置に近ければ到着とみなす
                if (_leaderMinion.HasReachedDestination && Vector3.Distance(transform.position, targetPos) < 0.2f)
                {
                    HasReachedDestination = true;
                    data.State = MinionState.Idle;
                }
            }
        }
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