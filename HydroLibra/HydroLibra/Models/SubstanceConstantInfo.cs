namespace HydroLibra.Models
{
    /// <summary>
    ///     由化学目录通用推导出的物质相关常数展示行.
    /// </summary>
    public sealed class SubstanceConstantInfo
    {
        /// <summary>
        ///     常数类型.
        /// </summary>
        public SubstanceConstantKind Kind { get; init; }

        /// <summary>
        ///     常数关联物种索引; 无关联物种时为 -1.
        /// </summary>
        public int SpeciesId { get; init; } = -1;

        /// <summary>
        ///     显示标签, 例如 pKa (H₂CO₃).
        /// </summary>
        public string Label { get; init; } = string.Empty;

        /// <summary>
        ///     数值文本.
        /// </summary>
        public string ValueText { get; init; } = "—";

        /// <summary>
        ///     单位或说明文本.
        /// </summary>
        public string UnitText { get; init; } = string.Empty;
    }
}
