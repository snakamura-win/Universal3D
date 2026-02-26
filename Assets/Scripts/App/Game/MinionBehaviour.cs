using System.Collections.Generic;
using System.Linq;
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
    private NetworkMinionWave _parent;
    private MinionUnitData GetUnitCopy() => _parent.WaveData.GetUnitCopy(_index);

    private Vector3 _smoothVelocity;

    // サーバーサイドAI用変数
    private Vector3 _targetPos;
    private float _speed;
    private NavMeshPath _naviMeshPath;
    private int _movePathIndex;
    private IReadOnlyList<Transform> _lanePath;
    private int _lanePathIndex;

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

    // サーバー: AIの初期化
    public void InitializeAI(IReadOnlyList<Transform> lanePath, float speed)
    {
        _lanePath = lanePath;
        
        _speed = speed;
        _naviMeshPath = new NavMeshPath();

        // 最初の目的地までのパスを計算しておく.
        _lanePathIndex = 0;
        _targetPos = lanePath[_lanePathIndex].position;
        NavMesh.CalculatePath(transform.position, _targetPos, NavMesh.AllAreas, _naviMeshPath);

        _movePathIndex = 1;
    }

    // サーバー: 毎フレームの個別判断ロジック
    public void OnUpdateAI(ref MinionUnitData data)
    {
        if (data.IsDead || HasReachedDestination) return;

        if (_lanePath != null && _movePathIndex < _naviMeshPath.corners.Length)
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
                _targetPos = _lanePath[_lanePathIndex].position;
                NavMesh.CalculatePath(transform.position, _targetPos, NavMesh.AllAreas, _naviMeshPath);

                _movePathIndex = 1;

                // TODO:1フレーム移動がとまるのであとで調整.
            }
            else
            {
                // 最終目的地に到達.
                HasReachedDestination = true;
                data.State = 0; // Idle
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