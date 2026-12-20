using System;

namespace HydroLibra.Equilibrium
{
    /// <summary>
    ///     平衡求解结果快照, 不可变.
    /// </summary>
    public sealed class EquilibriumSnapshot
    {
        private readonly double[] concentrations;
        private readonly double[] activities;
        private readonly double[] amounts;

        internal EquilibriumSnapshot
        (
            double[] concentrations,
            double[] activities,
            double[] amounts,
            double volumeLiters,
            double waterMoles,
            double ionicStrength,
            double ph,
            double poh,
            EquilibriumSettings settings,
            int iterationCount,
            double maxResidual
        )
        {
            this.concentrations = concentrations;
            this.activities = activities;
            this.amounts = amounts;
            VolumeLiters = volumeLiters;
            WaterMoles = waterMoles;
            IonicStrength = ionicStrength;
            PH = ph;
            POH = poh;
            Settings = settings;
            IterationCount = iterationCount;
            MaxResidual = maxResidual;
        }

        /// <summary>
        ///     溶液体积, 单位 L.
        /// </summary>
        public double VolumeLiters { get; }

        /// <summary>
        ///     溶剂水物质的量, 单位 mol.
        /// </summary>
        public double WaterMoles { get; }

        /// <summary>
        ///     离子强度, 单位 mol/L.
        /// </summary>
        public double IonicStrength { get; }

        /// <summary>
        ///     pH = -log10(a_H+).
        /// </summary>
        public double PH { get; }

        /// <summary>
        ///     pOH = -log10(a_OH-).
        /// </summary>
        public double POH { get; }

        /// <summary>
        ///     本次求解使用的设置.
        /// </summary>
        public EquilibriumSettings Settings { get; }

        /// <summary>
        ///     牛顿迭代次数.
        /// </summary>
        public int IterationCount { get; }

        /// <summary>
        ///     最终缩放后残差最大绝对值.
        /// </summary>
        public double MaxResidual { get; }

        /// <summary>
        ///     全部物种的浓度, 单位 mol/L.
        /// </summary>
        public ReadOnlyMemory<double> Concentrations => concentrations;

        /// <summary>
        ///     全部物种的活度, 水溶液为 γ·c, 溶剂与固相为 1.
        /// </summary>
        public ReadOnlyMemory<double> Activities => activities;

        /// <summary>
        ///     全部物种的物质的量, 单位 mol.
        /// </summary>
        public ReadOnlyMemory<double> Amounts => amounts;

        /// <summary>
        ///     物种总数.
        /// </summary>
        public int SpeciesCount => concentrations.Length;

        /// <summary>
        ///     获取指定物种的浓度.
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <returns>
        ///     浓度, 单位 mol/L.
        /// </returns>
        public double GetConcentration(int speciesId)
        {
            return concentrations[speciesId];
        }

        /// <summary>
        ///     获取指定物种的活度.
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <returns>
        ///     活度.
        /// </returns>
        public double GetActivity(int speciesId)
        {
            return activities[speciesId];
        }

        /// <summary>
        ///     获取指定物种的物质的量.
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <returns>
        ///     物质的量, 单位 mol.
        /// </returns>
        public double GetAmount(int speciesId)
        {
            return amounts[speciesId];
        }
    }
}
