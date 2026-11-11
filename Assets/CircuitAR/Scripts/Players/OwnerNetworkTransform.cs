using Unity.Netcode.Components;

namespace CircuitAR.Players
{
    /// <summary>NetworkTransform where the owning client (the headset) is the authority over its own pose.</summary>
    public class OwnerNetworkTransform : NetworkTransform
    {
        protected override bool OnIsServerAuthoritative() => false;
    }
}
