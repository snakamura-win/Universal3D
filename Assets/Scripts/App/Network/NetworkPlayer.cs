using System.Diagnostics;
using Unity.Netcode;
using UnityEngine;

namespace App
{
    public class NetworkPlayer : NetworkBehaviour
    {
        private float timer = 0f;
        public float tickInterval = 0.05f; // 20Hz

        [SerializeField]
        private GamePlayer _gamePlayer;

        // Server/Clientともに生成時によばれる_
        public override void OnNetworkSpawn()
        {
            _gamePlayer.Initialize();

            if (IsClient)
            {
                // 初期パラメータの要求RPC
                ReqestPlayerFirstPositionRpc();
            }
            
            UnityEngine.Debug.Log($"OnNetworkSpawn IsServer:{IsServer} IsClient:{IsClient} IsOwner:{IsOwner} ClientId:{this.OwnerClientId}");
        }

        public override void OnNetworkDespawn()
        {
            
        }

        private void Update()
        {

            _gamePlayer.UpdatePlayer();

            SyncServerPos();
        }

        // Server→Clientへ定期的に位置同期_
        private void SyncServerPos()
        {
            if (IsServer)
            {
                timer += Time.unscaledDeltaTime;
                if (timer >= tickInterval)
                {
                    timer = 0f;
                    UnityEngine.Debug.Log($"SyncServerPos clientId:{this.OwnerClientId}");
                    SyncPlayerPositionRpc(transform.position);
                }
            }
        }

        public void SyncPlayerMoveTaregt(Vector3 targetPos)
        {
            if ( IsClient )
            {
                UnityEngine.Debug.Log($"SyncPlayerMoveTaregt clientId:{this.OwnerClientId}");
                SyncPlayerMoveTargetRpc(targetPos);
            }
        }

        // パケロスなしでターゲットに移動先を通知
        [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
        private void SyncPlayerMoveTargetRpc(Vector3 targetPos)
        {
            // 経路計算のためのTargetPosを受け取って経路計算を行う.
            _gamePlayer.SyncPlayerMoveTarget(targetPos);
        }

        // パケロスなしで初回の位置同期を要求_
        [Rpc(SendTo.Server, Delivery = RpcDelivery.Reliable)]
        private void ReqestPlayerFirstPositionRpc()
        {
            // 初回位置同期をクライアントへ通知_
            SyncPlayerFirstPositionRpc(transform.position);
        }

        // 初回はパケロスなしでクライアントに位置同期
        [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Reliable)]
        private void SyncPlayerFirstPositionRpc(Vector3 pos)
        {
            _gamePlayer.SyncPlayerFirstPosition(pos);
        }

        // パケロス許容でクライアントに現在位置を同期
        [Rpc(SendTo.ClientsAndHost, Delivery = RpcDelivery.Unreliable)]
        private void SyncPlayerPositionRpc(Vector3 pos)
        {
            // いったん補完なしで
            UnityEngine.Debug.Log($"SyncPlayerPositionRpc ownerId:{this.OwnerClientId} pos:{pos}");
            transform.position = pos;
        }
    }
}