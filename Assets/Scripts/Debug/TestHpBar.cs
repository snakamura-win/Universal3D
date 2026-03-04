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

    // Update is called once per frame
    void Update()
    {
        if(_hpBar!=null)
        {
            _hpBar.UpdatePosition();
            var rate = _hpBar.GetHPRate();
            if ( rate >= 0 )
            {
                rate -= 0.01f;
                _hpBar.SetHP(rate, 1f);
            }
            else
            {
                _hpBar.SetHP(1f,1f);
            }
        }
    }
}
