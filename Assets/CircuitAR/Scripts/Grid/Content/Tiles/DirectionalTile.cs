namespace CircuitAR.Grid.Tiles
{
    /// <summary>Helper base: one input at the Back, one output at the Front (signal flows Back to Front).</summary>
    public abstract class DirectionalTile : TileDefinition
    {
        public override PortRole GetPort(LocalSide side)
        {
            if (side == LocalSide.Back) return PortRole.Input;
            if (side == LocalSide.Front) return PortRole.Output;
            return PortRole.None;
        }
    }
}
