using System;
using HydroLibra.Chemistry;
using HydroLibra.Chemistry.Volume;
using HydroLibra.Equilibrium;

namespace HydroLibra.Operations
{
    /// <summary>
    ///     纯函数操作执行器, 不调用求解器也不修改传入状态.
    /// </summary>
    public static class OperationExecutor
    {
        /// <summary>
        ///     执行一次滴加或移除操作.
        /// </summary>
        /// <param name="state">
        ///     当前溶液状态.
        /// </param>
        /// <param name="snapshot">
        ///     当前平衡快照; 移除非水物质时必需.
        /// </param>
        /// <param name="request">
        ///     操作请求.
        /// </param>
        /// <param name="settings">
        ///     平衡设置, 用于体积换算.
        /// </param>
        /// <returns>
        ///     操作结果.
        /// </returns>
        public static OperationOutcome Execute
        (
            SolutionState state,
            EquilibriumSnapshot? snapshot,
            OperationRequest request,
            EquilibriumSettings settings
        )
        {
            ArgumentNullException.ThrowIfNull(state);
            ArgumentNullException.ThrowIfNull(settings);
            if (request == null)
            {
                return OperationOutcome.Failure(OperationFailureReason.InvalidSubstance);
            }

            // 校验请求携带的物质、操作方向、计量模式与数值.
            NeutralSubstance? substance = request.Substance;
            if (substance == null)
            {
                return OperationOutcome.Failure(OperationFailureReason.InvalidSubstance);
            }

            if (request.Direction != OperationDirection.Dose && request.Direction != OperationDirection.Remove)
            {
                return OperationOutcome.Failure(OperationFailureReason.InvalidSubstance);
            }

            if (request.Mode != OperationMode.Amount && request.Mode != OperationMode.Solution)
            {
                return OperationOutcome.Failure(OperationFailureReason.InvalidSubstance);
            }

            double value = request.Value;
            if (!double.IsFinite(value) || value <= 0)
            {
                return OperationOutcome.Failure(OperationFailureReason.NonPositiveInput);
            }

            if (request.Mode == OperationMode.Solution && substance.IsWater)
            {
                return OperationOutcome.Failure(OperationFailureReason.WaterSolutionUnsupported);
            }

            if (request.Mode == OperationMode.Amount)
            {
                if (state.ComponentTotalsMoles.Length != substance.ComponentCounts.Length)
                {
                    return OperationOutcome.Failure(OperationFailureReason.InvalidSubstance);
                }

                return ExecuteAmountMode(state, snapshot, substance, request.Direction, value);
            }

            // 溶液模式先由浓度与体积换算溶质摩尔数, 再按体积模型换算对应水量.
            double concentration = request.Concentration;
            if (!double.IsFinite(concentration) || concentration < 0)
            {
                return OperationOutcome.Failure(OperationFailureReason.NonPositiveInput);
            }

            if (state.ComponentTotalsMoles.Length != substance.ComponentCounts.Length)
            {
                return OperationOutcome.Failure(OperationFailureReason.InvalidSubstance);
            }

            double waterMolarVolume = settings.WaterMolarVolumeLitersPerMole;
            if (!double.IsFinite(waterMolarVolume) || waterMolarVolume <= 0)
            {
                return OperationOutcome.Failure(OperationFailureReason.InvalidVolume);
            }

            double soluteMoles = concentration * value;
            if (!double.IsFinite(soluteMoles))
            {
                return OperationOutcome.Failure(OperationFailureReason.NonPositiveInput);
            }

            double deltaWaterMoles;
            if (settings.VolumeModel == VolumeModelKind.AdditiveVolume)
            {
                double soluteVolume = soluteMoles * substance.SoluteMolarVolumeLitersPerMole;
                if (!double.IsFinite(soluteVolume))
                {
                    return OperationOutcome.Failure(OperationFailureReason.InvalidVolume);
                }

                deltaWaterMoles = AdditiveVolumeModel.Instance.ComputeWaterMoles(value, soluteVolume, waterMolarVolume, out bool additiveValid);
                if (!additiveValid || !double.IsFinite(deltaWaterMoles) || deltaWaterMoles <= 0)
                {
                    return OperationOutcome.Failure(OperationFailureReason.InvalidVolume);
                }
            }
            else
            {
                deltaWaterMoles = WaterVolumeModel.Instance.ComputeWaterMoles(value, 0, waterMolarVolume, out bool waterValid);
                if (!waterValid || !double.IsFinite(deltaWaterMoles) || deltaWaterMoles <= 0)
                {
                    return OperationOutcome.Failure(OperationFailureReason.InvalidVolume);
                }
            }

            if (request.Direction == OperationDirection.Dose)
            {
                return BuildSuccess(state, substance, soluteMoles, deltaWaterMoles);
            }

            // 移除时还需校验游离离子量与剩余水量是否充足.
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot), "移除非水物质需要当前平衡快照.");
            }

            if (!HasEnoughFreeIon(snapshot, substance, soluteMoles))
            {
                return OperationOutcome.Failure(OperationFailureReason.InsufficientFreeIon);
            }

            if (!double.IsFinite(state.WaterMoles) || state.WaterMoles < deltaWaterMoles)
            {
                return OperationOutcome.Failure(OperationFailureReason.InsufficientWater);
            }

            double newWater = state.WaterMoles - deltaWaterMoles;
            if (newWater <= 0 || !double.IsFinite(newWater))
            {
                return OperationOutcome.Failure(OperationFailureReason.InvalidVolume);
            }

            return BuildSuccess(state, substance, -soluteMoles, -deltaWaterMoles);
        }

        /// <summary>
        ///     执行物质的量模式的滴加或移除操作.
        /// </summary>
        /// <param name="state">
        ///     当前溶液状态.
        /// </param>
        /// <param name="snapshot">
        ///     当前平衡快照; 移除非水物质时必需.
        /// </param>
        /// <param name="substance">
        ///     操作物质.
        /// </param>
        /// <param name="direction">
        ///     操作方向.
        /// </param>
        /// <param name="amountMoles">
        ///     滴加或移除的物质的量, 单位 mol.
        /// </param>
        /// <returns>
        ///     操作结果.
        /// </returns>
        private static OperationOutcome ExecuteAmountMode
        (
            SolutionState state,
            EquilibriumSnapshot? snapshot,
            NeutralSubstance substance,
            OperationDirection direction,
            double amountMoles
        )
        {
            // 水只改变水量, 不改变组分总量.
            if (substance.IsWater)
            {
                if (direction == OperationDirection.Dose)
                {
                    double newWater = state.WaterMoles + amountMoles;
                    if (!double.IsFinite(newWater) || newWater <= 0)
                    {
                        return OperationOutcome.Failure(OperationFailureReason.InvalidVolume);
                    }

                    return OperationOutcome.Success(state.WithWaterMoles(newWater));
                }

                if (!double.IsFinite(state.WaterMoles) || state.WaterMoles < amountMoles)
                {
                    return OperationOutcome.Failure(OperationFailureReason.InsufficientWater);
                }

                double reducedWater = state.WaterMoles - amountMoles;
                if (reducedWater <= 0 || !double.IsFinite(reducedWater))
                {
                    return OperationOutcome.Failure(OperationFailureReason.InvalidVolume);
                }

                return OperationOutcome.Success(state.WithWaterMoles(reducedWater));
            }

            // 非水物质按当前组分向量增减溶质, 移除前先校验游离离子量.
            if (direction == OperationDirection.Dose)
            {
                return BuildSuccess(state, substance, amountMoles, 0);
            }

            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot), "移除非水物质需要当前平衡快照.");
            }

            if (!HasEnoughFreeIon(snapshot, substance, amountMoles))
            {
                return OperationOutcome.Failure(OperationFailureReason.InsufficientFreeIon);
            }

            return BuildSuccess(state, substance, -amountMoles, 0);
        }

        /// <summary>
        ///     判断平衡快照中的游离阳离子与阴离子是否足以移除目标物质的量.
        /// </summary>
        /// <param name="snapshot">
        ///     当前平衡快照.
        /// </param>
        /// <param name="substance">
        ///     待移除的中性物质.
        /// </param>
        /// <param name="amountMoles">
        ///     待移除的物质的量, 单位 mol.
        /// </param>
        /// <returns>
        ///     两种游离离子均足够时返回 true.
        /// </returns>
        private static bool HasEnoughFreeIon(EquilibriumSnapshot snapshot, NeutralSubstance substance, double amountMoles)
        {
            double requiredCation = substance.CationCount * amountMoles;
            double requiredAnion = substance.AnionCount * amountMoles;
            double freeCation = snapshot.GetConcentration(substance.CationSpeciesId) * snapshot.VolumeLiters;
            double freeAnion = snapshot.GetConcentration(substance.AnionSpeciesId) * snapshot.VolumeLiters;
            if (!double.IsFinite(freeCation) || !double.IsFinite(freeAnion))
            {
                return false;
            }

            // 以 1e-15 绝对容差加 1e-12 相对容差吸收浮点舍入误差.
            double cationTolerance = 1e-15 + Math.Abs(requiredCation) * 1e-12;
            double anionTolerance = 1e-15 + Math.Abs(requiredAnion) * 1e-12;
            return freeCation + cationTolerance >= requiredCation && freeAnion + anionTolerance >= requiredAnion;
        }

        /// <summary>
        ///     以带符号的溶质与水量变化构造新的溶液状态.
        /// </summary>
        /// <param name="state">
        ///     当前溶液状态.
        /// </param>
        /// <param name="substance">
        ///     操作物质.
        /// </param>
        /// <param name="signedSoluteMoles">
        ///     带符号的溶质物质的量变化, 滴加为正, 移除为负.
        /// </param>
        /// <param name="signedWaterMoles">
        ///     带符号的水量变化, 单位 mol.
        /// </param>
        /// <returns>
        ///     操作结果.
        /// </returns>
        private static OperationOutcome BuildSuccess
        (
            SolutionState state,
            NeutralSubstance substance,
            double signedSoluteMoles,
            double signedWaterMoles
        )
        {
            double newWater = state.WaterMoles + signedWaterMoles;
            if (!double.IsFinite(newWater) || newWater <= 0)
            {
                return OperationOutcome.Failure(OperationFailureReason.InvalidVolume);
            }

            // 按组分累加变化量; 微小负值归零, 明显负值说明游离离子不足.
            int componentCount = state.ComponentTotalsMoles.Length;
            Span<double> totals = componentCount <= 128 ? stackalloc double[componentCount] : new double[componentCount];
            ReadOnlySpan<double> current = state.ComponentTotalsMoles.Span;
            ReadOnlySpan<double> substanceCounts = substance.ComponentCounts.Span;
            for (int index = 0; index < componentCount; index++)
            {
                double value = current[index] + signedSoluteMoles * substanceCounts[index];
                if (!double.IsFinite(value))
                {
                    return OperationOutcome.Failure(OperationFailureReason.InvalidVolume);
                }

                if (value < 0)
                {
                    if (value > -1e-9)
                    {
                        value = 0;
                    }
                    else
                    {
                        return OperationOutcome.Failure(OperationFailureReason.InsufficientFreeIon);
                    }
                }

                totals[index] = value;
            }

            return OperationOutcome.Success(new SolutionState(totals, newWater));
        }
    }
}
