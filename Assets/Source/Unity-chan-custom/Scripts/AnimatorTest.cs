using UnityEngine;

[RequireComponent(typeof(Animator))]
public class AnimationTest : MonoBehaviour
{
    public static class UnityChanConstants {
        public static readonly int ANIMATOR_NEXT_TRIGGER = Animator.StringToHash("Jump");
        public static readonly int ANIMATOR_NEXT_PARAM = Animator.StringToHash("Next");
        public static readonly int ANIMATOR_PREV_PARAM = Animator.StringToHash("Back");

    }

    public void ExecuteAction()
    {
        if (Application.isPlaying)
        {
            Debug.Log("ボタンが押されました！ここで処理を実行します。");
            
            var animator = GetComponent<Animator>();
            if ( animator != null )
            {
                animator.SetTrigger(UnityChanConstants.ANIMATOR_NEXT_TRIGGER);
            }
        }
    } 

    //Called by Events set in the AnimationClip asset
    private void OnCallChangeFace(string str) {
        str = str.Split('@')[0]; //the previous state names contain suffix with '@'
        //Debug.Log($"AnimationEvent:{str}");
        // Assert.IsNotNull(m_faceStateNameSet);
        // if (m_faceStateNameSet.Contains(str)) {
        //     TryOverrideFaceAnimation(str);
        // } else {
        //     //fallback to default face animation 
        //     Assert.IsTrue(m_faceStateNames.Count > 0, "No face animation states found in the animator controller.");
        //     TryOverrideFaceAnimation(m_faceStateNames[m_defaultFaceAnimationIndex]);
            
        // }
    }

    
}
