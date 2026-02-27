using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

[System.Serializable]
public struct MinionUnitData : INetworkSerializable
{
    public Vector3 Position;
    public int Hp;
    public int State; // 0: Idle, 1: Moving, 2: Attacking など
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
    private NavMeshPath _naviMeshPath;
    private int _movePathIndex;
    private IReadOnlyList<Transform> _lanePath;
    private int _lanePathIndex;
    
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

        if (_isLeader)
        {
            // リーダーになった場合、経路が未計算なら計算する
            if (_naviMeshPath == null || _naviMeshPath.status != NavMeshPathStatus.PathComplete)
            {
                RecalculatePath();
            }
        }
    }

    private void RecalculatePath()
    {
        if (_lanePath == null) return;

        // 途中からリーダーになった場合、一番近いウェイポイントを探してそこから再開する
        if (_lanePathIndex == 0 && Vector3.Distance(transform.position, _lanePath[0].position) > 5.0f)
        {
            float minDst = float.MaxValue;
            int closest = 0;
            for(int i=0; i<_lanePath.Count; i++)
            {
                float d = Vector3.Distance(transform.position, _lanePath[i].position);
                if (d < minDst) { minDst = d; closest = i; }
            }
            _lanePathIndex = closest;
        }

        if (_lanePathIndex >= _lanePath.Count)
        {
            HasReachedDestination = true;
            return;
        }

        _targetPos = _lanePath[_lanePathIndex].position;
        NavMesh.CalculatePath(transform.position, _targetPos, NavMesh.AllAreas, _naviMeshPath);
        _movePathIndex = 1;
    }

    // サーバー: AIの初期化
    public void InitializeAI(IReadOnlyList<Transform> lanePath, float speed)
    {
        _lanePath = lanePath;
        
        _speed = speed;
        _naviMeshPath = new NavMeshPath();

        _lanePathIndex = 0;
        // ここでのパス計算は削除し、SetRoleで行う
    }

    // サーバー: 毎フレームの個別判断ロジック
    public void OnUpdateAI(ref MinionUnitData data)
    {
        if (data.IsDead || HasReachedDestination) return;

        if (_lanePath==null) return;

        if (_isLeader)
        {
            // リーダー: NavMeshパスに沿って移動
            if (_naviMeshPath.corners.Length == 0 && !HasReachedDestination)
            {
                RecalculatePath();
                if (_naviMeshPath.corners.Length == 0) return;
            }

            if (_movePathIndex < _naviMeshPath.corners.Length)
            {
                Vector3 target = _naviMeshPath.corners[_movePathIndex];
                transform.position = Vector3.MoveTowards(transform.position, target, _speed * Time.deltaTime);
                
                if (Vector3.Distance(transform.position, target) < 0.2f)
                {
                    _movePathIndex++;
                }
                
                data.Position = transform.position;
                data.State = 1; // Moving
            }
            else
            {
                _lanePathIndex++;
                if ( _lanePathIndex < _lanePath.Count )
                {
                    // 次の目的地設定へ.
                    RecalculatePath();
                }
                else
                {
                    // 最終目的地に到達.
                    HasReachedDestination = true;
                    data.State = 0; // Idle
                }
            }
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
                data.State = 1;

                // リーダーが到着済みで、かつ自分も定位置に近ければ到着とみなす
                if (_leaderMinion.HasReachedDestination && Vector3.Distance(transform.position, targetPos) < 0.2f)
                {
                    HasReachedDestination = true;
                    data.State = 0;
                }
            }
        }
    }

    private void Update()
    {
        // サーバー・クライアント共通: 見た目の同期
        if (_parent == null) return;

        var data = GetUnitCopy();
        if (data.IsDead) { /* 死亡演出 */ return; }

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