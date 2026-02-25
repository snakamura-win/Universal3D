using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

public struct MinionWaveData : INetworkSerializable
{
    public int ActiveMinionCount;
    
    // Fixed fields for max 6 minions to avoid dynamic array serialization issues
    public Vector3 Pos0;
    public Vector3 Pos1;
    public Vector3 Pos2;

    public Vector3 GetPosition(int index)
    {
        switch (index)
        {
            case 0: return Pos0;
            case 1: return Pos1;
            case 2: return Pos2;
            default: return Vector3.zero;
        }
    }

    public void SetPosition(int index, Vector3 pos)
    {
        switch (index)
        {
            case 0: Pos0 = pos; break;
            case 1: Pos1 = pos; break;
            case 2: Pos2 = pos; break;
        }
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref ActiveMinionCount);
        serializer.SerializeValue(ref Pos0);
        serializer.SerializeValue(ref Pos1);
        serializer.SerializeValue(ref Pos2);
    }
}

public class NetworkMinionWave : NetworkBehaviour
{
    [SerializeField] private GameObject _minionPrefab; // Local visual prefab
    [SerializeField] private float _moveSpeed = 3.5f;
    [SerializeField] private float _smoothTime = 0.1f;

    private const int MaxMinions = 3;
    private readonly NetworkVariable<MinionWaveData> _netWaveData = new NetworkVariable<MinionWaveData>(writePerm: NetworkVariableWritePermission.Server);

    // Server-side state
    private class MinionServerState
    {
        public NavMeshPath Path;
        public int CurrentCornerIndex;
        public Vector3 CurrentPosition;
        public bool HasReachedEnd;
    }
    private List<MinionServerState> _serverMinions;

    // Client-side state
    private List<MinionBehaviour> _visualMinions = new List<MinionBehaviour>();
    private Vector3[] _smoothDampVelocities;

    private Vector3 _currentTargetPos;

    public override void OnNetworkSpawn()
    {
        if (IsClient)
        {
            _smoothDampVelocities = new Vector3[MaxMinions];
            // Initialize visuals if data already exists
            UpdateVisualsCount(_netWaveData.Value.ActiveMinionCount);
        }
    }

    public void SetUp(Vector3 startPos, Vector3 endPos)
    {
        if (!IsServer) return;

        _currentTargetPos = endPos;
        
        _serverMinions = new List<MinionServerState>();
        
        var initialData = new MinionWaveData { ActiveMinionCount = MaxMinions };

        for (int i = 0; i < MaxMinions; i++)
        {
            // Random position in 2m radius
            Vector2 randomCircle = Random.insideUnitCircle * 2.0f;
            Vector3 spawnPos = startPos + new Vector3(randomCircle.x, 0, randomCircle.y);

            // Calculate Path
            NavMeshPath path = new NavMeshPath();
            bool pathFound = NavMesh.CalculatePath(spawnPos, endPos, NavMesh.AllAreas, path);

            var state = new MinionServerState
            {
                Path = pathFound ? path : null,
                CurrentCornerIndex = 1, // 0 is start
                CurrentPosition = spawnPos,
                HasReachedEnd = !pathFound || path.corners.Length < 2
            };
            _serverMinions.Add(state);
            initialData.SetPosition(i, spawnPos);
        }

        _netWaveData.Value = initialData;
    }

    private void Update()
    {
        if (IsServer) UpdateServer();
        if (IsClient) UpdateClient();
    }

    private void UpdateServer()
    {
        if (_serverMinions == null || _serverMinions.Count == 0) return;

        bool allReached = true;
        var currentData = _netWaveData.Value;
        bool dataChanged = false;

        for (int i = 0; i < _serverMinions.Count; i++)
        {
            var minion = _serverMinions[i];
            if (minion.HasReachedEnd) continue;

            allReached = false;

            if (minion.Path != null && minion.CurrentCornerIndex < minion.Path.corners.Length)
            {
                Vector3 targetCorner = minion.Path.corners[minion.CurrentCornerIndex];
                Vector3 toCorner = targetCorner - minion.CurrentPosition;
                float dist = toCorner.magnitude;
                float moveDist = _moveSpeed * Time.deltaTime;

                if (dist <= moveDist)
                {
                    minion.CurrentPosition = targetCorner;
                    minion.CurrentCornerIndex++;
                    if (minion.CurrentCornerIndex >= minion.Path.corners.Length)
                        minion.HasReachedEnd = true;
                }
                else
                {
                    minion.CurrentPosition += toCorner.normalized * moveDist;
                }

                currentData.SetPosition(i, minion.CurrentPosition);
                dataChanged = true;
            }
        }

        if (dataChanged) _netWaveData.Value = currentData;
        if (allReached) NetworkObject.Despawn();
    }

    private void UpdateClient()
    {
        var data = _netWaveData.Value;
        UpdateVisualsCount(data.ActiveMinionCount);

        for (int i = 0; i < _visualMinions.Count; i++)
        {
            Vector3 targetPos = data.GetPosition(i);
            _visualMinions[i].transform.position = Vector3.SmoothDamp(
                _visualMinions[i].transform.position,
                targetPos,
                ref _smoothDampVelocities[i],
                _smoothTime
            );
        }
    }

    private void UpdateVisualsCount(int count)
    {
        while (_visualMinions.Count < count)
        {
            var go = Instantiate(_minionPrefab, transform);
            var behaviour = go.AddComponent<MinionBehaviour>();
            var isLeader = count == 0;
            behaviour.SetUp(this, isLeader);
            _visualMinions.Add(behaviour);
        }
    }

    public override void OnNetworkDespawn()
    {
        if (IsClient)
        {
            foreach (var minion in _visualMinions)
            {
                if (minion != null) Destroy(minion.gameObject);
            }
            _visualMinions.Clear();
        }
    }
}