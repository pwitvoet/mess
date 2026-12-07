namespace MESS.Conversion
{
    enum SplitOrigin
    {
        /// <summary>
        /// Do not move the content.
        /// </summary>
        Global,

        /// <summary>
        /// Use the center of the content's bounding box as the origin.
        /// </summary>
        Center,

        /// <summary>
        /// Use the center-top of the content's bounding box as the origin.
        /// </summary>
        Top,

        /// <summary>
        /// Use the center-bottom of the content's bounding box as the origin.
        /// </summary>
        Bottom,

        /// <summary>
        /// Use the entity's origin brush as origin, if it has one.
        /// </summary>
        OriginBrush,

        /// <summary>
        /// Use the entity's origin as origin. This essentially sets the entity's origin to 0 0 0.
        /// </summary>
        Origin,
    }
}
