using System;
using System.Net;
using System.Threading;
using UnityEngine;

/// <summary>
/// ブラウザからのHTTPリクエストを待ち受け、ScreenCurtainを操作するサーバー
/// </summary>
public class DebugCommandServer : MonoBehaviour
{
    [SerializeField] private int port = 8080;
    
    private HttpListener _listener;
    private Thread _listenerThread;

    void Start()
    {
        try
        {
            _listener = new HttpListener();
            // localhostだけでなく127.0.0.1もカバーするため
            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();

            _listenerThread = new Thread(Listen);
            _listenerThread.IsBackground = true;
            _listenerThread.Start();
            
            Debug.Log($"<color=green>[DebugServer] Started. Try: http://localhost:{port}/open</color>");
        }
        catch (Exception e)
        {
            Debug.LogError($"[DebugServer] Failed to start: {e.Message}");
        }
    }

    private void Listen()
    {
        while (_listener != null && _listener.IsListening)
        {
            try
            {
                var context = _listener.GetContext();
                var request = context.Request;
                
                // URLからコマンドを抽出 (/open -> open)
                string rawPath = request.Url.AbsolutePath;
                string command = rawPath.Trim('/');

                // ブラウザの自動リクエスト（favicon）を無視
                if (command.ToLower() == "favicon.ico")
                {
                    context.Response.Close();
                    continue;
                }

                // Unityのメインスレッドでコマンドを実行
                UnityMainThreadDispatcher.Enqueue(() => {
                    ExecuteCommand(command);
                });

                // ブラウザへの応答
                string responseString = $"Unity Command Received: {command}";
                byte[] buffer = System.Text.Encoding.UTF8.GetBytes(responseString);
                context.Response.ContentLength64 = buffer.Length;
                context.Response.OutputStream.Write(buffer, 0, buffer.Length);
                context.Response.OutputStream.Close();
            }
            catch (Exception e)
            {
                if (_listener != null && _listener.IsListening)
                    Debug.LogWarning($"[DebugServer] Listen error: {e.Message}");
            }
        }
    }

    private void ExecuteCommand(string cmd)
    {
        if (string.IsNullOrEmpty(cmd))
        {
            Debug.Log("[DebugServer] Empty command received. Use /open or /show");
            return;
        }

        Debug.Log($"[DebugServer] Executing command: <color=yellow>{cmd}</color>");

        if (ScreenCurtain.Instance == null)
        {
            Debug.LogError("[DebugServer] ScreenCurtain Instance is null!");
            return;
        }

        switch (cmd.ToLower())
        {
            case "open":
                ScreenCurtain.Instance.ForceReset();
                break;
            case "show":
                ScreenCurtain.Instance.Show(AppConfig.CurtainReason.AppInitializing);
                break;
            default:
                Debug.LogWarning($"[DebugServer] Unknown command: {cmd}");
                break;
        }
    }

    private void OnDestroy() => CloseListener();
    private void OnApplicationQuit() => CloseListener();

    private void CloseListener()
    {
        if (_listener != null)
        {
            if (_listener.IsListening) _listener.Stop();
            _listener.Close();
            _listener = null;
        }
        if (_listenerThread != null && _listenerThread.IsAlive)
        {
            _listenerThread.Abort();
        }
    }
}