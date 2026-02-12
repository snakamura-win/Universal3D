using UnityEngine;
using UnityEditor;

[CustomEditor(typeof(Canvas))]
public class SceneViewFitterCanvas : Editor
{
    public override void OnInspectorGUI()
    {
        base.OnInspectorGUI();

        if (GUILayout.Button("SceneView を GameView にフィット"))
        {
            FitSceneViewToGameView();
        }
    }

    private void FitSceneViewToGameView()
    {
        SceneView sceneView = SceneView.lastActiveSceneView;
        if (sceneView == null) return;

        Vector2 gameViewSize = GetMainGameViewSize();
        if (gameViewSize.x <= 0 || gameViewSize.y <= 0) return;

        sceneView.orthographic = true;
        sceneView.in2DMode = true;

        float size = gameViewSize.y / 2f / 100f; // Canvas は通常 100 px/unit
        sceneView.camera.orthographicSize = size;
        sceneView.camera.aspect = gameViewSize.x / gameViewSize.y;

        sceneView.Repaint();
        Debug.Log($"SceneView を GameView にフィット: {gameViewSize.x}x{gameViewSize.y}");
    }

    private Vector2 GetMainGameViewSize()
    {
        System.Type T = System.Type.GetType("UnityEditor.GameView,UnityEditor");
        var gv = EditorWindow.GetWindow(T);
        var prop = T.GetProperty("currentGameViewSize", 
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (prop != null)
        {
            object size = prop.GetValue(gv, null);
            if (size != null)
            {
                var widthProp = size.GetType().GetProperty("width");
                var heightProp = size.GetType().GetProperty("height");
                if (widthProp != null && heightProp != null)
                {
                    // 安全な型変換
                    float w = System.Convert.ToSingle(widthProp.GetValue(size, null));
                    float h = System.Convert.ToSingle(heightProp.GetValue(size, null));
                    return new Vector2(w, h);
                }
            }
        }
        return Vector2.zero;
    }
}
