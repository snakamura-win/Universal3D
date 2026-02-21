using App;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

public class PlayerController : MonoBehaviour
{
    [SerializeField]
    private NetworkPlayer _networkPlayer;
    public float moveSpeed = 5f;

    private Vector3[] pathCorners;
    private int currentCorner = 0;
    private bool moving = false;

    // Input Action で呼び出される
    public void OnClick(InputAction.CallbackContext context)
    {
        if (!context.started) return;

        Debug.Log($"OnClick started");
        
        // OwnerのPlayer以外は入力による操作は行わない_
        if (!_networkPlayer.IsOwner) return;

        Debug.Log($"OnClick MousePos:{Mouse.current.position.ReadValue()} Camera:{Camera.main}");

        var mainCamera = Camera.main;

        Vector2 screenPos = Mouse.current.position.ReadValue();
        Ray ray = mainCamera.ScreenPointToRay(screenPos);
        if (Physics.Raycast(ray, out RaycastHit hit))
        {
            Debug.Log($"hit raycast:{hit.point}");
            
            // クライアントでは直接操作せずにサーバー側にRPC通知_
            _networkPlayer.SyncPlayerMoveTaregt(hit.point);
        }
    }

    public void SetTragetPos(Vector3 hitPoint)
    {
        NavMeshPath navPath = new NavMeshPath();
        if (NavMesh.CalculatePath(transform.position, hitPoint, NavMesh.AllAreas, navPath))
        {
            if (navPath.status == NavMeshPathStatus.PathComplete)
            {
                Debug.Log($"calculation success:{hitPoint}");
                pathCorners = navPath.corners;
                currentCorner = 0;
                moving = true;
            }
        }
    }

    void Update()
    {
        HandleMovement();
    }

    void HandleMovement()
    {
        if (!moving || pathCorners == null || currentCorner >= pathCorners.Length) return;

        var networkPlayerTransform = _networkPlayer.transform;
        Vector3 targetPos = pathCorners[currentCorner];
        // y座標は変えない
        targetPos.y = networkPlayerTransform.position.y;
        Vector3 moveDir = targetPos - networkPlayerTransform.position;
        float distanceThisFrame = moveSpeed * Time.deltaTime;

        if (moveDir.magnitude <= distanceThisFrame)
        {
            networkPlayerTransform.position = targetPos;
            currentCorner++;
            if (currentCorner >= pathCorners.Length)
                moving = false;
        }
        else
        {
            networkPlayerTransform.position += moveDir.normalized * distanceThisFrame;
            networkPlayerTransform.forward = moveDir.normalized;
        }     
    }

#if UNITY_EDITOR
void OnDrawGizmos()
    {
        if (pathCorners!=null && pathCorners.Length>0)
        {
            Gizmos.color = Color.red;
            var prefPos = pathCorners[0];

            foreach (var pos in pathCorners) {
                Gizmos.DrawLine(prefPos, pos);
                prefPos = pos;
            }
        }
    }
#endif
}
