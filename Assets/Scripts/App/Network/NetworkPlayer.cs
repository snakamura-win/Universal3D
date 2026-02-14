using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace App
{
    public class NetworkPlayer : NetworkBehaviour
    {
        private bool IsClientSpawn = false;
        private bool IsClientReady = false;
        private float timer = 0f;
        public float tickInterval = 0.05f; // 20Hz

        private MeshRenderer _renderer = null;

        public void Awake()
        {
            _renderer = GetComponentInChildren<MeshRenderer>();
        }

        // Server/Clientともに生成時によばれる_
        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                // 初期設定_
                InitializeSpawn();
            }

            if (IsClient)
            {
                IsClientSpawn = true;

                // クライアントは準備整うまで表示をやめる_
                _renderer.enabled= false;

                // 初期パラメータの要求RPC
                ReqestPlayerFirstPositionRpc();
            }
            
            Debug.Log($"OnNetworkSpawn IsServer:{IsServer} IsClient:{IsClient} IsOwner:{IsOwner} ClientId:{this.OwnerClientId}");
        }

        public override void OnNetworkDespawn()
        {
            
        }

        private void InitializeSpawn()
        {
            // 初期はいったんランダム_
            transform.position = new Vector3(Random.Range(-3f, 3f), 1f, Random.Range(-3f, 3f));
        }

        private void Update()
        {
            timer += Time.deltaTime;

            if (IsClient && IsClientSpawn && IsClientReady && !_renderer.enabled)
            {
                // Spawn済み && 初期パラメータセット済みなら描画開始_
                _renderer.enabled= true;

                // カメラもここでアタッチする_
                var playerCamera = gameObject.AddComponent<PlayerCamera>();
                var playerInput = gameObject.GetComponent<PlayerInput>();
                playerCamera.SetInput(playerInput);
                playerCamera.target = transform;
                playerCamera.cameraToControl = Camera.main;
            }

            SyncServerPos();
        }

        // Server→Clientへ定期的に位置同期_
        private void SyncServerPos()
        {
            if (IsServer)
            {
                if (timer >= tickInterval)
                {
                    timer = 0f;
                    SyncPlayerPositionRpc(transform.position);
                }
            }
        }

        public void SyncPlayerMoveTaregt(Vector3 targetPos)
        {
            if ( IsClient )
            {
                SyncPlayerMoveTargetRpc(targetPos);
            }
        }

        // パケロスなしでターゲットに移動先を通知
        [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
        private void SyncPlayerMoveTargetRpc(Vector3 targetPos)
        {
            // 経路計算のためのTargetPosを受け取って経路計算を行う.
            var controller = GetComponent<PlayerController>();
            controller.SetTragetPos(targetPos);
            Debug.Log($"SyncPlayerMoveTargetRpc:{targetPos} ClientId:{this.OwnerClientId}");
        }

        // パケロスなしで初回の位置同期を要求_
        [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
        private void ReqestPlayerFirstPositionRpc()
        {
            // 初回位置同期をクライアントへ通知_
            SyncPlayerFirstPositionRpc(transform.position);
            Debug.Log($"ReqestPlayerFirstPositionRpc ClientId:{this.OwnerClientId}");
        }

        // 初回はパケロスなしでクライアントに位置同期
        [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
        private void SyncPlayerFirstPositionRpc(Vector3 pos)
        {
            if( !IsClientReady )
            {
                transform.position = pos;
                IsClientReady = true;
            }

            Debug.Log($"SyncPlayerFirstPositionRpc:{pos} ClientId:{this.OwnerClientId}");
        }

        // パケロス許容でクライアントに現在位置を同期
        [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
        private void SyncPlayerPositionRpc(Vector3 pos)
        {
            // いったん補完なしで
            transform.position = pos;

            //Debug.Log($"SyncPlayerPositionRpc:{pos}");
        }
    }
}