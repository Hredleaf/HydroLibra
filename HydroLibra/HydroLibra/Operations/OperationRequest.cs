using HydroLibra.Chemistry;

namespace HydroLibra.Operations
{
    /// <summary>
    ///     一次滴加或移除操作的请求.
    /// </summary>
    public sealed class OperationRequest
    {
        /// <summary>
        ///     操作方向.
        /// </summary>
        public OperationDirection Direction { get; init; }

        /// <summary>
        ///     计量模式.
        /// </summary>
        public OperationMode Mode { get; init; }

        /// <summary>
        ///     参与操作的中性物质.
        /// </summary>
        public NeutralSubstance? Substance { get; init; }

        /// <summary>
        ///     物质的量模式为物质的量 mol; 溶液模式为体积 L.
        /// </summary>
        public double Value { get; init; }

        /// <summary>
        ///     溶液模式为浓度 mol/L; 物质的量模式忽略.
        /// </summary>
        public double Concentration { get; init; }

        /// <summary>
        ///     构造物质的量模式滴加请求.
        /// </summary>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="amountMoles">
        ///     滴加物质的量, 单位 mol.
        /// </param>
        /// <returns>
        ///     操作请求.
        /// </returns>
        public static OperationRequest DoseAmount(NeutralSubstance substance, double amountMoles)
        {
            return new OperationRequest
            {
                Direction = OperationDirection.Dose,
                Mode = OperationMode.Amount,
                Substance = substance,
                Value = amountMoles,
                Concentration = 0
            };
        }

        /// <summary>
        ///     构造物质的量模式移除请求.
        /// </summary>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="amountMoles">
        ///     移除物质的量, 单位 mol.
        /// </param>
        /// <returns>
        ///     操作请求.
        /// </returns>
        public static OperationRequest RemoveAmount(NeutralSubstance substance, double amountMoles)
        {
            return new OperationRequest
            {
                Direction = OperationDirection.Remove,
                Mode = OperationMode.Amount,
                Substance = substance,
                Value = amountMoles,
                Concentration = 0
            };
        }

        /// <summary>
        ///     构造溶液模式滴加请求.
        /// </summary>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="volumeLiters">
        ///     滴加溶液体积, 单位 L.
        /// </param>
        /// <param name="concentrationMolesPerLiter">
        ///     溶液浓度, 单位 mol/L.
        /// </param>
        /// <returns>
        ///     操作请求.
        /// </returns>
        public static OperationRequest DoseSolution(NeutralSubstance substance, double volumeLiters, double concentrationMolesPerLiter)
        {
            return new OperationRequest
            {
                Direction = OperationDirection.Dose,
                Mode = OperationMode.Solution,
                Substance = substance,
                Value = volumeLiters,
                Concentration = concentrationMolesPerLiter
            };
        }

        /// <summary>
        ///     构造溶液模式移除请求.
        /// </summary>
        /// <param name="substance">
        ///     中性物质.
        /// </param>
        /// <param name="volumeLiters">
        ///     移除溶液体积, 单位 L.
        /// </param>
        /// <param name="concentrationMolesPerLiter">
        ///     溶液浓度, 单位 mol/L.
        /// </param>
        /// <returns>
        ///     操作请求.
        /// </returns>
        public static OperationRequest RemoveSolution(NeutralSubstance substance, double volumeLiters, double concentrationMolesPerLiter)
        {
            return new OperationRequest
            {
                Direction = OperationDirection.Remove,
                Mode = OperationMode.Solution,
                Substance = substance,
                Value = volumeLiters,
                Concentration = concentrationMolesPerLiter
            };
        }
    }
}
