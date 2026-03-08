using UnityEngine;

public class TestHpBar : MonoBehaviour
{
    public HPBarUI _hpBar;
    public Camera _mainCamera;
    public Camera _uiCamera;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        _hpBar.Initialize(transform, new Vector3(0,1,0), _mainCamera, _uiCamera);
    }
}
