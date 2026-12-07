namespace MESS.Conversion
{
    enum SplitOutput
    {
        /// <summary>
        /// Do not split the map into multiple output files.
        /// </summary>
        NoSplit,

        /// <summary>
        /// Create an output file for each layer (VIS group).
        /// </summary>
        Layer,

        /// <summary>
        /// Create an output file for each top-level group.
        /// </summary>
        Group,

        /// <summary>
        /// Create an output file for each entity.
        /// </summary>
        Entity,
    }
}
