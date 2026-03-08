using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using R3;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

public struct PlyaerInitialData : INetworkSerializable, IEquatable<PlyaerInitialData>
{
    private byte _teamId;
    public GameConfig.Team Team => (GameConfig.Team)_teamId;

    public PlyaerInitialData(GameConfig.Team team)
    {
        _teamId = (byte)team;
    }

    public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
    {
        serializer.SerializeValue(ref _teamId);
    }

    public bool Equals(PlyaerInitialData other)
    {
        return _teamId == other._teamId;
    }

    public bool InValid()
    {
        // Teamだけのチェックで簡易チェック.
        return (Team==GameConfig.Team.Team_InValid);
    }
}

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
public class NetworkPlayer : NetworkBehaviour, ITarget
{
    [SerializeField]
    private GameObject _collider;

    [Header("Movement Settings")]
    [SerializeField] private float moveSpeed = 5f;
    [SerializeField] private float inputDelay = 0.1f; // 100msの入力遅延
    [SerializeField] private float rotationSpeed = 15f;
    [SerializeField] private float stopDistance = 0.1f;

    private readonly CompositeDisposable _disposables = new();

    private readonly NetworkVariable<PlyaerInitialData> _initialData = new(writePerm: NetworkVariableWritePermission.Server);
    private readonly NetworkVariable<CharacterState> _networkState = new(writePerm: NetworkVariableWritePermission.Server);
    private readonly SerializableReactiveProperty<CharacterState> _stateRP = new ();
    public ReadOnlyReactiveProperty<CharacterState> OnStateChanged => _stateRP;
    public CharacterState CurrentState => _stateRP.Value;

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

    private Vector3 _lastServerPos;
    
    [SerializeField]
    private PlayerVisuals _playerVisuals;
    public PlayerVisuals PlayerVisuals => _playerVisuals;

    private float _serverTickTimer = 0f;
    // 1秒間に20回送信する (50ミリ秒に1回)
    private const float ServerTickRate = 1f / 20f;

    private CharacterState _lastSentState;
    private GameConfig.Team _team;
    public GameConfig.Team Team => _team;

    // HP管理
    private readonly NetworkVariable<int> _hp = new(100, writePerm: NetworkVariableWritePermission.Server);
    public bool IsDead => _hp.Value <= 0;

    // 攻撃・追従用
    private ITarget _chaseTarget;
    private Vector3 _lastChaseTargetPos;
    private float _attackTimer;
    private const float AttackInterval = 1.0f;
    private const float AttackRange = 1.0f;

    public void SetDamage(int damage)
    {
        if (IsServer)
        {
            int current = _hp.Value;
            int next = Mathf.Max(0, current - damage);
            if (current != next)
            {
                _hp.Value = next;
            }
            // いったん無敵.
            _hp.Value = 100;
        }
    }

    public NetworkTargetData GetTargetData()
    {
        return new NetworkTargetData { NetworkObjectId = NetworkObjectId, TargetIndex = -1 };
    }

    private void Awake()
    {
        _inputActions = new PlayerInputActions();
        _mainCamera = Camera.main;
    }

    private double _startClientTime;

    // Serverで生成時に初期化.
    public void SetUpServer(GameConfig.Team team)
    {
        // 初期化専用のNetworkVariableの初期化(ここでのみ値を変更します)
        _initialData.Value = new PlyaerInitialData(team);
    }

    public override void OnNetworkSpawn()
    {
        // Spawn時にすでにNetworkVariableがセットせれているかをチェック.
        if ( _initialData.Value.InValid())
        {
            // まだセットされていないようであれば購読する.
            _initialData.OnValueChanged += OnInitialDataChanged;
        }
        else
        {
            InitializeClient();
        }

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
        _team = _initialData.Value.Team;
        _stateRP.Value = _networkState.Value;
    }

    public override void OnNetworkDespawn()
    {
        _disposables.Dispose();
        _stateRP.Dispose();
        base.OnNetworkDespawn();

        var gameController = GameController.Instance;
        if ( gameController != null )
        {
            gameController.UnRegisterPlayer(this);
        }
    }

    private void OnInitialDataChanged<T>( T oldData, T newData)
    {
        if( !_initialData.Value.InValid())
        {
            InitializeClient();

            // 初期購読がおわったので監視をはずす.
            _initialData.OnValueChanged -= OnInitialDataChanged;
        }
    }

    public void InitializeClient()
    {
        if (_team != GameConfig.Team.Team_InValid )
        {
            // すでに初期データがセットされていたらなにもしない.
            return;
        }

        _team = _initialData.Value.Team;
       
        var gameController = GameController.Instance;
        gameController?.RegisterAndInitialPlayer(this);
    }

    private void Update()
    {
        // 1. スケジューラー（時間軸）の処理
        CheckSchedule();

        // 2. 移動計算
        if (IsServer) 
        {
            ProcessMovement();

            _serverTickTimer += Time.unscaledDeltaTime;
            if (_serverTickTimer >= ServerTickRate )
            {
                _serverTickTimer -= ServerTickRate; //　タイマーをリセット.
                UpdateChaseLogic(); // 追従・攻撃ロジック
                UpdateServerState();
            }
        }
        else
        {
            ProcessMovement();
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
                var diff = NetworkManager.ServerTime.Time - command.ScheduledStartTime;
                // if (diff > 0f)
                // {
                //     // input Delayに間に合わなかった.
                //     Debug.Log($"<color=red>input delay over diff:{diff}</color>");
                // }
                // else
                // {
                //     // input Delayに間に合った.
                //     Debug.Log($"<color=green>input delay fast diff:{-diff}</color>");
                // }

                // サーバーは移動開始時に、その詳細をOwnerへ通知して補正させる
                if (CalculateAndSetPath(command.Destination))
                {
                    var clientStartTime = command.ScheduledStartTime;
                    PathCorrectionRpc(transform.position, command.Destination, NetworkManager.ServerTime.Time);
                }
            }
            else
            {
                // if (!IsOwner)
                // {
                //     var diff = NetworkManager.ServerTime.Time - command.ScheduledStartTime;
                //     if (diff > 0f)
                //     {
                //         // input Delayに間に合わなかった.
                //         Debug.Log($"<color=red>input delay over diff:{diff}</color>");
                //     }
                //     else
                //     {
                //         // input Delayに間に合った.
                //         Debug.Log($"<color=green>input delay fast diff:{-diff}</color>");
                //     }
                // }
                
                // 各クライアントプレイヤーの予測移動開始.
                _startClientTime = NetworkManager.ServerTime.Time;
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

        int originalLayer = _collider.layer;

        // 自分をいったん無視レイヤーへ移動.
        _collider.layer = LayerMask.NameToLayer("Ignore Raycast");
        // Player/Map/Minionのみ対象.
        int layerMask = LayerMask.GetMask("Player", "Map", "Minion");

        if (Physics.Raycast(ray, out var hit, Mathf.Infinity, layerMask))
        {
            double currentServerTime = NetworkManager.ServerTime.Time;
            
            // ターゲット（敵）をクリックしたか判定
            var layer = hit.collider.gameObject.layer;
            int playerMask = LayerConstants.Masks.Player;
            int minionMask = LayerConstants.Masks.Minion;
            
            ITarget target = null;
            if ( ((1 << hit.collider.gameObject.layer) & playerMask) != 0 )
            {
                //Debug.LogError($"Target Clicked Player:{hit.collider.gameObject}");
                // Colliderの一つ上の階層にITargetをもっている。
                var parent = hit.collider.transform.parent;
                target = parent.GetComponentInParent<ITarget>();
            }
            else if (((1 << hit.collider.gameObject.layer) & minionMask) != 0 )
            {
                //Debug.LogError($"Target Clicked Minion:{hit.collider.gameObject}");
                // Colliderの二つ上の階層にITargetをもっている。
                var parent = hit.collider.transform.parent.parent;
                target = parent.GetComponentInParent<ITarget>();
            }

            if (target != null && target.transform != transform)
            {
                Debug.Log($"Target Clicked target:{target}");
                // 攻撃・追従リクエスト
                RequestAttackRpc(target.GetTargetData(), currentServerTime);
            }
            else
            {
                // 通常移動リクエスト
                RequestMoveRpc(hit.point, currentServerTime);

                if (!IsServer)
                {
                    // クライアントも予測移動のためにキューに積む
                    EnqueueMove(hit.point, currentServerTime + inputDelay);
                }
            }
        }

        // 自分のレイヤーを元に戻す.
        _collider.layer = originalLayer;

        await UniTask.CompletedTask;
    }

    // クライアントからサーバーへ移動通知 (RPC)
    [Rpc(SendTo.Server)]
    private void RequestMoveRpc(Vector3 destination, double clientInputTime)
    {
        // クライアントがRPCを叩いてから届くまでの時間.
        //Debug.LogWarning($"RequestMoveRpc diff:{NetworkManager.ServerTime.Time-clientInputTime}");

        double targetStartTime = clientInputTime + inputDelay;
       
        // サーバー側でもキューに積む
        EnqueueMove(destination, targetStartTime);

        // 通常移動がリクエストされたら、攻撃ターゲットは解除（キャンセル）
        _chaseTarget = null;

        // クライアントから来たRPCを他のクライアントに流す.
        RequestMoveSendClinetRpc(destination, clientInputTime);
    }

    // 経路補正 (Server -> OtherClient)
    [Rpc(SendTo.Everyone)]
    private void RequestMoveSendClinetRpc(Vector3 destination, double clientInputTime)
    {
        // Host または 自身であればなにもしない.
        if ( IsServer || IsOwner ) return;

        double targetStartTime = clientInputTime + inputDelay;

        EnqueueMove(destination, targetStartTime);
    }

    // キューへの蓄積
    private void EnqueueMove(Vector3 destination, double startTime)
    {
        _inputQueue.Enqueue(new MoveCommand 
        { 
            Destination = destination, 
            ScheduledStartTime = startTime 
        });
    }

    // 攻撃・追従リクエスト (Client -> Server)
    [Rpc(SendTo.Server)]
    private void RequestAttackRpc(NetworkTargetData targetData, double clientInputTime)
    {
        // ターゲットを解決してセット
        _chaseTarget = ResolveTarget(targetData);
        
        // 移動キューをクリアして現在の移動をキャンセル
        _inputQueue.Clear();
        _pathCorners.Clear();
        _currentTargetPos = transform.position;

        // 初回の経路計算
        if (_chaseTarget != null)
        {
            UpdateChasePath();
        }
    }

    // サーバー: 追従と攻撃のメインロジック
    private void UpdateChaseLogic()
    {
        if (_chaseTarget == null || _chaseTarget.IsDead)
        {
            _chaseTarget = null;
            return;
        }

        float dist = Vector3.Distance(transform.position, _chaseTarget.transform.position);

        if (dist <= AttackRange)
        {
            Debug.Log($"Player Chasing Attack target:{_chaseTarget} _attackTimer:{_attackTimer}");
            // 【攻撃範囲内】
            // 移動中なら停止
            if (_pathCorners.Count > 0 || IsActuallyMoving())
            {
                Debug.Log($"Player Chasing Attack PathClear target:{_chaseTarget}");
                _pathCorners.Clear();
                _currentTargetPos = transform.position;
            }

            // ターゲットの方を向く
            Vector3 dir = _chaseTarget.transform.position - transform.position;
            dir.y = 0;
            if (dir.sqrMagnitude > 0.001f)
            {
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), Time.deltaTime * rotationSpeed);
            }

            // 攻撃実行
            _attackTimer += Time.unscaledDeltaTime;
            if (_attackTimer >= AttackInterval)
            {
                _attackTimer = 0f;
                int damage = UnityEngine.Random.Range(50, 100);
                _chaseTarget.SetDamage(damage);
                Debug.Log($"Player Attack target:{_chaseTarget} damage:{damage}");
                // ここで攻撃モーション再生のRPCなどを呼ぶ
            }
        }
        else
        {
            Debug.Log($"Player Chasing target:{_chaseTarget}");

            // 【追従中】
            // 追従中も攻撃間隔は更新しつづける。（次回範囲にはいったら即攻撃できるように）
            _attackTimer += Time.unscaledDeltaTime;

            // ターゲットが一定以上動いたら経路再計算
            if (Vector3.Distance(_chaseTarget.transform.position, _lastChaseTargetPos) > 1.0f)
            {
                UpdateChasePath();
            }
        }
    }

    private void UpdateChasePath()
    {
        _lastChaseTargetPos = _chaseTarget.transform.position;
        // ターゲット位置へ移動開始（サーバー側で経路セット＆クライアントへ補正通知）
        if (CalculateAndSetPath(_lastChaseTargetPos))
        {
            PathCorrectionRpc(transform.position, _lastChaseTargetPos, NetworkManager.ServerTime.Time);
        }
    }

    private ITarget ResolveTarget(NetworkTargetData data)
    {
        if (NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(data.NetworkObjectId, out var netObj))
        {
            if (data.TargetIndex == -1) return netObj.GetComponent<ITarget>();
            var wave = netObj.GetComponent<NetworkMinionWave>();
            if (wave != null) return wave.GetMinionBehaviour(data.TargetIndex);
        }
        return null;
    }

    // 経路補正 (Server -> 全クライアントへ)
    [Rpc(SendTo.ClientsAndHost)]
    private void PathCorrectionRpc(Vector3 startPos, Vector3 targetPos, double startServerTime)
    {
        if (!IsServer) return;

        // クライアントが移動を始めてからRPCが届くまでの時間差.
        var diffLocal = NetworkManager.ServerTime.Time - _startClientTime;
        // サーバーが移動を始めてからRPCが届くまでの時間差.
        var diffServer = NetworkManager.ServerTime.Time - startServerTime;
        // サーバーとクライアントで移動始めた時間差.
        var diff = startServerTime - _startClientTime;
 //       Debug.Log($"<color=green>PathRpc local:{diffLocal} server:{diffServer} diff:{diff}</color>");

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
}
