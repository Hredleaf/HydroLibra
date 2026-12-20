using HydroLibra.Chemistry;
using HydroLibra.Operations;

namespace HydroLibra.Simulation
{
    /// <summary>
    ///     时间线上的一个滴加段或暂停段.
    /// </summary>
    public sealed class SimulationSegment
    {
        /// <summary>
        ///     滴加的中性物质; 暂停段可为 null.
        /// </summary>
        public NeutralSubstance? Substance { get; init; }

        /// <summary>
        ///     计量模式.
        /// </summary>
        public OperationMode Mode { get; init; } = OperationMode.Amount;

        /// <summary>
        ///     物质的量模式为 mol/s, 溶液模式为 L/s; 0 表示暂停段.
        /// </summary>
        public double Rate { get; init; }

        /// <summary>
        ///     溶液模式浓度, 单位 mol/L; 物质的量模式忽略.
        /// </summary>
        public double Concentration { get; init; }

        /// <summary>
        ///     该段时长, 单位 s.
        /// </summary>
        public double DurationSeconds { get; init; }

        /// <summary>
        ///     构造物质的量模式滴加段.
        /// </summary>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="rateMolesPerSecond">
        ///     滴加速率, 单位 mol/s.
        /// </param>
        /// <param name="durationSeconds">
        ///     持续时长, 单位 s.
        /// </param>
        /// <returns>
        ///     时间线片段.
        /// </returns>
        public static SimulationSegment DoseAmount(NeutralSubstance substance, double rateMolesPerSecond, double durationSeconds)
        {
            return new SimulationSegment
            {
                Substance = substance,
                Mode = OperationMode.Amount,
                Rate = rateMolesPerSecond,
                Concentration = 0,
                DurationSeconds = durationSeconds
            };
        }

        /// <summary>
        ///     构造溶液模式滴加段.
        /// </summary>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="volumeRateLitersPerSecond">
        ///     体积速率, 单位 L/s.
        /// </param>
        /// <param name="concentrationMolesPerLiter">
        ///     溶液浓度, 单位 mol/L.
        /// </param>
        /// <param name="durationSeconds">
        ///     持续时长, 单位 s.
        /// </param>
        /// <returns>
        ///     时间线片段.
        /// </returns>
        public static SimulationSegment DoseSolution
        (
            NeutralSubstance substance,
            double volumeRateLitersPerSecond,
            double concentrationMolesPerLiter,
            double durationSeconds
        )
        {
            return new SimulationSegment
            {
                Substance = substance,
                Mode = OperationMode.Solution,
                Rate = volumeRateLitersPerSecond,
                Concentration = concentrationMolesPerLiter,
                DurationSeconds = durationSeconds
            };
        }

        /// <summary>
        ///     构造暂停段.
        /// </summary>
        /// <param name="durationSeconds">
        ///     持续时长, 单位 s.
        /// </param>
        /// <returns>
        ///     时间线片段.
        /// </returns>
        public static SimulationSegment Pause(double durationSeconds)
        {
            return new SimulationSegment
            {
                Substance = null,
                Mode = OperationMode.Amount,
                Rate = 0,
                Concentration = 0,
                DurationSeconds = durationSeconds
            };
        }
    }
}
