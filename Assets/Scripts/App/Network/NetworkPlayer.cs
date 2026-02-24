using System.Collections.Generic;
using System.Linq;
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
    [SerializeField]
    private GameObject _collider;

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

    private readonly List<CharacterState> _stateBuffer = new();

    // スケジュールを管理するキュー
    private readonly Queue<MoveCommand> _inputQueue = new();

    // Input System
    private PlayerInputActions _inputActions;
    private Camera _mainCamera;

    // 経路制御用
    private Queue<Vector3> _pathCorners = new();
    private Vector3 _currentTargetPos;
    
    // 補正用
    private List<Vector3> _serverPathCorners = new();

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
        _stateBuffer.Clear();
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
                _stateBuffer.Add(state);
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
        var isServerMove = CheckSchedule();

        // 2. 移動計算
        if (IsServer) 
        {
            ProcessMovement();

            _serverTickTimer += Time.unscaledDeltaTime;
            if (_serverTickTimer >= ServerTickRate || isServerMove)
            {
                _serverTickTimer -= ServerTickRate; //　タイマーをリセット.
                UpdateServerState();
            }
        }
        else
        {
            if (IsOwner)
            {
                // Ownerは予測移動を行う
                ProcessMovement();
            }
            else
            {
                ApplyTransformSync();
            }
        }
    }
    
    private bool CheckSchedule()
    {
        var isServerMove = false;
        while (_inputQueue.Count > 0 && NetworkManager.ServerTime.Time >= _inputQueue.Peek().ScheduledStartTime)
        {
            var command = _inputQueue.Dequeue();
            
            // パスが生成できた場合のみ、新しい目的地に向かい始める
            // _isMoving フラグは使わず、直接 CalculateAndSetPath を呼ぶ
            if (IsServer)
            {
                var diff = NetworkManager.ServerTime.Time - command.ScheduledStartTime;
                if (diff > 0f)
                {
                    // input Delayに間に合わなかった.
                    Debug.Log($"<color=red>input delay over diff:{diff}</color>");
                }
                else
                {
                    // input Delayに間に合った.
                    Debug.Log($"<color=green>input delay fast diff:{-diff}</color>");
                }

                // サーバーは移動開始時に、その詳細をOwnerへ通知して補正させる
                if (CalculateAndSetPath(command.Destination))
                {
                    var clientStartTime = command.ScheduledStartTime;
                    PathCorrectionRpc(transform.position, command.Destination, NetworkManager.ServerTime.Time, clientStartTime);
                    isServerMove = true;
                }
            }
            else if (IsOwner)
            {
                // クライアント(Owner)も遅延後に予測移動を開始
                CalculateAndSetPath(command.Destination);
            }
        }

        return isServerMove;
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

        int originalLayer = _collider.layer;

        // 自分をいったん無視レイヤーへ移動.
        _collider.layer = LayerMask.NameToLayer("Ignore Raycast");
        // Mapと他プレイヤーのみ対象.
        int layerMask = LayerMask.GetMask("Player", "Map");

        if (Physics.Raycast(ray, out var hit, Mathf.Infinity, layerMask))
        {
            double currentServerTime = NetworkManager.ServerTime.Time;
            
            // サーバーへ通知
            RequestMoveRpc(hit.point, currentServerTime);

            if (!IsServer)
            {
                // クライアントも予測移動のためにキューに積む
                EnqueueMove(hit.point, currentServerTime + inputDelay);
            }
        }

        // 自分のレイヤーを元に戻す.
        _collider.layer = originalLayer;

        await UniTask.CompletedTask;
    }

    // 2. 通信 (RPC)
    [Rpc(SendTo.Server)]
    private void RequestMoveRpc(Vector3 destination, double clientInputTime)
    {
        // クライアントがRPCを叩いてから届くまでの時間.
        Debug.LogWarning($"RequestMoveRpc diff:{NetworkManager.ServerTime.Time-clientInputTime}");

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

    // 4. 経路補正 (Server -> Owner)
    [Rpc(SendTo.Owner)]
    private void PathCorrectionRpc(Vector3 startPos, Vector3 targetPos, double startServerTime, double startClientTime)
    {
        if (!IsOwner) return;

        // クライアントが移動を始めてからRPCが届くまでの時間差.
        var diffLocal = NetworkManager.ServerTime.Time - startClientTime;
        // サーバーが移動を始めてからRPCが届くまでの時間差.
        var diffServer = NetworkManager.ServerTime.Time - startServerTime;
        // サーバーとクライアントで移動始めた時間差.
        var diff = startServerTime - startClientTime;
        Debug.Log($"<color=green>PathRpc local:{diffLocal} server:{diffServer} diff:{diff}</color>");

        // --- 経路補正ロジック ---
        var distance = (_currentTargetPos - transform.position);
        distance.y = 0;
        // すでに目的地付近の場合は何もしない.
        if (distance.magnitude < stopDistance)
        {
            // サーバーと同じパスを計算して保持する
            NavMeshPath path = new NavMeshPath();
            if (NavMesh.CalculatePath(startPos, targetPos, NavMesh.AllAreas, path))
            {
                _serverPathCorners.Clear();
                foreach (var corner in path.corners)
                {
                    _serverPathCorners.Add(corner);
                }
            
                // 1. 経過時間を計算 (現在時刻 - サーバーでの開始時刻)
                double elapsed = NetworkManager.ServerTime.Time - startServerTime;
                
                // 2. ローカルとサーバーの時間差を考慮したいま0.1秒後にいるべき位置.
                // このdiffを考慮しないとクライアントが先行で動いた分移動すべき点が巻き戻ってしまう.
                var deltaplus = diff + 0.1;
                Vector3 idealPos = CalculatePointOnPath(_serverPathCorners, (float)(elapsed+deltaplus) * moveSpeed);

                // idealPosを経由してTargetPosに移動するような移動経路を計算する。
                // transform.positionを寄せるのではなく、今後の経路を寄せる.
                List<Vector3> targets = new List<Vector3>{ _currentTargetPos, idealPos};
                CalculateAndSetPaths(targets);
            }
            else
            {
                // サーバ側の経路みつからないときは自前の経路を信じる.
            }
        }
    }

    // yは考慮しない (回転用)
    private Vector3 GetLookDirection()
    {
        Vector3 direction = (_currentTargetPos - transform.position);
        direction.y = 0f;

        // ターゲットとの水平距離が近すぎる場合は方向なしとみなす
        // 距離が 0.05m（5cm）以下の時は、向きを更新させない
        if (direction.magnitude < 0.05f) 
        {
            return Vector3.zero;
        }

        return direction;
    }

private void ProcessMovement()
{
    if (!IsActuallyMoving()) return;

    // 1フレームに進むべき総距離
    float remainingFrameDistance = moveSpeed * Time.deltaTime;
    
    // 無限ループ防止用のカウンター（通常の経路なら1～2回で終わります）
    int safetyCounter = 0;

    // --- 移動計算：ターゲットを使い切るまでループ ---
    while (remainingFrameDistance > 0 && safetyCounter < 10)
    {
        safetyCounter++;

        // 現在のターゲットへのベクトルと水平距離
        Vector3 toTarget = _currentTargetPos - transform.position;
        Vector3 horizontalVec = toTarget;
        horizontalVec.y = 0;
        float distToTarget = horizontalVec.magnitude;

        // 今回の移動でターゲットに届く（または追い越す）場合
        if (distToTarget <= remainingFrameDistance)
        {
            // ターゲット地点まで移動（高低差yも考慮して吸着）
            transform.position = _currentTargetPos;
            
            // 残りの移動距離を差し引く
            remainingFrameDistance -= distToTarget;

            // 次の角があるか確認
            if (_pathCorners.Count > 0)
            {
                _currentTargetPos = _pathCorners.Dequeue();
                // 次のターゲットに向かって while の次のループへ
                // Debug.Log($"Corner Reached. Next: {_currentTargetPos}");
            }
            else
            {
                // 最終目的地に到達したのでループ終了
                remainingFrameDistance = 0;
                // Debug.Log($"Final Destination Reached: {transform.position}");
            }
        }
        else
        {
            // ターゲットに届かない通常移動
            transform.position += toTarget.normalized * remainingFrameDistance;
            remainingFrameDistance = 0; // 距離を使い切り
        }
    }

    // --- 回転計算：移動が完全に確定した後の座標で行う ---
    // GetLookDirection() 内の 0.1f ガードは 0.01f 程度に下げておくのが自然です
    Vector3 lookDir = GetLookDirection();
    
    if (lookDir.sqrMagnitude > 0.001f)
    {
        Quaternion targetRot = Quaternion.LookRotation(lookDir.normalized);

        // 現在の回転と目標の角度をデバッグ用に取得
        float currentY = transform.eulerAngles.y;
        float targetY = targetRot.eulerAngles.y;

        // 補間による回転
        transform.rotation = Quaternion.Slerp(
            transform.rotation, 
            targetRot, 
            Time.deltaTime * rotationSpeed
        );

        // 追い越しが発生していないかログで確認可能
        // Debug.Log($"Rotation Updated: CurrY:{currentY:F1} TargetY:{targetY:F1} Dist:{lookDir.magnitude:F3}");
    }
}

    private bool CalculateAndSetPaths(List<Vector3> destinations)
    {
        Queue<Vector3> pathCorners = new();
        var startPos = transform.position;
        foreach(var destination in destinations)
        {
            NavMeshPath path = new NavMeshPath();
            if (NavMesh.CalculatePath(startPos, destination, NavMesh.AllAreas, path))
            {
                // インデックス0は現在地なので1から開始
                for (int i = 1; i < path.corners.Length; i++) pathCorners.Enqueue(path.corners[i]);
                if ( pathCorners.Count > 0 )
                {
                    startPos = pathCorners.LastOrDefault();
                }
            }
            else
            {
                // すべての経路が成功しないとNG.
                pathCorners.Clear();
                break;
            }
        }

        if (pathCorners.Count > 0 )
        {
            _currentTargetPos = pathCorners.Dequeue();
            _pathCorners = pathCorners;
            return true;
        }
        
        return false;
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

    // パス上の距離に応じた座標を返すヘルパー
    private Vector3 CalculatePointOnPath(List<Vector3> corners, float distanceToTravel)
    {
        if (corners == null || corners.Count == 0) return transform.position;
        if (corners.Count == 1) return corners[0];

        float remainingDist = distanceToTravel;
        
        // パスの各区間を走査
        for (int i = 0; i < corners.Count - 1; i++)
        {
            Vector3 start = corners[i];
            Vector3 end = corners[i + 1];
            float segDist = Vector3.Distance(start, end);

            if (remainingDist <= segDist)
            {
                // この区間内に目標点がある
                Vector3 dir = (end - start).normalized;
                return start + dir * remainingDist;
            }

            remainingDist -= segDist;
        }

        // 距離がパス全長を超えている場合は終点を返す
        return corners[corners.Count - 1];
    }

    private float CalculatePathLength(List<Vector3> corners)
    {
        var pathLength = 0f;
        // パスの各区間を走査
        for (int i = 0; i < corners.Count - 1; i++)
        {
            Vector3 start = corners[i];
            Vector3 end = corners[i + 1];
            pathLength += Vector3.Distance(start, end);
        }

        return pathLength;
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

        // 移動開始の精度を上げたいので移動キューが積まれている場合も更新する.
        var hasEnqueue = _inputQueue.Count > 0;

        // 状態が変化したか、移動中に大きな変化があった場合のみ送信
        if (hasEnqueue || hasStateChanged || hasTransformChanged)
        {
            _networkState.Value = currentState;
            _networkState.SetDirty(true);
            _lastSentState = currentState;
        }
    }
    
    private void ApplyTransformSync()
    {
        // Serverでない(Hostでない)場合はバッファリングで補正をかける.
        if (!IsServer)
        {
            // GameNetworkControllerから現在の補間遅延を取得
            var interpolationDelay = GameNetworkController.Instance != null ? GameNetworkController.Instance.CurrentInterpolationDelay : 0.1f;

            double renderTime = NetworkManager.ServerTime.Time - (double)interpolationDelay;

            // バッファが空なら何もしない
            if (_stateBuffer.Count == 0) return;

            // バッファの最も古いデータよりもさらに過去の時間を要求している場合 (初期化直後など)
            // またはデータが1つしかない場合
            if (_stateBuffer[0].Timestamp > renderTime || _stateBuffer.Count == 1)
            {
                var state = _stateBuffer[0];
                transform.position = state.Position;
                if (state.Forward.sqrMagnitude > 0.001f)
                {
                    transform.rotation = Quaternion.LookRotation(state.Forward);
                }
                return;
            }

            // 範囲検索
            for (int i = 0; i < _stateBuffer.Count - 1; i++)
            {
                if (_stateBuffer[i].Timestamp <= renderTime && _stateBuffer[i + 1].Timestamp >= renderTime)
                {
                    CharacterState lhs = _stateBuffer[i];
                    CharacterState rhs = _stateBuffer[i + 1];

                    // 補間係数
                    double range = rhs.Timestamp - lhs.Timestamp;
                    float t = 0f;
                    if (range > 0.0001)
                    {
                        t = (float)((renderTime - lhs.Timestamp) / range);
                    }

                    transform.position = Vector3.Lerp(lhs.Position, rhs.Position, t);

                    if (lhs.Forward.sqrMagnitude > 0.001f && rhs.Forward.sqrMagnitude > 0.001f)
                    {
                        Quaternion lhsRot = Quaternion.LookRotation(lhs.Forward);
                        Quaternion rhsRot = Quaternion.LookRotation(rhs.Forward);
                        transform.rotation = Quaternion.Slerp(lhsRot, rhsRot, t);
                    }

                    // 使い終わった古いバッファを削除
                    if (i > 0)
                    {
                        _stateBuffer.RemoveRange(0, i);
                    }
                    return;
                }
            }

            // 未来のデータがない場合は最新に寄せる
            {
                var state = _stateBuffer[_stateBuffer.Count - 1];
                transform.position = Vector3.Lerp(transform.position, state.Position, Time.deltaTime * 10f);
                if (state.Forward.sqrMagnitude > 0.001f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(state.Forward);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * rotationSpeed);
                }
            }
        }
    }
}
