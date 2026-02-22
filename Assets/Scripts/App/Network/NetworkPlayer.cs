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

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref Position);
        serializer.SerializeValue(ref Forward);
        serializer.SerializeValue(ref IsMoving);
        serializer.SerializeValue(ref Speed);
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
            })
            .AddTo(_disposables);

        // Owner（自分）だけが入力を受け付ける
        if (IsOwner)
        {
            _inputActions.Player.Enable();
            
            // Observable.FromEvent<TDelegate, TEventArgs>
            Observable.FromEvent<System.Action<InputAction.CallbackContext>, InputAction.CallbackContext>(
                h => context => h(context), // conversion: 内部のActionをInputSystemのDelegateに変換
                h => _inputActions.Player.Click.performed += h, // addHandler: 登録
                h => _inputActions.Player.Click.performed -= h  // removeHandler: 解除（これが抜けていました）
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
        //if (IsOwner || IsServer) ProcessMovement();
        if (IsServer) ProcessMovement();
        
        // サーバーによるステート確定と同期
        if (IsServer) UpdateServerState();
        
        // クライアント側の座標補間（見た目のみ）
        ApplyTransformSync();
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
            // スクリーンがクリックされたのでサーバー側へ通知.
            RequestMoveRpc(hit.point);
        }
        await UniTask.Yield();
    }

    // yは考慮しない.
    private Vector3 directionToTarget()
    {
        Vector3 direction = (_currentTargetPos - transform.position);
        direction.y = 0f;

        return direction;
    }

    private void ProcessMovement()
    {
        if (!IsMoving()) return;

        // 目標地点への移動ベクトル
        Vector3 direction = directionToTarget();

        if (direction.magnitude < stopDistance)
        {
            if (_pathCorners.Count > 0)
            {
                _currentTargetPos = _pathCorners.Dequeue();
            }
            else
            {
                // IsMovingで弾いているはずなのでここに到達する時点でエラー.
                Debug.LogError($"ProcessMovement is Stop magnitude:{direction.magnitude}");
                return;
            }
        }

        // 実際の移動（自前）
        transform.position += direction.normalized * moveSpeed * Time.deltaTime;
        
        // 向きの更新
        if (direction.sqrMagnitude > 0.001f)
        {
            Quaternion targetRot = Quaternion.LookRotation(direction.normalized);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * rotationSpeed);
        }
    }

    private bool IsMoving()
    {
        return _pathCorners.Count > 0 || (directionToTarget().magnitude > stopDistance);
    }

    [Rpc(SendTo.Server)]
    private void RequestMoveRpc(Vector3 destination)
    {
        // サーバー側での経路計算とバリデーション
        CalculateAndSetPath(destination);
    }

    private void CalculateAndSetPath(Vector3 destination)
    {
        NavMeshPath path = new NavMeshPath();
        if (NavMesh.CalculatePath(transform.position, destination, NavMesh.AllAreas, path))
        {
            _pathCorners.Clear();
            // インデックス0は現在地なので1から開始
            for (int i = 1; i < path.corners.Length; i++) _pathCorners.Enqueue(path.corners[i]);
            if (_pathCorners.Count > 0) _currentTargetPos = _pathCorners.Dequeue();
        }
    }

    private void UpdateServerState()
    {
        var moving = IsMoving();

        var newState = new CharacterState
        {
            Position = transform.position,
            Forward = transform.forward,
            IsMoving = moving,
            Speed = moving ? 1.0f : 0.0f
        };

        _networkState.Value = newState;

        // サーバー自身はOnValueChangedが発火しないため直接更新.
        _stateRP.Value = newState;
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
