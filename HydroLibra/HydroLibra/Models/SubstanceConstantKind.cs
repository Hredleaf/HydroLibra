namespace HydroLibra.Models
{
    /// <summary>
    ///     物质相关常数类型.
    /// </summary>
    public enum SubstanceConstantKind
    {
        /// <summary>
        ///     酸解离常数.
        /// </summary>
        Ka,

        /// <summary>
        ///     酸解离常数负对数.
        /// </summary>
        PKa,

        /// <summary>
        ///     碱解离常数.
        /// </summary>
        Kb,

        /// <summary>
        ///     碱解离常数负对数.
        /// </summary>
        PKb,

        /// <summary>
        ///     盐类水解常数负对数.
        /// </summary>
        PKh,

        /// <summary>
        ///     溶度积.
        /// </summary>
        Ksp,

        /// <summary>
        ///     溶度积负对数.
        /// </summary>
        PKsp,

        /// <summary>
        ///     水的离子积.
        /// </summary>
        Kw
    }
}
