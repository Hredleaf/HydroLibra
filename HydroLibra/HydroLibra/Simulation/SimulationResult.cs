using System;

namespace HydroLibra.Simulation
{
    /// <summary>
    ///     模拟结果, 发布后不可变.
    /// </summary>
    public sealed class SimulationResult
    {
        private readonly double[] times;
        private readonly double[] ph;
        private readonly double[] poh;
        private readonly double[] ionicStrength;
        private readonly double[] volumes;
        private readonly double[] concentrations;

        internal SimulationResult
        (
            double[] times,
            double[] ph,
            double[] poh,
            double[] ionicStrength,
            double[] volumes,
            double[] concentrations,
            int sampleCount,
            int speciesCount,
            bool reachedMaxSamples,
            bool isComplete
        )
        {
            this.times = times;
            this.ph = ph;
            this.poh = poh;
            this.ionicStrength = ionicStrength;
            this.volumes = volumes;
            this.concentrations = concentrations;
            SampleCount = sampleCount;
            SpeciesCount = speciesCount;
            ReachedMaxSamples = reachedMaxSamples;
            IsComplete = isComplete;
        }

        /// <summary>
        ///     实际采样点数.
        /// </summary>
        public int SampleCount { get; }

        /// <summary>
        ///     物种总数.
        /// </summary>
        public int SpeciesCount { get; }

        /// <summary>
        ///     是否达到采样点上限.
        /// </summary>
        public bool ReachedMaxSamples { get; }

        /// <summary>
        ///     是否全部采样点均成功收敛.
        /// </summary>
        public bool IsComplete { get; }

        /// <summary>
        ///     采样时间数组, 单位 s, 升序, 含 0 与总时长.
        /// </summary>
        public ReadOnlyMemory<double> Times => times.AsMemory(0, SampleCount);

        /// <summary>
        ///     各采样点 pH.
        /// </summary>
        public ReadOnlyMemory<double> PH => ph.AsMemory(0, SampleCount);

        /// <summary>
        ///     各采样点 pOH.
        /// </summary>
        public ReadOnlyMemory<double> POH => poh.AsMemory(0, SampleCount);

        /// <summary>
        ///     各采样点离子强度, 单位 mol/L.
        /// </summary>
        public ReadOnlyMemory<double> IonicStrength => ionicStrength.AsMemory(0, SampleCount);

        /// <summary>
        ///     各采样点体积, 单位 L.
        /// </summary>
        public ReadOnlyMemory<double> Volumes => volumes.AsMemory(0, SampleCount);

        /// <summary>
        ///     所有物种浓度矩阵, 行主序 [sampleIndex * SpeciesCount + speciesId], 单位 mol/L.
        /// </summary>
        public ReadOnlyMemory<double> Concentrations => concentrations.AsMemory(0, SampleCount * SpeciesCount);

        /// <summary>
        ///     获取指定采样点指定物种的浓度.
        /// </summary>
        /// <param name="sampleIndex">
        ///     采样点索引.
        /// </param>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <returns>
        ///     浓度, 单位 mol/L.
        /// </returns>
        public double GetConcentration(int sampleIndex, int speciesId)
        {
            if (sampleIndex < 0 || sampleIndex >= SampleCount)
            {
                throw new ArgumentOutOfRangeException(nameof(sampleIndex), "采样点索引超出范围.");
            }

            if (speciesId < 0 || speciesId >= SpeciesCount)
            {
                throw new ArgumentOutOfRangeException(nameof(speciesId), "物种索引超出范围.");
            }

            return concentrations[sampleIndex * SpeciesCount + speciesId];
        }
    }
}
