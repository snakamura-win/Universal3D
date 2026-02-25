using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

public class NetworkMinionWave : NetworkBehaviour
{
    [SerializeField]
    private GameObject MinionPrefab;

    // 一部隊にふくまれるMinionの数.
    [SerializeField]
    private int MinionNum = 3;

    private List<GameObject> _minions = new();

    private void Awake()
    {
    }

    public override void OnNetworkSpawn()
    {
        var gameController = GameController.Instance;
        if ( gameController != null )
        {
            gameController.RegisterAndInitialMinionWave(this);
        }
    }

    public override void OnNetworkDespawn()
    {
        var gameController = GameController.Instance;
        if ( gameController != null )
        {
            gameController.UnRegisterMinionWave(this);
        }
    }

    public void SetUp(Vector3 startPos, Vector3 endPos )
    {
        // StartPos付近に(2mの範囲でランダム）にMinionPrefabをMinionNum数生成する。
        // 生成したMinionオブジェクトはそれぞれendPosに対して経路計算し移動する.
    }

    public void Update()
    {
        // endPosまで到達したミニオンは非表示にする.
        // 管理しているミニオンすべてが到達（非表示）になったらMinionWavesをDespawnさせる.
    }
}
