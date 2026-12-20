namespace HydroLibra.Equilibrium
{
    /// <summary>
    ///     单次平衡求解的结果状态.
    /// </summary>
    public readonly struct EquilibriumSolveResult
    {
        internal EquilibriumSolveResult
        (
            bool isConverged,
            int iterationCount,
            double maxResidual,
            EquilibriumSnapshot? snapshot,
            string? failureReason
        )
        {
            IsConverged = isConverged;
            IterationCount = iterationCount;
            MaxResidual = maxResidual;
            Snapshot = snapshot;
            FailureReason = failureReason;
        }

        /// <summary>
        ///     是否收敛.
        /// </summary>
        public bool IsConverged { get; }

        /// <summary>
        ///     牛顿迭代总次数.
        /// </summary>
        public int IterationCount { get; }

        /// <summary>
        ///     最终残差最大绝对值.
        /// </summary>
        public double MaxResidual { get; }

        /// <summary>
        ///     求解快照; SolveInPlace 时为 null.
        /// </summary>
        public EquilibriumSnapshot? Snapshot { get; }

        /// <summary>
        ///     未收敛时的原因说明.
        /// </summary>
        public string? FailureReason { get; }
    }
}
