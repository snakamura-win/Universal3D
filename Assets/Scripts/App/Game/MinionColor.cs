using System.Collections.Generic;
using UnityEngine;

public class MinionColor : MonoBehaviour
{
// このクラスの外からは見えないので、名前を占有しない
    [System.Serializable]
    private struct TankColorMaterialSet
    {
        public Renderer renderer;
        public int elementIndex;
    }

    [SerializeField]
    private Material _material;

    [SerializeField]
    private List<TankColorMaterialSet> _tankColorMaterials = new List<TankColorMaterialSet>();

    private Material _setMaterial = null;

    public void ChangeTeam2Color()
    {
        if (_setMaterial == null)
        {
            _setMaterial = new Material(_material);
            SetMaterial(_setMaterial);
        }
    }

    private void SetMaterial(Material material)
    {
        foreach (var materialSet in _tankColorMaterials)
        {
            var renderer = materialSet.renderer;
            var elementid = materialSet.elementIndex;
            var materials = new List<Material>();
            renderer.GetMaterials(materials);
            materials[elementid] = material;
            renderer.SetMaterials(materials);
        }
    }

    public void OnDestroy()
    {
        if (_setMaterial != null)
        {
            SetMaterial(null);
            GameObject.Destroy(_setMaterial);
            _setMaterial = null;
        }
    }

}
