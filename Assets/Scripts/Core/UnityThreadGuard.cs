using System;
using System.Threading;
using UnityEngine;

public static class UnityThreadGuard
{
    private static int mainThreadId;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Init()
    {
        mainThreadId = Thread.CurrentThread.ManagedThreadId;
    }

    public static void EnsureMainThread()
    {
        if (Thread.CurrentThread.ManagedThreadId != mainThreadId)
        {
#if UNITY_EDITOR
            Debug.LogError("AssetHolder must be used from the Unity main thread.");
#endif
            throw new InvalidOperationException("AssetHolder accessed from non-main thread.");
        }
    }
}
