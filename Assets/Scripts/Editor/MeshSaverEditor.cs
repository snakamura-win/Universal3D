using UnityEngine;
using UnityEditor;

public class MeshSaverEditor : Editor
{
    [MenuItem("Tools/Save Selected Mesh")]
    public static void SaveMesh()
    {
        // 選択中のGameObjectを取得
        GameObject go = Selection.activeGameObject;
        if (go == null) return;

        MeshFilter mf = go.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return;

        Mesh mesh = mf.sharedMesh;
        string path = "Assets/" + go.name + "_Mesh.asset";

        // メッシュを保存
        AssetDatabase.CreateAsset(Object.Instantiate(mesh), path);
        AssetDatabase.SaveAssets();

        Debug.Log("Mesh saved to: " + path);
    }
}