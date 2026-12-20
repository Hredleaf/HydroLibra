namespace HydroLibra.Models
{
    /// <summary>
    ///     浓度面板列类型.
    /// </summary>
    public enum ConcentrationColumnKind
    {
        /// <summary>
        ///     粒子化学式.
        /// </summary>
        Formula,

        /// <summary>
        ///     名称.
        /// </summary>
        Name,

        /// <summary>
        ///     摩尔浓度.
        /// </summary>
        MolarConcentration,

        /// <summary>
        ///     质量分数.
        /// </summary>
        MassFraction,

        /// <summary>
        ///     摩尔数.
        /// </summary>
        MoleAmount,

        /// <summary>
        ///     质量.
        /// </summary>
        Mass
    }
}
