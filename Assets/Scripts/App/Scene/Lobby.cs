using UnityEngine;
using UnityEngine.UIElements;

public class Lobby : MonoBehaviour
{
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        SetUp();
    }

    void SetUp()
    {
        var uiDocument = GetComponent<UIDocument>();
        var _root = uiDocument.rootVisualElement;
        _root.Q<Button>("Button-StartMatching").clicked += () =>
        {
            Debug.Log("StartMatching");
        };
    }

    // Update is called once per frame
    void Update()
    {
        
    }
}
