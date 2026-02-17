using UnityEngine;
using UnityEngine.UIElements;

public class HomeSceneUi : MonoBehaviour
{
    [SerializeField]
    private HomeScene _homeScene;
    private UIDocument _uiDocument;

    void SetUp()
    {
        _uiDocument = GetComponent<UIDocument>();

        var root = _uiDocument.rootVisualElement;
        root.Q<Button>("Button-Lobby").clicked += () => {
            Debug.Log("Click Lobby");
        };
        root.Q<Button>("Button-Dummy1").clicked += () =>
        {
            Debug.Log("Click Dummy1");
        };
        root.Q<Button>("Button-Dummy2").clicked += () =>
        {
            Debug.Log("Click Dummy2");
        };
    }

    void Awake()
    {
        SetUp();
    }
}
