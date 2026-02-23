using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using R3;
using Unity.Cinemachine;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

// プレイヤーの同期用構造体.
public struct CharacterState : INetworkSerializable
{
    public Vector3 Position;
    public Vector3 Forward;
    public bool IsMoving;
    public float Speed;
    public Vector3 StartPosition;
    public Vector3 TargetPosition;
    public double StartServerTime;

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Position);
        serializer.SerializeValue(ref Forward);
        serializer.SerializeValue(ref IsMoving);
        serializer.SerializeValue(ref Speed);
        serializer.SerializeValue(ref StartPosition);
        serializer.SerializeValue(ref TargetPosition);
        serializer.SerializeValue(ref StartServerTime);
    }
}

[RequireComponent(typeof(PlayerInput))] // Input Systemのコンポーネントを必須に
public class NetworkPlayer : NetworkBehaviour
{
    [Header("Movement Settings")]
    [SerializeField] private float moveSpeed = 5f;
    [SerializeField] private float rotationSpeed = 15f;
    [SerializeField] private float stopDistance = 0.1f;
    [SerializeField] private float interpolationTime = 0.08f;
    [SerializeField] private float correctionSpeed = 1.0f; // サーバー位置への補正速度
    [SerializeField] private float teleportThreshold = 5.0f; // 強制同期する距離の閾値
    [SerializeField] private float inputDelay = 0.1f; // 入力遅延時間

    private readonly CompositeDisposable _disposables = new();
    private readonly NetworkVariable<CharacterState> _networkState = new(writePerm: NetworkVariableWritePermission.Server);
    private readonly SerializableReactiveProperty<CharacterState> _stateRP = new ();
    public ReadOnlyReactiveProperty<CharacterState> OnStateChanged => _stateRP;
    public CharacterState CurrentState => _stateRP.Value;

    // Input System
    private PlayerInputActions _inputActions;
    private Camera _mainCamera;

    // 経路制御用
    private Queue<Vector3> _pathCorners = new();
    private Vector3 _currentTargetPos;
    private Vector3 _visualVelocity;
    private Vector3 _lastServerPos;
    private Vector3 _netStartPosition;
    private Vector3 _netTargetPosition;
    private double _netStartTime;
    private double _localStartTime;
    private Vector3[] _syncedPathCorners;
    private double _lastProcessedStartTime = -1.0;
    
    [SerializeField]
    private PlayerVisuals _playerVisuals;
    public PlayerVisuals PlayerVisuals => _playerVisuals;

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

                // 他人のキャラの場合、移動パスを更新する
                if (!IsServer)
                {
                    // 新しい移動命令かチェック (StartServerTimeが更新されたか)
                    if (state.StartServerTime > _lastProcessedStartTime)
                    {
                        _lastProcessedStartTime = state.StartServerTime;
                        
                        NavMeshPath path = new NavMeshPath();
                        if (state.IsMoving && NavMesh.CalculatePath(state.StartPosition, state.TargetPosition, NavMesh.AllAreas, path))
                        {
                            _syncedPathCorners = path.corners;
                        }
                        else
                        {
                            _syncedPathCorners = new Vector3[] { state.StartPosition, state.TargetPosition };
                        }
                    }
                }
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

        if (IsOwner)
        {
            // 1. シーン内の CinemachineCamera を探す
            var vcam = GameObject.FindAnyObjectByType<CinemachineCamera>();

            if (vcam != null)
            {
                // 2. 自分の Transform を追跡対象に設定
                // v3 では Target.TrackingTarget を使います
                vcam.Target.TrackingTarget = this.transform;
                
                // もし Rotation Control を使っていて、自分を常に向いてほしい場合はこちらも設定
                // vcam.Target.LookAtTarget = this.transform; 

                Debug.Log($"[Camera] {gameObject.name} をカメラターゲットに設定しました。");
            }
            else
            {
                Debug.LogWarning("[Camera] シーン内に CinemachineCamera が見つかりませんでした。");
            }
        }

        // 初期値の適用
        _lastServerPos = transform.position;
        _currentTargetPos = transform.position;

        // 
        _stateRP.Value = _networkState.Value;
        
        // 見た目の初期化_
        var colorChanger = GetComponentInChildren<MaterialColorChanger>();
        if ( IsOwner )
        {
            colorChanger.ChangeColor( Color.blue, true);
        }
        else
        {
            colorChanger.ChangeColor( Color.gray, true);
        }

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
        // 物理・座標移動ロジック
        // Server(Host) または Owner(Client) の場合は自分で移動計算を行う (Client Prediction)
        if (IsServer || IsOwner) 
        {
            ProcessMovement();
        }
        
        // サーバーによるステート確定と同期
        if (IsServer) 
        {
            UpdateServerState();
        }
        else
        {
            // クライアント側の処理
            if (IsOwner)
            {
                // 自分のキャラはサーバー位置とのズレが大きすぎるときだけ補正 (Reconciliation)
                ApplyOwnerCorrection();
            }
            else
            {
                // 他人のキャラはサーバー位置へ補間 (Interpolation)
                ApplyTransformSync();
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
            // 入力遅延 (Input Delay)
            if (inputDelay > 0f)
            {
                await UniTask.Delay(TimeSpan.FromSeconds(inputDelay), cancellationToken: this.GetCancellationTokenOnDestroy());
            }

            // 1. 先行予測: クライアント・ホスト共に即座に経路計算して移動開始
            bool hasPath = CalculateAndSetPath(hit.point);

            if (hasPath)
            {
                _localStartTime = NetworkManager.ServerTime.Time;

                if (IsServer)
                {
                    // Hostの場合はRPCを送らず直接値を更新して二重実行を防ぐ
                    _netStartPosition = transform.position;
                    _netTargetPosition = hit.point;
                    _netStartTime = NetworkManager.ServerTime.Time;
                }
                else
                {
                    // 2. クライアントの場合: サーバー側へ通知
                    RequestMoveRpc(hit.point);
                }
            }
        }
        await UniTask.CompletedTask;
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
        if (!IsMoving()) return;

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

    private bool IsMoving()
    {
        // 現在地とターゲットの水平距離
        Vector3 dist = _currentTargetPos - transform.position;
        dist.y = 0;
        
        return _pathCorners.Count > 0 || (dist.magnitude > stopDistance);
    }

    [Rpc(SendTo.Server)]
    private void RequestMoveRpc(Vector3 destination)
    {
        // サーバー側での経路計算とバリデーション
        if (CalculateAndSetPath(destination))
        {
            _netStartPosition = transform.position;
            _netTargetPosition = destination;
            _netStartTime = NetworkManager.ServerTime.Time;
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
            
            // 予測位置計算（Reconciliation）のためにパスを保存
            _syncedPathCorners = path.corners;
            
            return true;
        }
        return false;
    }

    private void UpdateServerState()
    {
        var moving = IsMoving();

        var newState = new CharacterState
        {
            Position = transform.position,
            Forward = transform.forward,
            IsMoving = moving,
            Speed = moving ? 1.0f : 0.0f,
            StartPosition = _netStartPosition,
            TargetPosition = _netTargetPosition,
            StartServerTime = _netStartTime
        };

        _networkState.Value = newState;

        // サーバー自身はOnValueChangedが発火しないため直接更新.
        _stateRP.Value = newState;
    }

    private void ApplyTransformSync()
    {
        // Serverでない(Hostでない)場合は送られてきた_lastServerPosを元に移動.
        // Ownerでない(自分以外のプレイヤー)場合のみ補間を行う.
        if (!IsServer && !IsOwner)
        {
            // 理想座標を計算
            Vector3 idealPos = CalculatePositionOnPath();
            transform.position = Vector3.SmoothDamp(transform.position, idealPos, ref _visualVelocity, interpolationTime);

            Vector3 forward = _networkState.Value.Forward;
            if (forward.sqrMagnitude > 0.001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(forward);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * rotationSpeed);
            }
        }
    }

    private Vector3 CalculatePositionOnPath()
    {
        var state = CurrentState;

        // 修正: Ownerの場合はサーバーのIsMovingが届く前でも、ローカルのパス情報があれば計算を行う
        bool isMoving = IsOwner ? (_syncedPathCorners != null && _syncedPathCorners.Length >= 2) : state.IsMoving;

        // 移動していない、またはパス情報がない場合は同期された位置（停止位置）を返す
        if (!isMoving || _syncedPathCorners == null || _syncedPathCorners.Length < 2)
        {
            return state.Position;
        }

        double startTime = IsOwner ? _localStartTime : state.StartServerTime;
        double elapsed = NetworkManager.ServerTime.Time - startTime;
        if (elapsed < 0) elapsed = 0;

        float distanceToTravel = (float)elapsed * moveSpeed;
        float currentDist = 0f;

        for (int i = 0; i < _syncedPathCorners.Length - 1; i++)
        {
            Vector3 p1 = _syncedPathCorners[i];
            Vector3 p2 = _syncedPathCorners[i + 1];
            float dist = Vector3.Distance(p1, p2);

            if (currentDist + dist >= distanceToTravel)
            {
                float t = (distanceToTravel - currentDist) / dist;
                return Vector3.Lerp(p1, p2, t);
            }

            currentDist += dist;
        }

        // 距離を超えている場合は最後の地点
        return _syncedPathCorners[_syncedPathCorners.Length - 1];
    }

    private void ApplyOwnerCorrection()
    {
        // 1. 【重要】過去の点ではなく、サーバー時刻から算出した「今いるべき理想の座標」を計算
        Vector3 idealPos = CalculatePositionOnPath();
        
        // 2. 理想座標とのズレをチェック
        float dist = Vector3.Distance(transform.position, idealPos);
        
        if (dist < 0.5f) return;

        if (dist > teleportThreshold)
        {
            transform.position = idealPos;
        }
        else
        {
            // 理想の位置（未来）に向かって補正する
            transform.position = Vector3.Lerp(transform.position, idealPos, Time.deltaTime * correctionSpeed);
        }
    }
}
