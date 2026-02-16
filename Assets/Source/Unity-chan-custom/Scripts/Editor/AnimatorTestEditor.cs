#if UNITY_EDITOR

using UnityEditor;
using UnityEngine;

// ここから下がインスペクターにボタンを出すための魔法（エディタ拡張）

[CustomEditor(typeof(AnimationTest))]
public class AnimationTestEditor : Editor
{
    public override void OnInspectorGUI()
    {
        // 元々のインスペクター表示（変数など）を出す
        DrawDefaultInspector();

        var script = (AnimationTest)target;

        // スペースを少し空ける
        EditorGUILayout.Space();

        // 実行中（Playモード）のみボタンを有効にする
        GUI.enabled = Application.isPlaying;

        if (GUILayout.Button("Nextアニメーション再生", GUILayout.Height(40)))
        {
            script.ExecuteAction();
        }

        // 無効化を解除
        GUI.enabled = true;
    }
}

#endif