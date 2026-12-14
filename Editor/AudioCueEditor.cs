#if UNITY_EDITOR
using UnityEditor;
using ZeffStudio.Framework.Audio;

namespace ZeffStudio.Framework.Editor
{
    /// <summary>
    /// Custom Inspector for <see cref="AudioCue"/> displaying validation hints directly in the Unity Editor.
    /// </summary>
    [CustomEditor(typeof(AudioCue))]
    public sealed class AudioCueEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();

            var cue = (AudioCue)target;
            bool hasDirect = cue.HasDirectClip;
            bool hasAddr = cue.HasAddressableClip;

            if (!hasDirect && !hasAddr)
            {
                EditorGUILayout.HelpBox(
                    "Assign either a Direct AudioClip or an Addressable AudioClip reference.",
                    MessageType.Warning);
            }
            else if (hasDirect && hasAddr)
            {
                EditorGUILayout.HelpBox(
                    "Both Direct Clip and Addressable Clip are assigned. Direct Clip takes precedence; clear one to avoid holding unused memory.",
                    MessageType.Warning);
            }

            if (cue.pitchMin > cue.pitchMax)
            {
                EditorGUILayout.HelpBox(
                    "pitchMin is greater than pitchMax. Values will be swapped at runtime, but fixing them keeps the Inspector clear.",
                    MessageType.Info);
            }
        }
    }
}
#endif
