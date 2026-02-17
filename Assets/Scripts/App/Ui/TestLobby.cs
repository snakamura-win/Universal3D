using System.Threading.Tasks;
using TMPro;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using UnityEngine;
using UnityEngine.UI;

using NetCodeLobby = Unity.Services.Lobbies.Models.Lobby;

public class TestLobby : MonoBehaviour
{
    [SerializeField]
    private TMP_Dropdown _joinNum;

    [SerializeField]
    private Button _createLobbyButton;

    [SerializeField]
    private Button _joinLobbyButton;

    [SerializeField]
    private Button _closeButton;

    public string lobbyName = "TestLobby";
    private NetCodeLobby currentLobby;

    private bool isHost = false;
    private bool isUGSReady  = false;


    async void Start()
    {
        var dropdownOptions = new System.Collections.Generic.List<TMP_Dropdown.OptionData>
        {
            new TMP_Dropdown.OptionData("2"),
            new TMP_Dropdown.OptionData("3"),
            new TMP_Dropdown.OptionData("4")
        };
        _joinNum.ClearOptions();
        _joinNum.AddOptions(dropdownOptions);
        _createLobbyButton.onClick.AddListener( () => _ =OnClickCreateLobby());
        _joinLobbyButton.onClick.AddListener( () => _ = OnClickJoinLobby());
        _closeButton.onClick.AddListener( () => _ = OnClickClose());

        await InitializeUGS();
    }

    async Task InitializeUGS()
    {
        try
        {
            await UnityServices.InitializeAsync();

            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }

            isUGSReady = true;
            Debug.Log("✅ Unity Services Initialized");
        }
        catch (System.Exception e)
        {
            Debug.LogError("UGS Initialization Failed: " + e);
        }
    }

    async Task OnClickCreateLobby()
    {
        if ( !isUGSReady )
        {
            Debug.Log($"サービスへの初期化が行われていません"); 
            return;
        }
        var input = _joinNum.options[_joinNum.value].text;
        if( !int.TryParse(input, out var joinNum))
        {
            Debug.Log($"接続人数を正しく入力してください:{input}"); 
            return;
        }

        try
        {
            CreateLobbyOptions options = new CreateLobbyOptions { IsPrivate = false };
            currentLobby = await LobbyService.Instance.CreateLobbyAsync(lobbyName, joinNum, options);

            Debug.Log("✅ Lobby Created: " + currentLobby.Name);
            Debug.Log("Lobby ID: " + currentLobby.Id);

            isHost = true;
        }
        catch (System.Exception e)
        {
            Debug.LogError("Failed to create lobby: " + e);
        }
   
    }

    async Task OnClickJoinLobby()
    {
        if ( !isUGSReady )
        {
            Debug.Log($"サービスへの初期化が行われていません"); 
            return;
        }
        var queryResult = await LobbyService.Instance.QueryLobbiesAsync(new QueryLobbiesOptions());
        foreach (var lobby in queryResult.Results)
        {
            Debug.Log("Available Lobby: " + lobby.Name + " | Players: " + lobby.Players.Count);
        }
        if (queryResult.Results.Count==0)
        {
            Debug.LogWarning("Room Search Error");
            return;
        }

        // いったん最初の部屋のIDで参加する_
        var lobbyId = queryResult.Results[0].Id;

        try
        {
            currentLobby = await LobbyService.Instance.JoinLobbyByIdAsync(lobbyId);
            Debug.Log("✅ Joined Lobby: " + currentLobby.Name);

            isHost = false;
        }
        catch (System.Exception e)
        {
            Debug.LogError("Failed to join lobby: " + e);
        }
    }

    async Task OnClickClose()
    {
        if (currentLobby == null) return;

        if (isHost)
        {
            await CloseLobbyAsHost();
        }
        else
        {
            await LeaveLobbyAsClient();
        }
    }

    async Task CloseLobbyAsHost()
    {
        try
        {
            await LobbyService.Instance.DeleteLobbyAsync(currentLobby.Id);
            Debug.Log("✅ Lobby closed by host");
        }
        catch (System.Exception e)
        {
            Debug.LogError("Failed to close lobby: " + e);
        }
        finally
        {
            await HandleLobbyClosed();
        }
    }

    async Task LeaveLobbyAsClient()
    {
        try
        {
            await LobbyService.Instance.RemovePlayerAsync(currentLobby.Id, AuthenticationService.Instance.PlayerId);
            Debug.Log("✅ Left lobby as client");
        }
        catch (System.Exception e)
        {
            Debug.LogError("Failed to leave lobby: " + e);
        }
        finally
        {
            await HandleLobbyClosed();
        }
    }

    void Oestroy()
    {
        _joinNum.ClearOptions();
        _createLobbyButton.onClick.RemoveAllListeners();
        _joinLobbyButton.onClick.RemoveAllListeners();
    }

    
    // Lobbyの状態を定期チェック
    async Task PollLobbyStatus()
    {
        while (currentLobby != null)
        {
            await Task.Delay(2000); // 2秒ごとにチェック
            try
            {
                currentLobby = await LobbyService.Instance.GetLobbyAsync(currentLobby.Id);
            }
            catch
            {
                Debug.LogWarning("Lobby closed or unavailable. Returning to title.");
                await HandleLobbyClosed();
                break;
            }
        }
    }

    // ホスト/クライアント共通のUIリセット処理
    async Task HandleLobbyClosed()
    {
        currentLobby = null;
        isHost = false;

        _joinNum.value = 0;
        Debug.Log("Returned to title screen.");
        await Task.CompletedTask;
    }
}
