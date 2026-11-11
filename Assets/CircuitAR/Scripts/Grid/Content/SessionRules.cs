using System;
using Unity.Netcode;

namespace CircuitAR.Grid
{
    /// <summary>
    /// Switchable design elements (research variables). Defaults live on CircuitARContent; the researcher panel can
    /// change them live. Every change is logged.
    /// </summary>
    [Serializable]
    public struct SessionRules : INetworkSerializable, IEquatable<SessionRules>
    {
        /// <summary>Only the student holding a tile's tool can remove/rotate/configure it (forces asking).</summary>
        public bool ownerOnlyEditing;
        /// <summary>Levels limit how many of each tile can be placed.</summary>
        public bool inventoryLimits;
        /// <summary>Everyone must predict every output before a Test run can start.</summary>
        public bool requirePredictions;
        /// <summary>Only a tool with TimeControl may play/pause/step/reset (otherwise anyone can).</summary>
        public bool onlyTimeToolControlsTime;
        /// <summary>Show live ✓/✗ on outputs outside test runs (off = students must reason or test).</summary>
        public bool showLiveCorrectness;

        public static SessionRules Default => new()
        {
            ownerOnlyEditing = true,
            inventoryLimits = true,
            requirePredictions = true,
            onlyTimeToolControlsTime = true,
            showLiveCorrectness = true,
        };

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref ownerOnlyEditing);
            s.SerializeValue(ref inventoryLimits);
            s.SerializeValue(ref requirePredictions);
            s.SerializeValue(ref onlyTimeToolControlsTime);
            s.SerializeValue(ref showLiveCorrectness);
        }

        public bool Equals(SessionRules o) =>
            ownerOnlyEditing == o.ownerOnlyEditing && inventoryLimits == o.inventoryLimits &&
            requirePredictions == o.requirePredictions && onlyTimeToolControlsTime == o.onlyTimeToolControlsTime &&
            showLiveCorrectness == o.showLiveCorrectness;

        public override string ToString() =>
            $"ownerOnly={ownerOnlyEditing} inventory={inventoryLimits} predictions={requirePredictions} " +
            $"timeTool={onlyTimeToolControlsTime} liveCorrectness={showLiveCorrectness}";
    }
}
