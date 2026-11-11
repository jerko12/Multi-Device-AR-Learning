using CircuitAR.Alignment;
using CircuitAR.Session;
using TMPro;
using Unity.Netcode;
using UnityEngine;

namespace CircuitAR.Players
{
    /// <summary>
    /// Networked head + hands of one student. The owner copies its tracked poses in; everyone else sees
    /// simple shapes in the student's seat colour with a tag like "P2 · Resistors", so in passthrough you
    /// can tell which colour belongs to which person (and therefore who did what on the board).
    /// </summary>
    public class NetworkPlayerAvatar : NetworkBehaviour
    {
        [SerializeField] Transform head;
        [SerializeField] Transform leftHand;
        [SerializeField] Transform rightHand;
        [SerializeField] Renderer[] tintRenderers;
        [SerializeField] TMP_Text nameTag;
        [SerializeField] Vector3 nameTagOffset = new(0f, 0.25f, 0f);

        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int LegacyColor = Shader.PropertyToID("_Color");
        MaterialPropertyBlock m_Block;

        public override void OnNetworkSpawn()
        {
            m_Block = new MaterialPropertyBlock();

            // You see the real you through passthrough: hide your own avatar.
            if (IsOwner)
            {
                foreach (var r in tintRenderers) if (r) r.enabled = false;
                if (nameTag) nameTag.gameObject.SetActive(false);
            }

            if (SessionManager.Instance != null) SessionManager.Instance.Changed += Refresh;
            Refresh();
        }

        public override void OnNetworkDespawn()
        {
            if (SessionManager.Instance != null) SessionManager.Instance.Changed -= Refresh;
        }

        void Refresh()
        {
            var session = SessionManager.Instance;
            if (session == null || !session.TryGetParticipant(OwnerClientId, out var p)) return;

            foreach (var r in tintRenderers)
            {
                if (!r) continue;
                r.GetPropertyBlock(m_Block);
                m_Block.SetColor(BaseColor, p.Color);
                m_Block.SetColor(LegacyColor, p.Color);
                r.SetPropertyBlock(m_Block);
            }
            if (nameTag)
            {
                nameTag.text = $"{p.Code} · {session.ToolNames(p.ToolMask)}";
                nameTag.color = p.Color;
            }
            gameObject.name = $"Player {p.Code}";
        }

        void LateUpdate()
        {
            if (!IsSpawned) return;

            if (IsOwner)
            {
                var rig = LocalRigReferences.Instance;
                if (rig == null) return;
                Copy(rig.head, head);
                Copy(rig.leftHand, leftHand);
                Copy(rig.rightHand, rightHand);
                return;
            }

            if (nameTag && head)
            {
                nameTag.transform.position = head.position + nameTagOffset;
                var cam = Camera.main;
                if (cam) nameTag.transform.rotation = Quaternion.LookRotation(nameTag.transform.position - cam.transform.position);
            }
        }

        static void Copy(Transform from, Transform to)
        {
            if (from && to) to.SetPositionAndRotation(from.position, from.rotation);
        }
    }
}
