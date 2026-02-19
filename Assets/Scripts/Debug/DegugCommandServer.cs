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
    private int _actualPort;

    private void OnEnable()
    {
        // 1. 安全のため、起動前に既存のリスナーを確実にクローズする
        CloseListener();

        // 2. エディタでのリコンパイル（コード保存）対策
#if UNITY_EDITOR
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += CloseListener;
#endif
        
        // 3. サーバー開始
        StartServer();
    }

    private void OnDisable()
    {
        // オブジェクトが無効化された時や再生停止時に確実に解放
#if UNITY_EDITOR
        UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= CloseListener;
#endif
        CloseListener();
    }

    private void StartServer()
    {
        int maxTries = 10;
        int currentPort = port;
        bool success = false;

        for (int i = 0; i < maxTries; i++)
        {
            try
            {
                _listener = new HttpListener();
                _listener.Prefixes.Add($"http://localhost:{currentPort}/");
                _listener.Prefixes.Add($"http://127.0.0.1:{currentPort}/");
                _listener.Start();

                _actualPort = currentPort;
                success = true;
                break;
            }
            // 特定の例外だけでなく、エラーメッセージに「ポート使用中」の意味が含まれる場合はリトライする
            catch (Exception e)
            {
                // エラー内容をログに詳細に出しつつ、リトライ判定を行う
                // メッセージに「ソケット アドレス」や「ポート」などのキーワードが含まれる場合、
                // または HttpListenerException の場合は次のポートを試す
                bool isPortError = e is HttpListenerException || 
                                e.Message.Contains("ソケット アドレス") || 
                                e.Message.Contains("address already in use") ||
                                e.Message.Contains("access denied");

                if (isPortError && i < maxTries - 1)
                {
                    Debug.LogWarning($"[DebugServer] Port {currentPort} is unavailable, trying next... (Reason: {e.Message})");
                    if (_listener != null)
                    {
                        _listener.Close();
                        _listener = null;
                    }
                    currentPort++;
                    continue; // 次のループ（リトライ）へ
                }
                else
                {
                    // ポート問題ではない致命的なエラー、または最大試行回数オーバー
                    Debug.LogError($"[DebugServer] Fatal error or Max tries reached: {e.Message}");
                    if (_listener != null) _listener.Close();
                    break;
                }
            }
        }

        if (success)
        {
            _listenerThread = new Thread(Listen);
            _listenerThread.IsBackground = true;
            _listenerThread.Start();
            Debug.Log($"<color=green>[DebugServer] Started on port {_actualPort}. Try: http://localhost:{_actualPort}/open</color>");
        }
    }

    private void Listen()
    {
        // _listenerがnullまたは停止している間はループしない
        while (_listener != null && _listener.IsListening)
        {
            try
            {
                // Stop()やClose()が呼ばれると、ここで例外が発生してループを抜ける（安全な終了）
                var context = _listener.GetContext();
                ProcessRequest(context);
            }
            catch (HttpListenerException)
            {
                // リスナー停止による正常な終了
                break;
            }
            catch (ObjectDisposedException)
            {
                // オブジェクト破棄による正常な終了
                break;
            }
            catch (Exception e)
            {
                if (_listener != null && _listener.IsListening)
                    Debug.LogWarning($"[DebugServer] Listen error: {e.Message}");
            }
        }
    }

    private void ProcessRequest(HttpListenerContext context)
    {
        var request = context.Request;
        string command = request.Url.AbsolutePath.Trim('/');

        if (command.ToLower() != "favicon.ico")
        {
            UnityMainThreadDispatcher.Enqueue(() => ExecuteCommand(command));
        }

        string responseString = $"Unity Command Received: {command} (Port: {_actualPort})";
        byte[] buffer = System.Text.Encoding.UTF8.GetBytes(responseString);
        
        try
        {
            context.Response.ContentLength64 = buffer.Length;
            context.Response.OutputStream.Write(buffer, 0, buffer.Length);
            context.Response.OutputStream.Close();
        }
        catch { /* 送信失敗は無視 */ }
    }

    private void CloseListener()
    {
        // リスナーの停止
        if (_listener != null)
        {
            try
            {
                if (_listener.IsListening) _listener.Stop();
                _listener.Close();
            }
            catch { /* すでに閉じている場合などのエラーを無視 */ }
            _listener = null;
        }

        // スレッドの終了を待機（タイムアウト付き）
        if (_listenerThread != null && _listenerThread.IsAlive)
        {
            // Join(50)で最大50ms待機。Abortは使用せず安全に終了させる
            _listenerThread.Join(50);
            _listenerThread = null;
        }
    }

    private void ExecuteCommand(string cmd)
    {
        // 既存の ExecuteCommand 実装...
        Debug.Log($"[DebugServer] Executing on Port {_actualPort}: {cmd}");
        // ScreenCurtainの操作など
    }

    private void OnDestroy() => CloseListener();
    private void OnApplicationQuit() => CloseListener();
}