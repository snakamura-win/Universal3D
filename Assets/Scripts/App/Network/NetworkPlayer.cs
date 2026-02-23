using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using R3;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

// プレイヤーの同期用構造体.
public struct CharacterState : INetworkSerializable
{
    public double Timestamp;
    public Vector3 Position;
    public Vector3 Forward;
    public bool IsMoving;
    public float Speed;

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Timestamp);
        serializer.SerializeValue(ref Position);
        serializer.SerializeValue(ref Forward);
        serializer.SerializeValue(ref IsMoving);
        serializer.SerializeValue(ref Speed);
    }
}

public struct MoveCommand
{
    public Vector3 Destination;
    public double ScheduledStartTime;
}

[RequireComponent(typeof(PlayerInput))] // Input Systemのコンポーネントを必須に
public class NetworkPlayer : NetworkBehaviour
{
    [Header("Movement Settings")]
    [SerializeField] private float moveSpeed = 5f;
    [SerializeField] private float inputDelay = 0.1f; // 100msの入力遅延
    [SerializeField] private float rotationSpeed = 15f;
    [SerializeField] private float stopDistance = 0.1f;
    [SerializeField] private float interpolationTime = 0.08f;

    private readonly CompositeDisposable _disposables = new();
    private readonly NetworkVariable<CharacterState> _networkState = new(writePerm: NetworkVariableWritePermission.Server);
    private readonly SerializableReactiveProperty<CharacterState> _stateRP = new ();
    public ReadOnlyReactiveProperty<CharacterState> OnStateChanged => _stateRP;
    public CharacterState CurrentState => _stateRP.Value;

    // スケジュールを管理するキュー
    private readonly Queue<MoveCommand> _inputQueue = new();
    private Vector3 _pendingDestination;

    // Input System
    private PlayerInputActions _inputActions;
    private Camera _mainCamera;

    // 経路制御用
    private Queue<Vector3> _pathCorners = new();
    private Vector3 _currentTargetPos;
    private Vector3 _visualVelocity;
    private Vector3 _lastServerPos;
    
    [SerializeField]
    private PlayerVisuals _playerVisuals;
    public PlayerVisuals PlayerVisuals => _playerVisuals;

    private float _serverTickTimer = 0f;
    // 1秒間に20回送信する (50ミリ秒に1回)
    private const float ServerTickRate = 1f / 20f;

    private CharacterState _lastSentState;

    private void Awake()
    {
        _inputActions = new PlayerInputActions();
        _mainCamera = Camera.main;
    }

    public override void OnNetworkSpawn()
    {
        _stateRP.Value = _networkState.Value;
        _networkState.OnValueChanged += (prev, next) =>
        {
            _stateRP.Value = next;
        };

        OnStateChanged
            .Subscribe( state =>
            {
                // サーバー側で計算したPositionを受け取る.
                _lastServerPos = state.Position;
            })
            .AddTo(_disposables);

        // Owner（自分）だけが入力を受け付ける
        if (IsOwner)
        {
            _inputActions.Player.Enable();
            
            // Observable.FromEvent<TDelegate, TEventArgs>
            Observable.FromEvent<InputAction.CallbackContext>(
                h => _inputActions.Player.Click.performed += h,
                h => _inputActions.Player.Click.performed -= h
            )
            .Subscribe(_ => OnClickPerformed())
            .AddTo(_disposables);
        }

        // 初期値の適用
        _lastServerPos = transform.position;
        _currentTargetPos = transform.position;

        // 
        _stateRP.Value = _networkState.Value;
        
        var gameController = GameController.Instance;
        if ( gameController != null )
        {
            gameController.RegisterAndInitialPlayer(this.OwnerClientId, this);
        }
    }

    public override void OnNetworkDespawn()
    {
        _disposables.Dispose();
        _stateRP.Dispose();
        base.OnNetworkDespawn();

        var gameController = GameController.Instance;
        if ( gameController != null )
        {
            gameController.UnRegisterPlayer(this.OwnerClientId);
        }
    }

    private void Update()
    {
        // 1. スケジューラー（時間軸）の処理
        CheckSchedule();

        // 2. 移動計算（サーバーのみ）
        if (IsServer) 
        {
            ProcessMovement();

            _serverTickTimer += Time.unscaledDeltaTime;
            if (_serverTickTimer >= ServerTickRate)
            {
                _serverTickTimer -= ServerTickRate; //　タイマーをリセット.
                UpdateServerState();
            }
        }
        else
        {
            ApplyTransformSync();
        }
    }
    
    private void CheckSchedule()
    {
        while (_inputQueue.Count > 0 && NetworkManager.ServerTime.Time >= _inputQueue.Peek().ScheduledStartTime)
        {
            var command = _inputQueue.Dequeue();
            
            // パスが生成できた場合のみ、新しい目的地に向かい始める
            // _isMoving フラグは使わず、直接 CalculateAndSetPath を呼ぶ
            if (IsServer)
            {
                CalculateAndSetPath(command.Destination);
            }
        }
    }

    // Input Systemからのコールバック
    private void OnClickPerformed()
    {
        // マウス位置の取得
        // InputActionからとってくると画面外タッチ時に0,0を返すバグがあるのでPointerから直取得.
        Vector2 mousePosition = Pointer.current.position.ReadValue();
        //Debug.Log($"mousePosition x:{mousePosition.x} y:{mousePosition.y}");

        // ゲーム画面外の値を拾ってきてしまうので範囲チェックをおこなう.
        if (mousePosition.x < 0 || mousePosition.x > Screen.width || 
            mousePosition.y < 0 || mousePosition.y > Screen.height)
        {
            return;
        }

        RequestPathUpdate(mousePosition).Forget();
    }

    private async UniTaskVoid RequestPathUpdate(Vector2 screenPosition)
    {
        var ray = _mainCamera.ScreenPointToRay(screenPosition);
        if (Physics.Raycast(ray, out var hit))
        {
            double currentServerTime = NetworkManager.ServerTime.Time;
            
            // サーバーへ通知
            RequestMoveRpc(hit.point, currentServerTime);

            // 自身もキューに積む
            EnqueueMove(hit.point, currentServerTime + inputDelay);
        }
        await UniTask.CompletedTask;
    }

    // 2. 通信 (RPC)
    [Rpc(SendTo.Server)]
    private void RequestMoveRpc(Vector3 destination, double clientInputTime)
    {
        double targetStartTime = clientInputTime + inputDelay;
        
        // サーバー側でもキューに積む
        EnqueueMove(destination, targetStartTime);
    }

    // 3. キューへの蓄積
    private void EnqueueMove(Vector3 destination, double startTime)
    {
        _inputQueue.Enqueue(new MoveCommand 
        { 
            Destination = destination, 
            ScheduledStartTime = startTime 
        });
    }

    // yは考慮しない (回転用)
    private Vector3 GetLookDirection()
    {
        Vector3 direction = (_currentTargetPos - transform.position);
        direction.y = 0f;
        return direction;
    }

    private void ProcessMovement()
    {
        if (!IsActuallyMoving()) return;

        // 現在地とターゲットのベクトル (3D)
        Vector3 moveVector = _currentTargetPos - transform.position;
        
        // 水平方向の距離チェック用
        Vector3 horizontalDist = moveVector;
        horizontalDist.y = 0;

        // 到達判定 (水平距離で判定)
        if (horizontalDist.magnitude < stopDistance)
        {
            if (_pathCorners.Count > 0)
            {
                _currentTargetPos = _pathCorners.Dequeue();
                // 新しいターゲットへ向かうためにベクトルを再計算
                moveVector = _currentTargetPos - transform.position;
            }
            else
            {
                // 最終地点に到達
                return;
            }
        }

        // 移動: 3Dベクトルを使って移動 (坂道対応)
        transform.position += moveVector.normalized * moveSpeed * Time.deltaTime;
        
        // 回転: 水平成分のみ使用
        Vector3 lookDir = GetLookDirection();
        if (lookDir.sqrMagnitude > 0.001f)
        {
            Quaternion targetRot = Quaternion.LookRotation(lookDir.normalized);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * rotationSpeed);
        }
    }

    private bool CalculateAndSetPath(Vector3 destination)
    {
        NavMeshPath path = new NavMeshPath();
        if (NavMesh.CalculatePath(transform.position, destination, NavMesh.AllAreas, path))
        {
            _pathCorners.Clear();
            // インデックス0は現在地なので1から開始
            for (int i = 1; i < path.corners.Length; i++) _pathCorners.Enqueue(path.corners[i]);
            if (_pathCorners.Count > 0) _currentTargetPos = _pathCorners.Dequeue();
            
            return true;
        }
        return false;
    }

    private bool IsActuallyMoving()
    {
        // 物理的な判定に一本化
        Vector3 dist = _currentTargetPos - transform.position;
        dist.y = 0;
        return _pathCorners.Count > 0 || (dist.magnitude > stopDistance);
    }

    private void UpdateServerState()
    {
        bool moving = IsActuallyMoving();
        var currentState = new CharacterState
        {
            Timestamp = NetworkManager.ServerTime.Time,
            Position = transform.position,
            Forward = transform.forward,
            IsMoving = moving,
            Speed = moving ? 1.0f : 0.0f,
        };

        // 状態が変化したか (移動→停止、停止→移動)
        var hasStateChanged = currentState.IsMoving != _lastSentState.IsMoving;
        // 移動中に、位置か回転が大きく変化したか
        var hasTransformChanged = currentState.IsMoving && 
                                  (Vector3.Distance(currentState.Position, _lastSentState.Position) > 0.01f ||
                                   Quaternion.Angle(Quaternion.LookRotation(currentState.Forward), Quaternion.LookRotation(_lastSentState.Forward)) > 1.0f);

        // 状態が変化したか、移動中に大きな変化があった場合のみ送信
        if (hasStateChanged || hasTransformChanged)
        {
            _networkState.Value = currentState;
            _lastSentState = currentState;
        }
    }
    
    private void ApplyTransformSync()
    {
        // Serverでない(Hostでない)場合は送られてきた_lastServerPosを元に移動.
        if (!IsServer)
        {
            transform.position = Vector3.SmoothDamp(transform.position, _lastServerPos, ref _visualVelocity, interpolationTime);

            Vector3 forward = _networkState.Value.Forward;
            if (forward.sqrMagnitude > 0.001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(forward);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * rotationSpeed);
            }
        }
    }
}
