using UnityEngine;
using System.Collections.Generic;

public class SmoothPathGenerator : MonoBehaviour
{
    [Header("設定")]
    public Texture2D mapTexture;
    public float scale = 0.15f;
    [Range(1, 10)] public int step = 4;
    [Range(0, 10)] public int iterations = 3;

    public Material material;

    [ContextMenu("Generate Smooth Mesh")]
    public void Generate()
    {
        if (mapTexture == null || !mapTexture.isReadable)
        {
            Debug.LogError("画像がセットされていないか、Read/Write Enabledがオフです。");
            return;
        }

        int width = mapTexture.width;
        int height = mapTexture.height;
        int columns = width / step;
        int rows = height / step;

        Mesh mesh = new Mesh();
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

        Vector3[] verts = new Vector3[(columns + 1) * (rows + 1)];
        Vector2[] uvs = new Vector2[(columns + 1) * (rows + 1)];

        for (int y = 0; y <= rows; y++)
        {
            for (int x = 0; x <= columns; x++)
            {
                int index = y * (columns + 1) + x;
                verts[index] = new Vector3(x * step * scale, 0, y * step * scale);
                uvs[index] = new Vector2((float)x / columns, (float)y / rows);
            }
        }

        List<int> tris = new List<int>();
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < columns; x++)
            {
                if (mapTexture.GetPixel(Mathf.Clamp(x * step, 0, width-1), Mathf.Clamp(y * step, 0, height-1)).r > 0.5f)
                {
                    int root = y * (columns + 1) + x;
                    int nextRow = (y + 1) * (columns + 1) + x;
                    tris.Add(root); tris.Add(nextRow); tris.Add(root + 1);
                    tris.Add(root + 1); tris.Add(nextRow); tris.Add(nextRow + 1);
                }
            }
        }

        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris.ToArray();

        if (iterations > 0 && tris.Count > 0)
        {
            Vector3[] smoothedVerts = mesh.vertices;
            for (int i = 0; i < iterations; i++)
            {
                smoothedVerts = ApplyLaplacianSmoothing(smoothedVerts, tris.ToArray());
            }
            mesh.vertices = smoothedVerts;
        }

        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        // --- オブジェクト生成・更新（超安全モード） ---
        string objName = "Smooth_Nav_Path";
        GameObject go = GameObject.Find(objName);
        if (go == null) go = new GameObject(objName);

        // MeshFilterの取得と確実なセット
        MeshFilter mf = go.GetComponent<MeshFilter>();
        if (mf == null) mf = go.AddComponent<MeshFilter>();
        
        // 念押しでもう一度 null チェック
        if (mf != null) {
            mf.sharedMesh = mesh;
        } else {
            Debug.LogError("MeshFilterの追加に失敗しました。");
        }

        // MeshRendererの取得と確実なセット
        MeshRenderer mr = go.GetComponent<MeshRenderer>();
        if (mr == null) mr = go.AddComponent<MeshRenderer>();
        
        if (mr != null) {
            if (mr.sharedMaterial == null || mr.sharedMaterial.name == "Default-Material")
            {
                mr.material = material;
            }
            mr.sharedMaterial.mainTexture = mapTexture;
        }

        // Colliderの更新
        MeshCollider mc = go.GetComponent<MeshCollider>();
        if (mc != null) DestroyImmediate(mc);
        if (tris.Count > 0) {
            mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mesh;
        }

        Debug.Log("<color=green>UV設定・テクスチャ自動反映完了！</color>");
    }

    private Vector3[] ApplyLaplacianSmoothing(Vector3[] v, int[] t)
    {
        Vector3[] nextV = new Vector3[v.Length];
        int[] count = new int[v.Length];
        for (int i = 0; i < t.Length; i += 3)
        {
            int a = t[i], b = t[i + 1], c = t[i + 2];
            nextV[a] += v[b] + v[c]; count[a] += 2;
            nextV[b] += v[a] + v[c]; count[b] += 2;
            nextV[c] += v[a] + v[b]; count[c] += 2;
        }
        for (int j = 0; j < v.Length; j++)
            if (count[j] > 0) nextV[j] /= count[j]; else nextV[j] = v[j];
        return nextV;
    }
}