using System.Collections.Generic;
using System;
using UnityEngine;

public class UnityMainThreadDispatcher : MonoBehaviour
{
    private static readonly Queue<Action> _executionQueue = new Queue<Action>();

    public static void Enqueue(Action action)
    {
        lock (_executionQueue) { _executionQueue.Enqueue(action); }
    }

    void Update()
    {
        lock (_executionQueue)
        {
            while (_executionQueue.Count > 0) _executionQueue.Dequeue().Invoke();
        }
    }

    // インスタンスを自動生成
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        var obj = new GameObject("MainThreadDispatcher");
        obj.AddComponent<UnityMainThreadDispatcher>();
        DontDestroyOnLoad(obj);
    }
}