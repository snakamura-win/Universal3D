using UnityEngine;
using R3;
using Unity.Cinemachine;

public class PlayerVisuals : MonoBehaviour
{
    [Header("Settings")]
    [SerializeField] private NetworkPlayer _networkPlayer;
    [SerializeField] private float dampTime = 0.1f;

    private GameObject _visualPrefab;

    private Animator _animator;
    private readonly CompositeDisposable _disposables = new();

    private Vector3 _lastPosition;

    public void SetUp( GameObject visualPrefab)
    {
        _visualPrefab = visualPrefab;
        // 1. 自分 (PlayerVisuals) の子としてモデルを生成
        if (_visualPrefab != null)
        {
            // transform を親に指定して生成
            var model = Instantiate(_visualPrefab, transform);
            
            // モデル側のローカル座標をリセット
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            
            _animator = model.GetComponent<Animator>();
        }

        // 初期位置を保存
        if (_networkPlayer != null)
        {
            _lastPosition = _networkPlayer.transform.position;
        }

        if (_networkPlayer.IsOwner)
        {
            // 1. シーン内の CinemachineCamera を探す
            var vcam = GameObject.FindAnyObjectByType<CinemachineCamera>();

            if (vcam != null)
            {
                // 2. 自分の Transform を追跡対象に設定
                // v3 では Target.TrackingTarget を使います
                vcam.Target.TrackingTarget = _networkPlayer.transform;
                
                // もし Rotation Control を使っていて、自分を常に向いてほしい場合はこちらも設定
                // vcam.Target.LookAtTarget = this.transform; 

                Debug.Log($"[Camera] {gameObject.name} をカメラターゲットに設定しました。");
            }
            else
            {
                Debug.LogWarning("[Camera] シーン内に CinemachineCamera が見つかりませんでした。");
            }
        }
    }

    private void Update()
    {
        if (_animator == null || _networkPlayer == null) return;

        // 実際の移動量から速度を計算してアニメーションに反映する
        var currentPos = _networkPlayer.transform.position;
        var dist = (currentPos - _lastPosition).magnitude;
        var speed = dist / Time.deltaTime;

        // 閾値判定: 少しでも動いていれば走り(1.0)とする
        float targetSpeed = speed > 0.1f ? 1.0f : 0.0f;
        
        // Animatorへ反映
        _animator.SetFloat("Speed", targetSpeed, dampTime, Time.deltaTime);

        _lastPosition = currentPos;
    }

    private void OnDestroy()
    {
        _disposables.Dispose();
    }
}