using UnityEngine;

namespace PsychologyVR
{
    // An older character kept for comparison. It is read from disk only when somebody picks it,
    // so it takes no memory in a normal conversation.
    public class StoredCharacter : ScriptableObject { public GameObject prefab; public AnimationClip seatedClip; }
}
