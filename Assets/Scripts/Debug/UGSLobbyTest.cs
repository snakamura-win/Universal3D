using UnityEngine;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using Unity.Services.Authentication;
using System.Threading.Tasks;

public class UGSLobbyTest : MonoBehaviour
{
    public string lobbyName = "TestLobby";
    public int maxPlayers = 2;

    private Lobby currentLobby;

    async void Start()
    {
        await CreateLobby();
    }

    async Task CreateLobby()
    {
        try
        {
            // Lobby作成
            CreateLobbyOptions options = new CreateLobbyOptions
            {
                IsPrivate = false
            };

            currentLobby = await LobbyService.Instance.CreateLobbyAsync(lobbyName, maxPlayers, options);

            Debug.Log("✅ Lobby Created: " + currentLobby.Name);
            Debug.Log("Lobby ID: " + currentLobby.Id);
        }
        catch (System.Exception e)
        {
            Debug.LogError("Failed to create lobby: " + e);
        }
    }

    // クライアントが参加する場合
    public async Task JoinLobbyById(string lobbyId)
    {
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
}
