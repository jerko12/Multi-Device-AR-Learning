using UnityEngine;

namespace CircuitAR.Alignment
{
    /// <summary>Points the networked avatar at this headset's tracked head and hands.</summary>
    public class LocalRigReferences : MonoBehaviour
    {
        public static LocalRigReferences Instance { get; private set; }

        public Transform head;
        public Transform leftHand;
        public Transform rightHand;

        void OnEnable() => Instance = this;

        void OnDisable()
        {
            if (Instance == this) Instance = null;
        }
    }
}
