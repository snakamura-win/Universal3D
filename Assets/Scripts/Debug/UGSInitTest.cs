using UnityEngine;
using Unity.Services.Core;
using Unity.Services.Authentication;
using System.Threading.Tasks;

public class UGSInitTest : MonoBehaviour
{
    async void Start()
    {
        await InitializeUGS();
    }

    async Task InitializeUGS()
    {
        try
        {
            // 1. Unity Services 初期化
            await UnityServices.InitializeAsync();

            // 2. Anonymous SignIn
            if (!AuthenticationService.Instance.IsSignedIn)
            {
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }

            Debug.Log("✅ UGS Initialized");
            Debug.Log("PlayerID: " + AuthenticationService.Instance.PlayerId);
        }
        catch (System.Exception e)
        {
            Debug.LogError("UGS Initialization Failed: " + e);
        }
    }
}
