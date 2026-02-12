using TMPro;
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
        _createLobbyButton.onClick.AddListener(OnClickCreateLobby);
        _joinLobbyButton.onClick.AddListener(OnClickJoinLobby);
    }

    void OnClickCreateLobby()
    {
        var input = _joinNum.options[_joinNum.value].text;
        if( int.TryParse(input, out var joinNum))
        {
            Debug.Log($"OnClickCreateLobby:{joinNum}"); 
        }
        else
        {
            Debug.Log($"接続人数を正しく入力してください:{input}"); 
        }
   
    }


    void OnClickJoinLobby()
    {
        Debug.Log("OnClickJjoinLobby");
    }

    void Oestroy()
    {
        _joinNum.ClearOptions();
        _createLobbyButton.onClick.RemoveListener(OnClickCreateLobby);
        _joinLobbyButton.onClick.RemoveListener(OnClickJoinLobby);
    }
}
