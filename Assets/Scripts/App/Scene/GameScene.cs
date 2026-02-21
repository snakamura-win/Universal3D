using UnityEngine;

public class GameScene : MonoBehaviour
{
    [SerializeField]
    private GameNetworkController _networkController;
    void Awake()
    {
        Debug.Log("GameScene Awake");
    }

    void Start()
    {
        Debug.Log("GameScene Start");
    }

    void Update()
    {
        
    }
}
