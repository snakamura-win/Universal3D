using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

public class PlayerCamera : MonoBehaviour
{
    [Header("追従対象")]
    public Transform target;             // プレイヤーのTransform
    public Camera cameraToControl;       // 外部に置いたCamera

    [Header("カメラ設定")]
    public float followSpeed = 5f;
    public float zoomSpeed = 5f;
    public float minZoom = 5f;
    public float maxZoom = 20f;

    [Header("初期設定")]
    public float initialAngle = 45f;     // 固定の上下角度
    public float initialZoom = 10f;      // 初期距離

    // PlayerInputから取得するAction
    private InputAction zoomAction;
    private float currentZoom;

    private void Awake()
    {
        currentZoom = initialZoom;
    }

    public void SetInput(PlayerInput input)
    {
        if (target == null) target = transform;

        // Actionを有効化
        zoomAction = input.actions["CameraZoom"];
    }

    private void LateUpdate()
    {
        if (target == null || cameraToControl == null) return;

        // ----------------------------
        // ズーム処理
        // ----------------------------
        if (zoomAction != null)
        {
            Vector2 zoomInput = zoomAction.ReadValue<Vector2>();
            currentZoom -= zoomInput.y * zoomSpeed;
            currentZoom = Mathf.Clamp(currentZoom, minZoom, maxZoom);
        }

        // ----------------------------
        // カメラ位置計算（俯角固定、距離に応じてYとZを調整）
        // ----------------------------
        float angleRad = Mathf.Deg2Rad * initialAngle;
        float yOffset = Mathf.Sin(angleRad) * currentZoom;
        float zOffset = -Mathf.Cos(angleRad) * currentZoom;

        Vector3 offset = new Vector3(0f, yOffset, zOffset);
        Vector3 desiredPosition = target.position + offset;

        // 滑らかに追従
        cameraToControl.transform.position = Vector3.Lerp(
            cameraToControl.transform.position,
            desiredPosition,
            followSpeed * Time.deltaTime
        );

        // Rotationを固定（俯角）
        cameraToControl.transform.rotation = Quaternion.Euler(initialAngle, 0f, 0f);
    }

    private void OnDisable()
    {
        zoomAction = null;
    }
}
