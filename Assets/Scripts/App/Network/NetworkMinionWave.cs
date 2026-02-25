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
            UpdateVisualsCount();
        }
    }

    public void SetUp(Vector3 startPos, Vector3 endPos)
    {
        if (!IsServer) return;

        _currentTargetPos = endPos;
        
        _serverMinions = new List<MinionServerState>();
        
        var initialData = new MinionWaveData {};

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
            var unit = initialData.GetUnitCopy(i);
            unit.Position = spawnPos;
            initialData.SetUnit(i, unit);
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

                var unit = currentData.GetUnitCopy(i);
                unit.Position = minion.CurrentPosition;
                currentData.SetUnit(i, unit);
                dataChanged = true;
            }
        }

        if (dataChanged) _netWaveData.Value = currentData;
        if (allReached) NetworkObject.Despawn();
    }

    private void UpdateClient()
    {
        var data = _netWaveData.Value;
        UpdateVisualsCount();

        for (int i = 0; i < _visualMinions.Count; i++)
        {
            Vector3 targetPos = data.GetUnitCopy(i).Position;
            _visualMinions[i].transform.position = Vector3.SmoothDamp(
                _visualMinions[i].transform.position,
                targetPos,
                ref _smoothDampVelocities[i],
                _smoothTime
            );
        }
    }

    private void UpdateVisualsCount()
    {
        while (_visualMinions.Count < MaxMinions)
        {
            var go = Instantiate(_minionPrefab, transform);
            var behaviour = go.AddComponent<MinionBehaviour>();
            var isLeader = (_visualMinions.Count == 0); // 最初のMinionをリーダーとする.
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