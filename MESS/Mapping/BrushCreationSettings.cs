namespace MESS.Mapping
{
    public class BrushCreationSettings
    {
        public bool SnapToGrid { get; set; }
        public double GridSize { get; set; }
        public double VertexMinDistance { get; set; }
        public double PlaneInitializationRadius { get; set; }


        public static BrushCreationSettings Default { get; } = new BrushCreationSettings
        {
            SnapToGrid = false,
            GridSize = 1.0 / 64,
            VertexMinDistance = 1.0 / 64,
            PlaneInitializationRadius = 100_000.0,
        };
    }
}
