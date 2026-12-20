using HydroLibra.Equilibrium;

namespace HydroLibra.Simulation
{
    /// <summary>
    ///     一次模拟请求.
    /// </summary>
    public sealed class SimulationRequest
    {
        /// <summary>
        ///     模拟基准状态; 模拟不修改该状态.
        /// </summary>
        public SolutionState? BaseState { get; init; }

        /// <summary>
        ///     求解设置.
        /// </summary>
        public EquilibriumSettings? Settings { get; init; }

        /// <summary>
        ///     滴加时间线.
        /// </summary>
        public SimulationTimeline? Timeline { get; init; }

        /// <summary>
        ///     模拟总时长, 单位 s.
        /// </summary>
        public double DurationSeconds { get; init; }

        /// <summary>
        ///     采样点上限, 默认 1024.
        /// </summary>
        public int MaxSamples { get; init; } = 1024;

        /// <summary>
        ///     相对误差阈值, 默认 2e-3.
        /// </summary>
        public double RelativeTolerance { get; init; } = 2e-3;

        /// <summary>
        ///     初始均匀采样点数, 默认 33.
        /// </summary>
        public int InitialSampleCount { get; init; } = 33;

        /// <summary>
        ///     相邻采样时间间隔上限, 单位 s; 默认 0 表示不限制, 大于 0 时在采样预算内保证相邻间隔不超过该值.
        /// </summary>
        public double MaxSampleStepSeconds { get; init; }
    }
}
