using System.Threading.Tasks;
using TMPro;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using UnityEngine;
using UnityEngine.UI;

public class TestLobby : MonoBehaviour
{
    [SerializeField]
    private TMP_Dropdown _joinNum;

    [SerializeField]
    private Button _createLobbyButton;

    [SerializeField]
    private Button _joinLobbyButton;

    public string lobbyName = "TestLobby";
    private Lobby currentLobby;


    void Start()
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
    }

    async Task OnClickCreateLobby()
    {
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

            // 作成したLobby IDを自動でInputFieldに表示
            //lobbyIdInput.text = currentLobby.Id;
        }
        catch (System.Exception e)
        {
            Debug.LogError("Failed to create lobby: " + e);
        }
   
    }

    async Task OnClickJoinLobby()
    {
        Debug.Log("OnClickJjoinLobby");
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
        }
        catch (System.Exception e)
        {
            Debug.LogError("Failed to join lobby: " + e);
        }
    }

    void Oestroy()
    {
        _joinNum.ClearOptions();
        _createLobbyButton.onClick.RemoveAllListeners();
        _joinLobbyButton.onClick.RemoveAllListeners();
    }
}
