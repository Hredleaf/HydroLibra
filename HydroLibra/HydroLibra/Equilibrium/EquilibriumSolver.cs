using System;
using System.Threading;
using HydroLibra.Chemistry;
using HydroLibra.Chemistry.Activity;

namespace HydroLibra.Equilibrium
{
    /// <summary>
    ///     通用水溶液平衡求解器, 非线程安全.
    /// </summary>
    public sealed class EquilibriumSolver
    {
        // 固定 298.15 K 下的求解参数: ln(10) 换算系数、收敛阈值、牛顿最大迭代数、
        // 对数浓度与对数体积最大步长、固相移除阈值与饱和度判定阈值.
        private const double NaturalLogOfTen = 2.30258509299404568402;
        private const double ConvergenceTolerance = 1e-9;
        private const int MaximumNewtonIterations = 80;
        private const double MaximumLogConcentrationStep = 4.0;
        private const double MaximumLogVolumeStep = 2.0;
        private const double SolidRemovalTolerance = 1e-12;
        private const double SolidSaturationThreshold = 1e-8;

        /// <summary>
        ///     化学目录.
        /// </summary>
        private readonly ChemicalCatalog catalog;
        /// <summary>
        ///     求解器独享的可复用工作区.
        /// </summary>
        private readonly SolverWorkspace internalWorkspace;

        /// <summary>
        ///     构造平衡求解器.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        public EquilibriumSolver(ChemicalCatalog catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            this.catalog = catalog;
            internalWorkspace = new SolverWorkspace(catalog);
        }

        /// <summary>
        ///     创建可复用求解工作区.
        /// </summary>
        /// <returns>
        ///     新的工作区.
        /// </returns>
        public SolverWorkspace CreateWorkspace()
        {
            return new SolverWorkspace(catalog);
        }

        /// <summary>
        ///     求解平衡并返回不可变快照.
        /// </summary>
        /// <param name="state">
        ///     溶液状态.
        /// </param>
        /// <param name="settings">
        ///     平衡设置.
        /// </param>
        /// <param name="cancellationToken">
        ///     取消令牌.
        /// </param>
        /// <returns>
        ///     求解结果.
        /// </returns>
        public EquilibriumSolveResult Solve(SolutionState state, EquilibriumSettings settings, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(state);
            ArgumentNullException.ThrowIfNull(settings);
            EquilibriumSolveResult result = SolveInPlace(state, settings, internalWorkspace, cancellationToken);
            if (!result.IsConverged)
            {
                return new EquilibriumSolveResult(false, result.IterationCount, result.MaxResidual, null, result.FailureReason);
            }

            // 收敛后将工作区结果复制为独立数组, 构造不可变平衡快照.
            int speciesCount = internalWorkspace.SpeciesCount;
            double[] concentrations = new double[speciesCount];
            double[] activities = new double[speciesCount];
            double[] amounts = new double[speciesCount];
            Array.Copy(internalWorkspace.OutputConcentrations, concentrations, speciesCount);
            Array.Copy(internalWorkspace.OutputActivities, activities, speciesCount);
            Array.Copy(internalWorkspace.OutputAmounts, amounts, speciesCount);
            EquilibriumSnapshot snapshot = new EquilibriumSnapshot
            (
                concentrations,
                activities,
                amounts,
                internalWorkspace.ResultVolumeLiters,
                internalWorkspace.ResultWaterMoles,
                internalWorkspace.ResultIonicStrength,
                internalWorkspace.ResultPH,
                internalWorkspace.ResultPOH,
                settings,
                internalWorkspace.ResultIterationCount,
                internalWorkspace.ResultMaxResidual
            );
            return new EquilibriumSolveResult(true, result.IterationCount, result.MaxResidual, snapshot, null);
        }

        /// <summary>
        ///     在工作区中原位求解平衡, 结果写入工作区复用数组.
        /// </summary>
        /// <param name="state">
        ///     溶液状态.
        /// </param>
        /// <param name="settings">
        ///     平衡设置.
        /// </param>
        /// <param name="workspace">
        ///     求解工作区.
        /// </param>
        /// <param name="cancellationToken">
        ///     取消令牌.
        /// </param>
        /// <returns>
        ///     求解结果; Snapshot 恒为 null.
        /// </returns>
        public EquilibriumSolveResult SolveInPlace
        (
            SolutionState state,
            EquilibriumSettings settings,
            SolverWorkspace workspace,
            CancellationToken cancellationToken = default
        )
        {
            ArgumentNullException.ThrowIfNull(state);
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(workspace);
            if (!ReferenceEquals(workspace.Catalog, catalog))
            {
                throw new ArgumentException("工作区不属于当前化学目录.", nameof(workspace));
            }

            if (state.ComponentTotalsMoles.Length != catalog.ComponentCount)
            {
                throw new ArgumentException("溶液状态的组分总数与化学目录不一致.", nameof(state));
            }

            settings.Validate();
            cancellationToken.ThrowIfCancellationRequested();

            // 仅对总量大于 0 的组分置位, 选择对应的已编译子系统.
            ulong mask = 0;
            ReadOnlySpan<double> totalsSpan = state.ComponentTotalsMoles.Span;
            for (int component = 0; component < catalog.ComponentCount; component++)
            {
                if (totalsSpan[component] > 0)
                {
                    mask |= 1UL << component;
                }
            }

            CompiledSubsystem subsystem = catalog.GetSubsystem(mask);
            IActivityModel activityModel = workspace.GetActivityModel(settings);
            double waterMolarVolume = settings.WaterMolarVolumeLitersPerMole;
            bool additiveVolume = settings.VolumeModel == Chemistry.Volume.VolumeModelKind.AdditiveVolume;

            int activeSpeciesCount = subsystem.ActiveSpeciesCount;
            int activeComponentCount = subsystem.ActiveComponentCount;
            int activeSolidCandidateCount = subsystem.ActiveSolidCount;

            // 将活跃物种的电荷与摩尔体积紧凑同步到工作区数组.
            for (int index = 0; index < activeSpeciesCount; index++)
            {
                int physicalSpecies = subsystem.ActiveSpeciesIndices[index];
                workspace.ChargeActive[index] = workspace.SpeciesCharge[physicalSpecies];
                workspace.ChargeSquaredActive[index] = workspace.SpeciesChargeSquared[physicalSpecies];
                workspace.MolarVolumeActive[index] = workspace.SpeciesMolarVolume[physicalSpecies];
            }

            for (int component = 0; component < activeComponentCount; component++)
            {
                workspace.ComponentTotalsActive[component] = state.GetComponentMoles(subsystem.ActiveComponentIndices[component]);
            }

            // 以纯水体积作为初值, 无效时退化为极小正体积.
            double initialVolume = state.WaterMoles * waterMolarVolume;
            if (!double.IsFinite(initialVolume) || initialVolume <= 0)
            {
                initialVolume = 1e-12;
            }

            // 计算冷启动浓度初值, 并准备暖启动与冷启动两次尝试.
            ComputeColdStart(workspace, subsystem, initialVolume);

            bool wasWarm = workspace.HasLastSolution;
            int totalIterations = 0;
            double finalResidual = 0;
            bool converged = false;
            string? failureReason = null;
            // 优先使用上一解暖启动; 暖启动失败时执行一次冷启动重试.
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool useWarm = attempt == 0 && wasWarm;
                cancellationToken.ThrowIfCancellationRequested();
                if (SolveAttempt(
                    state,
                    settings,
                    workspace,
                    subsystem,
                    activityModel,
                    waterMolarVolume,
                    additiveVolume,
                    mask,
                    useWarm,
                    ref totalIterations,
                    cancellationToken,
                    out finalResidual,
                    out failureReason))
                {
                    converged = true;
                    break;
                }

                if (attempt == 0 && !useWarm)
                {
                    break;
                }
            }

            // 两次尝试仍未收敛时记录失败原因并清空暖启动缓存.
            if (!converged)
            {
                workspace.ResultIsConverged = false;
                workspace.ResultIterationCount = totalIterations;
                workspace.ResultMaxResidual = finalResidual;
                workspace.ResultFailureReason = failureReason ?? "平衡求解未收敛";
                workspace.HasLastSolution = false;
                return new EquilibriumSolveResult(false, totalIterations, finalResidual, null, workspace.ResultFailureReason);
            }

            workspace.ResultIsConverged = true;
            workspace.ResultIterationCount = totalIterations;
            workspace.ResultMaxResidual = finalResidual;
            workspace.ResultFailureReason = null;
            return new EquilibriumSolveResult(true, totalIterations, finalResidual, null, null);
        }

        /// <summary>
        ///     根据活跃组分总量与物种计量系数估算冷启动浓度初值.
        /// </summary>
        /// <param name="workspace">
        ///     求解工作区.
        /// </param>
        /// <param name="subsystem">
        ///     已编译子系统.
        /// </param>
        /// <param name="initialVolume">
        ///     初始体积估计, 单位 L.
        /// </param>
        private void ComputeColdStart(SolverWorkspace workspace, CompiledSubsystem subsystem, double initialVolume)
        {
            // 对每个物种取其所含各组分均摊浓度的保守下界, 无有效组分时回退为 1e-7 mol/L.
            int activeSpeciesCount = subsystem.ActiveSpeciesCount;
            int activeComponentCount = subsystem.ActiveComponentCount;
            for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
            {
                double candidate = double.PositiveInfinity;
                bool hasComponent = false;
                for (int component = 0; component < activeComponentCount; component++)
                {
                    double coefficient = subsystem.SpeciesComponents[component * activeSpeciesCount + speciesIndex];
                    if (coefficient <= 0)
                    {
                        continue;
                    }

                    hasComponent = true;
                    int containingSpecies = 0;
                    for (int other = 0; other < activeSpeciesCount; other++)
                    {
                        if (subsystem.SpeciesComponents[component * activeSpeciesCount + other] > 0)
                        {
                            containingSpecies++;
                        }
                    }

                    double total = workspace.ComponentTotalsActive[component];
                    double value = total / initialVolume / (containingSpecies * coefficient);
                    if (value < candidate)
                    {
                        candidate = value;
                    }
                }

                if (!hasComponent || !double.IsFinite(candidate))
                {
                    candidate = 1e-7;
                }

                if (candidate < 1e-12)
                {
                    candidate = 1e-12;
                }

                workspace.ColdConcentration[speciesIndex] = candidate;
            }
        }

        /// <summary>
        ///     在给定初始策略下执行一次完整平衡求解, 包含活跃固相集迭代与阻尼牛顿求解.
        /// </summary>
        /// <param name="state">
        ///     溶液状态.
        /// </param>
        /// <param name="settings">
        ///     平衡设置.
        /// </param>
        /// <param name="workspace">
        ///     求解工作区.
        /// </param>
        /// <param name="subsystem">
        ///     已编译子系统.
        /// </param>
        /// <param name="activityModel">
        ///     活度模型.
        /// </param>
        /// <param name="waterMolarVolume">
        ///     水的摩尔体积, 单位 L/mol.
        /// </param>
        /// <param name="additiveVolume">
        ///     是否使用溶质加和体积模型.
        /// </param>
        /// <param name="mask">
        ///     活跃组分位掩码.
        /// </param>
        /// <param name="useWarm">
        ///     是否使用上一收敛解进行暖启动.
        /// </param>
        /// <param name="totalIterations">
        ///     累计牛顿迭代次数, 在调用之间累加.
        /// </param>
        /// <param name="cancellationToken">
        ///     取消令牌.
        /// </param>
        /// <param name="finalResidual">
        ///     输出最终残差最大值.
        /// </param>
        /// <param name="failureReason">
        ///     输出失败原因, 成功时为 null.
        /// </param>
        /// <returns>
        ///     求解收敛时返回 true.
        /// </returns>
        private bool SolveAttempt
        (
            SolutionState state,
            EquilibriumSettings settings,
            SolverWorkspace workspace,
            CompiledSubsystem subsystem,
            IActivityModel activityModel,
            double waterMolarVolume,
            bool additiveVolume,
            ulong mask,
            bool useWarm,
            ref int totalIterations,
            CancellationToken cancellationToken,
            out double finalResidual,
            out string? failureReason
        )
        {
            finalResidual = double.PositiveInfinity;
            failureReason = null;
            int activeSpeciesCount = subsystem.ActiveSpeciesCount;
            int activeSolidCandidateCount = subsystem.ActiveSolidCount;

            // 重置固相活跃标记与固相量候选.
            for (int solid = 0; solid < activeSolidCandidateCount; solid++)
            {
                workspace.SolidActiveFlag[solid] = false;
                workspace.SolidAmountsCandidate[solid] = 0;
            }

            // 暖启动沿用上一收敛解的浓度、体积与固相量; 冷启动使用冷启动浓度与纯水体积.
            if (useWarm)
            {
                for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
                {
                    int physicalSpecies = subsystem.ActiveSpeciesIndices[speciesIndex];
                    double previous = workspace.LastAqueousConcentrations[physicalSpecies];
                    if (double.IsFinite(previous) && previous > 0)
                    {
                        workspace.Z[speciesIndex] = Math.Log(previous);
                    }
                    else
                    {
                        workspace.Z[speciesIndex] = Math.Log(workspace.ColdConcentration[speciesIndex]);
                    }
                }

                double previousVolume = workspace.LastVolume;
                if (double.IsFinite(previousVolume) && previousVolume > 0)
                {
                    workspace.Z[activeSpeciesCount] = Math.Log(previousVolume);
                }
                else
                {
                    double fallbackVolume = state.WaterMoles * waterMolarVolume;
                    if (!double.IsFinite(fallbackVolume) || fallbackVolume <= 0)
                    {
                        fallbackVolume = 1e-12;
                    }

                    workspace.Z[activeSpeciesCount] = Math.Log(fallbackVolume);
                }

                for (int solid = 0; solid < activeSolidCandidateCount; solid++)
                {
                    int physicalSolid = subsystem.ActiveSolidSpeciesIndices[solid];
                    double amount = workspace.LastSolidAmounts[physicalSolid];
                    if (double.IsFinite(amount) && amount > 1e-10)
                    {
                        workspace.SolidActiveFlag[solid] = true;
                        workspace.SolidAmountsCandidate[solid] = amount;
                    }
                }
            }
            else
            {
                for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
                {
                    workspace.Z[speciesIndex] = Math.Log(workspace.ColdConcentration[speciesIndex]);
                }

                double fallbackVolume = state.WaterMoles * waterMolarVolume;
                if (!double.IsFinite(fallbackVolume) || fallbackVolume <= 0)
                {
                    fallbackVolume = 1e-12;
                }

                workspace.Z[activeSpeciesCount] = Math.Log(fallbackVolume);
            }

            // 外层迭代调整活跃固相集, 上限随候选固相数增长.
            int maximumOuterIterations = 4 * activeSolidCandidateCount + 8;
            for (int outer = 0; outer < maximumOuterIterations; outer++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // 将活跃固相量追加为牛顿变量, 并记录其局部索引.
                int activeSolidCount = 0;
                for (int solid = 0; solid < activeSolidCandidateCount; solid++)
                {
                    if (workspace.SolidActiveFlag[solid])
                    {
                        workspace.SolidVariableLocalIndices[activeSolidCount] = solid;
                        workspace.Z[activeSpeciesCount + 1 + activeSolidCount] = workspace.SolidAmountsCandidate[solid];
                        activeSolidCount++;
                    }
                }

                // 在当前活跃固相集下求解阻尼牛顿系统.
                double maxResidual;
                if (!SolveNewton(
                    state,
                    settings,
                    workspace,
                    subsystem,
                    activityModel,
                    waterMolarVolume,
                    additiveVolume,
                    activeSolidCount,
                    ref totalIterations,
                    cancellationToken,
                    out maxResidual,
                    out string? newtonFailure))
                {
                    finalResidual = maxResidual;
                    failureReason = newtonFailure;
                    return false;
                }

                // 回写牛顿解得到的活跃固相量.
                for (int variable = 0; variable < activeSolidCount; variable++)
                {
                    int local = workspace.SolidVariableLocalIndices[variable];
                    workspace.SolidAmountsCandidate[local] = workspace.Z[activeSpeciesCount + 1 + variable];
                }

                // 若某固相量显著为负, 将其移出活跃集并重新求解.
                int mostNegativeSolid = -1;
                double mostNegativeAmount = -SolidRemovalTolerance;
                for (int variable = 0; variable < activeSolidCount; variable++)
                {
                    int local = workspace.SolidVariableLocalIndices[variable];
                    double amount = workspace.SolidAmountsCandidate[local];
                    if (amount < mostNegativeAmount)
                    {
                        mostNegativeAmount = amount;
                        mostNegativeSolid = local;
                    }
                }

                if (mostNegativeSolid >= 0)
                {
                    workspace.SolidActiveFlag[mostNegativeSolid] = false;
                    workspace.SolidAmountsCandidate[mostNegativeSolid] = 0;
                    continue;
                }

                for (int solid = 0; solid < activeSolidCandidateCount; solid++)
                {
                    if (workspace.SolidAmountsCandidate[solid] < 0)
                    {
                        workspace.SolidAmountsCandidate[solid] = 0;
                    }
                }

                // 计算离子强度与各物种对数活度, 用于判断未活跃固相的饱和度.
                double ionicStrength = ComputeIonicStrength(subsystem, workspace, activeSpeciesCount);
                double[] logActivities = workspace.ConcentrationActive;
                for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
                {
                    double concentration = Math.Exp(workspace.Z[speciesIndex]);
                    double lnGamma = activityModel.GetLnGamma(workspace.ChargeActive[speciesIndex], ionicStrength);
                    logActivities[speciesIndex] = workspace.Z[speciesIndex] + lnGamma;
                    _ = concentration;
                }

                // 选取饱和度指数最高的未活跃固相加入活跃集, 直到没有过饱和固相.
                int bestSolid = -1;
                double bestSaturationIndex = SolidSaturationThreshold;
                for (int solid = 0; solid < activeSolidCandidateCount; solid++)
                {
                    if (workspace.SolidActiveFlag[solid])
                    {
                        continue;
                    }

                    int offset = solid * activeSpeciesCount;
                    double sum = 0;
                    for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
                    {
                        double coefficient = subsystem.SolidStoichiometry[offset + speciesIndex];
                        if (coefficient != 0)
                        {
                            sum += coefficient * logActivities[speciesIndex];
                        }
                    }

                    double saturationIndex = (sum - subsystem.SolidNaturalLogK[solid]) / NaturalLogOfTen;
                    if (saturationIndex > bestSaturationIndex)
                    {
                        bestSaturationIndex = saturationIndex;
                        bestSolid = solid;
                    }
                }

                if (bestSolid >= 0)
                {
                    workspace.SolidActiveFlag[bestSolid] = true;
                    workspace.SolidAmountsCandidate[bestSolid] = 1e-9;
                    continue;
                }

                // 活跃固相集稳定且无过饱和固相, 回填最终输出并返回成功.
                finalResidual = maxResidual;
                FillOutputs(state, settings, workspace, subsystem, activityModel, waterMolarVolume, additiveVolume, activeSolidCount, mask, maxResidual, totalIterations);
                return true;
            }

            failureReason = "固相活跃集迭代超过上限";
            return false;
        }

        /// <summary>
        ///     按 I = 0.5 * sum(z_i^2 * c_i) 计算当前活跃物种的离子强度.
        /// </summary>
        /// <param name="subsystem">
        ///     已编译子系统.
        /// </param>
        /// <param name="workspace">
        ///     求解工作区.
        /// </param>
        /// <param name="activeSpeciesCount">
        ///     活跃水溶液物种数量.
        /// </param>
        /// <returns>
        ///     离子强度, 单位 mol/L.
        /// </returns>
        private double ComputeIonicStrength(CompiledSubsystem subsystem, SolverWorkspace workspace, int activeSpeciesCount)
        {
            double sum = 0;
            for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
            {
                double concentration = Math.Exp(workspace.Z[speciesIndex]);
                sum += workspace.ChargeSquaredActive[speciesIndex] * concentration;
            }

            return 0.5 * sum;
        }

        /// <summary>
        ///     使用带步长限制与回溯线搜索的阻尼牛顿法求解当前非线性方程组.
        /// </summary>
        /// <param name="state">
        ///     溶液状态.
        /// </param>
        /// <param name="settings">
        ///     平衡设置.
        /// </param>
        /// <param name="workspace">
        ///     求解工作区.
        /// </param>
        /// <param name="subsystem">
        ///     已编译子系统.
        /// </param>
        /// <param name="activityModel">
        ///     活度模型.
        /// </param>
        /// <param name="waterMolarVolume">
        ///     水的摩尔体积, 单位 L/mol.
        /// </param>
        /// <param name="additiveVolume">
        ///     是否使用溶质加和体积模型.
        /// </param>
        /// <param name="activeSolidCount">
        ///     当前活跃固相数量.
        /// </param>
        /// <param name="totalIterations">
        ///     累计牛顿迭代次数.
        /// </param>
        /// <param name="cancellationToken">
        ///     取消令牌.
        /// </param>
        /// <param name="finalMaxResidual">
        ///     输出最终残差最大绝对值.
        /// </param>
        /// <param name="failureReason">
        ///     输出失败原因, 成功时为 null.
        /// </param>
        /// <returns>
        ///     牛顿迭代收敛时返回 true.
        /// </returns>
        private bool SolveNewton
        (
            SolutionState state,
            EquilibriumSettings settings,
            SolverWorkspace workspace,
            CompiledSubsystem subsystem,
            IActivityModel activityModel,
            double waterMolarVolume,
            bool additiveVolume,
            int activeSolidCount,
            ref int totalIterations,
            CancellationToken cancellationToken,
            out double finalMaxResidual,
            out string? failureReason
        )
        {
            finalMaxResidual = double.PositiveInfinity;
            failureReason = null;
            // 阻尼牛顿迭代: 组装残差与雅可比, 线性求解后做步长限制与回溯线搜索.
            int activeSpeciesCount = subsystem.ActiveSpeciesCount;
            int dimension = activeSpeciesCount + 1 + activeSolidCount;
            for (int iteration = 0; iteration < MaximumNewtonIterations; iteration++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                totalIterations++;
                EvaluateSystem(
                    state,
                    workspace,
                    subsystem,
                    activityModel,
                    waterMolarVolume,
                    additiveVolume,
                    activeSolidCount,
                    workspace.Z,
                    workspace.Residual,
                    workspace.Jacobian,
                    true,
                    out bool isFinite,
                    out double maxAbs,
                    out double l2Norm);
                if (!isFinite)
                {
                    failureReason = "残差出现非有限值";
                    return false;
                }

                finalMaxResidual = maxAbs;
                if (maxAbs <= ConvergenceTolerance)
                {
                    return true;
                }

                // 使用带部分选主的 LU 分解求解 J * Delta = -Residual.
                if (!SolveLinearSystem(workspace, dimension))
                {
                    failureReason = "雅可比矩阵奇异";
                    return false;
                }

                // 限制对数浓度步长与对数体积步长, 避免指数映射溢出.
                double scale = 1.0;
                double maximumLogStep = 0;
                for (int index = 0; index < activeSpeciesCount; index++)
                {
                    double magnitude = Math.Abs(workspace.Delta[index]);
                    if (magnitude > maximumLogStep)
                    {
                        maximumLogStep = magnitude;
                    }
                }

                if (maximumLogStep > MaximumLogConcentrationStep)
                {
                    double factor = MaximumLogConcentrationStep / maximumLogStep;
                    if (factor < scale)
                    {
                        scale = factor;
                    }
                }

                double volumeStep = Math.Abs(workspace.Delta[activeSpeciesCount]);
                if (volumeStep > MaximumLogVolumeStep)
                {
                    double factor = MaximumLogVolumeStep / volumeStep;
                    if (factor < scale)
                    {
                        scale = factor;
                    }
                }

                // 回溯线搜索: 逐步减半步长, 只接受使残差 L2 范数下降的试探点.
                double alpha = scale;
                bool accepted = false;
                double trialMax = double.PositiveInfinity;
                for (int lineSearch = 0; lineSearch < 24; lineSearch++)
                {
                    for (int index = 0; index < dimension; index++)
                    {
                        workspace.TrialZ[index] = workspace.Z[index] + alpha * workspace.Delta[index];
                    }

                    EvaluateSystem(
                        state,
                        workspace,
                        subsystem,
                        activityModel,
                        waterMolarVolume,
                        additiveVolume,
                        activeSolidCount,
                        workspace.TrialZ,
                        workspace.TrialResidual,
                        workspace.Jacobian,
                        false,
                        out bool trialFinite,
                        out double trialMaxResidual,
                        out double trialL2Norm);
                    if (trialFinite && trialL2Norm < l2Norm)
                    {
                        accepted = true;
                        trialMax = trialMaxResidual;
                        break;
                    }

                    alpha *= 0.5;
                }

                if (!accepted)
                {
                    failureReason = "线搜索无法降低残差";
                    return false;
                }

                for (int index = 0; index < dimension; index++)
                {
                    workspace.Z[index] = workspace.TrialZ[index];
                }

                // 接受试探步并检查新残差是否已满足收敛阈值.
                finalMaxResidual = trialMax;
                if (trialMax <= ConvergenceTolerance)
                {
                    return true;
                }
            }

            failureReason = "牛顿迭代超过最大次数";
            return false;
        }

        /// <summary>
        ///     计算当前迭代点的残差向量, 并在需要时同时计算雅可比矩阵.
        /// </summary>
        /// <param name="state">
        ///     溶液状态.
        /// </param>
        /// <param name="workspace">
        ///     求解工作区.
        /// </param>
        /// <param name="subsystem">
        ///     已编译子系统.
        /// </param>
        /// <param name="activityModel">
        ///     活度模型.
        /// </param>
        /// <param name="waterMolarVolume">
        ///     水的摩尔体积, 单位 L/mol.
        /// </param>
        /// <param name="additiveVolume">
        ///     是否使用溶质加和体积模型.
        /// </param>
        /// <param name="activeSolidCount">
        ///     当前活跃固相数量.
        /// </param>
        /// <param name="z">
        ///     未知量向量: 前 activeSpeciesCount 项为对数浓度, 随后为对数体积与活跃固相物质的量.
        /// </param>
        /// <param name="residual">
        ///     输出残差向量.
        /// </param>
        /// <param name="jacobian">
        ///     输出雅可比矩阵; computeJacobian 为 false 时不写入.
        /// </param>
        /// <param name="computeJacobian">
        ///     是否同时计算雅可比矩阵.
        /// </param>
        /// <param name="isFinite">
        ///     输出计算过程是否全部为有限值.
        /// </param>
        /// <param name="maxAbs">
        ///     输出残差最大绝对值.
        /// </param>
        /// <param name="l2Norm">
        ///     输出残差 L2 范数.
        /// </param>
        private void EvaluateSystem
        (
            SolutionState state,
            SolverWorkspace workspace,
            CompiledSubsystem subsystem,
            IActivityModel activityModel,
            double waterMolarVolume,
            bool additiveVolume,
            int activeSolidCount,
            double[] z,
            double[] residual,
            double[] jacobian,
            bool computeJacobian,
            out bool isFinite,
            out double maxAbs,
            out double l2Norm
        )
        {
            int activeSpeciesCount = subsystem.ActiveSpeciesCount;
            int activeComponentCount = subsystem.ActiveComponentCount;
            int reactionCount = subsystem.IndependentReactionCount;
            int dimension = activeSpeciesCount + 1 + activeSolidCount;

            // 由对数浓度还原实际浓度, 同时累计离子强度并检查数值有限性.
            double ionicStrength = 0;
            for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
            {
                double value = z[speciesIndex];
                double concentration;
                if (value > 700)
                {
                    concentration = double.PositiveInfinity;
                }
                else
                {
                    concentration = Math.Exp(value);
                }

                if (!double.IsFinite(concentration))
                {
                    isFinite = false;
                    maxAbs = double.PositiveInfinity;
                    l2Norm = double.PositiveInfinity;
                    return;
                }

                workspace.ConcentrationActive[speciesIndex] = concentration;
                ionicStrength += 0.5 * workspace.ChargeSquaredActive[speciesIndex] * concentration;
            }

            if (!double.IsFinite(ionicStrength))
            {
                isFinite = false;
                maxAbs = double.PositiveInfinity;
                l2Norm = double.PositiveInfinity;
                return;
            }

            // 计算各物种活度系数对数及其对离子强度的导数.
            for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
            {
                int physicalSpecies = subsystem.ActiveSpeciesIndices[speciesIndex];
                double charge = workspace.SpeciesCharge[physicalSpecies];
                workspace.LnGammaActive[speciesIndex] = activityModel.GetLnGamma(charge, ionicStrength);
                workspace.DLnGammaActive[speciesIndex] = activityModel.GetDLnGammaDI(charge, ionicStrength);
            }

            double volume = Math.Exp(z[activeSpeciesCount]);
            if (!double.IsFinite(volume) || volume <= 0)
            {
                isFinite = false;
                maxAbs = double.PositiveInfinity;
                l2Norm = double.PositiveInfinity;
                return;
            }

            if (computeJacobian)
            {
                Array.Clear(jacobian, 0, dimension * dimension);
            }

            // 方程 1: 独立水溶液反应的质量作用定律残差与雅可比.
            int row = 0;
            for (int reaction = 0; reaction < reactionCount; reaction++)
            {
                int offset = reaction * activeSpeciesCount;
                double sum = 0;
                double sumDerivative = 0;
                for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
                {
                    double coefficient = subsystem.BasisStoichiometry[offset + speciesIndex];
                    if (coefficient != 0)
                    {
                        sum += coefficient * (z[speciesIndex] + workspace.LnGammaActive[speciesIndex]);
                        sumDerivative += coefficient * workspace.DLnGammaActive[speciesIndex];
                    }
                }

                residual[row] = sum - subsystem.BasisNaturalLogK[reaction];
                if (computeJacobian)
                {
                    int rowOffset = row * dimension;
                    for (int column = 0; column < activeSpeciesCount; column++)
                    {
                        double coefficient = subsystem.BasisStoichiometry[offset + column];
                        double derivative = coefficient +
                            sumDerivative * 0.5 * workspace.ChargeSquaredActive[column] * workspace.ConcentrationActive[column];
                        jacobian[rowOffset + column] = derivative;
                    }
                }

                row++;
            }

            // 方程 2: 组分物料衡算残差, 包含溶解态与活跃固相, 按组分总量归一化.
            for (int component = 0; component < activeComponentCount; component++)
            {
                double total = workspace.ComponentTotalsActive[component];
                int offset = component * activeSpeciesCount;
                double dissolvedSum = 0;
                for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
                {
                    double coefficient = subsystem.SpeciesComponents[offset + speciesIndex];
                    if (coefficient != 0)
                    {
                        dissolvedSum += coefficient * workspace.ConcentrationActive[speciesIndex];
                    }
                }

                double solidSum = 0;
                for (int variable = 0; variable < activeSolidCount; variable++)
                {
                    int localSolid = workspace.SolidVariableLocalIndices[variable];
                    double coefficient = subsystem.SolidComponents[localSolid * activeComponentCount + component];
                    if (coefficient != 0)
                    {
                        solidSum += coefficient * z[activeSpeciesCount + 1 + variable];
                    }
                }

                residual[row] = (volume * dissolvedSum + solidSum - total) / total;
                if (computeJacobian)
                {
                    int rowOffset = row * dimension;
                    for (int column = 0; column < activeSpeciesCount; column++)
                    {
                        double coefficient = subsystem.SpeciesComponents[offset + column];
                        if (coefficient != 0)
                        {
                            jacobian[rowOffset + column] = volume * coefficient * workspace.ConcentrationActive[column] / total;
                        }
                    }

                    jacobian[rowOffset + activeSpeciesCount] = volume * dissolvedSum / total;
                    for (int variable = 0; variable < activeSolidCount; variable++)
                    {
                        int localSolid = workspace.SolidVariableLocalIndices[variable];
                        jacobian[rowOffset + activeSpeciesCount + 1 + variable] =
                            subsystem.SolidComponents[localSolid * activeComponentCount + component] / total;
                    }
                }

                row++;
            }

            // 方程 3: 电中性条件, 按总物质的量浓度缩放以改善条件数.
            double chargeSum = 0;
            double totalMoles = 0;
            for (int component = 0; component < activeComponentCount; component++)
            {
                totalMoles += workspace.ComponentTotalsActive[component];
            }

            for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
            {
                chargeSum += workspace.ChargeActive[speciesIndex] * workspace.ConcentrationActive[speciesIndex];
            }

            double chargeScale = Math.Max(1e-6, totalMoles / volume);
            if (!double.IsFinite(chargeScale) || chargeScale <= 0)
            {
                chargeScale = 1e-6;
            }

            residual[row] = chargeSum / chargeScale;
            if (computeJacobian)
            {
                int rowOffset = row * dimension;
                for (int column = 0; column < activeSpeciesCount; column++)
                {
                    double charge = workspace.ChargeActive[column];
                    if (charge != 0)
                    {
                        jacobian[rowOffset + column] = charge * workspace.ConcentrationActive[column] / chargeScale;
                    }
                }
            }

            row++;

            // 方程 4: 体积闭合条件, 水体积与可选的溶质加和体积之和等于总体积.
            double waterTerm = state.WaterMoles * waterMolarVolume / volume;
            double soluteVolumeTerm = 0;
            if (additiveVolume)
            {
                for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
                {
                    soluteVolumeTerm += workspace.MolarVolumeActive[speciesIndex] * workspace.ConcentrationActive[speciesIndex];
                }
            }

            residual[row] = 1.0 - waterTerm - soluteVolumeTerm;
            if (computeJacobian)
            {
                int rowOffset = row * dimension;
                if (additiveVolume)
                {
                    for (int column = 0; column < activeSpeciesCount; column++)
                    {
                        jacobian[rowOffset + column] = -workspace.MolarVolumeActive[column] * workspace.ConcentrationActive[column];
                    }
                }

                jacobian[rowOffset + activeSpeciesCount] = waterTerm;
            }

            row++;

            // 方程 5: 活跃固相溶解平衡的质量作用定律残差与雅可比.
            for (int variable = 0; variable < activeSolidCount; variable++)
            {
                int localSolid = workspace.SolidVariableLocalIndices[variable];
                int offset = localSolid * activeSpeciesCount;
                double sum = 0;
                double sumDerivative = 0;
                for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
                {
                    double coefficient = subsystem.SolidStoichiometry[offset + speciesIndex];
                    if (coefficient != 0)
                    {
                        sum += coefficient * (z[speciesIndex] + workspace.LnGammaActive[speciesIndex]);
                        sumDerivative += coefficient * workspace.DLnGammaActive[speciesIndex];
                    }
                }

                residual[row] = sum - subsystem.SolidNaturalLogK[localSolid];
                if (computeJacobian)
                {
                    int rowOffset = row * dimension;
                    for (int column = 0; column < activeSpeciesCount; column++)
                    {
                        double coefficient = subsystem.SolidStoichiometry[offset + column];
                        double derivative = coefficient +
                            sumDerivative * 0.5 * workspace.ChargeSquaredActive[column] * workspace.ConcentrationActive[column];
                        jacobian[rowOffset + column] = derivative;
                    }
                }

                row++;
            }

            // 汇总残差最大绝对值与 L2 范数, 任意非有限值都直接标记计算失败.
            double maxValue = 0;
            double sumSquares = 0;
            for (int index = 0; index < dimension; index++)
            {
                double value = residual[index];
                if (!double.IsFinite(value))
                {
                    isFinite = false;
                    maxAbs = double.PositiveInfinity;
                    l2Norm = double.PositiveInfinity;
                    return;
                }

                double magnitude = Math.Abs(value);
                if (magnitude > maxValue)
                {
                    maxValue = magnitude;
                }

                sumSquares += value * value;
            }

            isFinite = true;
            maxAbs = maxValue;
            l2Norm = Math.Sqrt(sumSquares);
        }

        /// <summary>
        ///     使用列主元高斯消元 (LU 分解) 求解线性方程组 J * Delta = -Residual.
        /// </summary>
        /// <param name="workspace">
        ///     求解工作区, 雅可比、LU 矩阵、主元索引与解向量均复用其中数组.
        /// </param>
        /// <param name="dimension">
        ///     方程组维数.
        /// </param>
        /// <returns>
        ///     矩阵非奇异并成功求解时返回 true.
        /// </returns>
        private static bool SolveLinearSystem(SolverWorkspace workspace, int dimension)
        {
            double[] source = workspace.Jacobian;
            double[] lu = workspace.LuMatrix;
            int[] pivots = workspace.PivotIndices;
            double[] solution = workspace.Delta;
            // 原地 LU 分解: 逐列选取绝对值最大的主元行并交换, 再消去下方行.
            Array.Copy(source, lu, dimension * dimension);
            for (int column = 0; column < dimension; column++)
            {
                int pivotRow = column;
                double bestMagnitude = Math.Abs(lu[column * dimension + column]);
                for (int row = column + 1; row < dimension; row++)
                {
                    double magnitude = Math.Abs(lu[row * dimension + column]);
                    if (magnitude > bestMagnitude)
                    {
                        bestMagnitude = magnitude;
                        pivotRow = row;
                    }
                }

                if (bestMagnitude < 1e-300 || !double.IsFinite(bestMagnitude))
                {
                    return false;
                }

                pivots[column] = pivotRow;
                if (pivotRow != column)
                {
                    int rowOffsetA = column * dimension;
                    int rowOffsetB = pivotRow * dimension;
                    for (int index = 0; index < dimension; index++)
                    {
                        double temporary = lu[rowOffsetA + index];
                        lu[rowOffsetA + index] = lu[rowOffsetB + index];
                        lu[rowOffsetB + index] = temporary;
                    }
                }

                double diagonal = lu[column * dimension + column];
                int pivotOffset = column * dimension;
                for (int row = column + 1; row < dimension; row++)
                {
                    int rowOffset = row * dimension;
                    double factor = lu[rowOffset + column] / diagonal;
                    lu[rowOffset + column] = factor;
                    if (factor == 0)
                    {
                        continue;
                    }

                    for (int index = column + 1; index < dimension; index++)
                    {
                        lu[rowOffset + index] -= factor * lu[pivotOffset + index];
                    }
                }
            }

            // 右端项取残差负值, 按主元交换顺序执行前代与回代求解.
            for (int index = 0; index < dimension; index++)
            {
                solution[index] = -workspace.Residual[index];
            }

            for (int column = 0; column < dimension; column++)
            {
                int pivotRow = pivots[column];
                if (pivotRow != column)
                {
                    double temporary = solution[column];
                    solution[column] = solution[pivotRow];
                    solution[pivotRow] = temporary;
                }
            }

            for (int row = 0; row < dimension; row++)
            {
                double sum = solution[row];
                int rowOffset = row * dimension;
                for (int column = 0; column < row; column++)
                {
                    sum -= lu[rowOffset + column] * solution[column];
                }

                solution[row] = sum;
            }

            for (int row = dimension - 1; row >= 0; row--)
            {
                double sum = solution[row];
                int rowOffset = row * dimension;
                for (int column = row + 1; column < dimension; column++)
                {
                    sum -= lu[rowOffset + column] * solution[column];
                }

                double diagonal = lu[rowOffset + row];
                if (Math.Abs(diagonal) < 1e-300)
                {
                    return false;
                }

                solution[row] = sum / diagonal;
            }

            return true;
        }

        /// <summary>
        ///     将收敛解回填到按化学目录索引排列的输出数组, 并更新暖启动缓存与结果摘要.
        /// </summary>
        /// <param name="state">
        ///     溶液状态.
        /// </param>
        /// <param name="settings">
        ///     平衡设置.
        /// </param>
        /// <param name="workspace">
        ///     求解工作区.
        /// </param>
        /// <param name="subsystem">
        ///     已编译子系统.
        /// </param>
        /// <param name="activityModel">
        ///     活度模型.
        /// </param>
        /// <param name="waterMolarVolume">
        ///     水的摩尔体积, 单位 L/mol.
        /// </param>
        /// <param name="additiveVolume">
        ///     是否使用溶质加和体积模型.
        /// </param>
        /// <param name="activeSolidCount">
        ///     当前活跃固相数量.
        /// </param>
        /// <param name="mask">
        ///     活跃组分位掩码.
        /// </param>
        /// <param name="maxResidual">
        ///     最终残差最大绝对值.
        /// </param>
        /// <param name="totalIterations">
        ///     累计牛顿迭代次数.
        /// </param>
        private void FillOutputs
        (
            SolutionState state,
            EquilibriumSettings settings,
            SolverWorkspace workspace,
            CompiledSubsystem subsystem,
            IActivityModel activityModel,
            double waterMolarVolume,
            bool additiveVolume,
            int activeSolidCount,
            ulong mask,
            double maxResidual,
            int totalIterations
        )
        {
            _ = waterMolarVolume;
            _ = additiveVolume;
            // 由未知量还原体积与浓度, 并重新计算离子强度.
            int activeSpeciesCount = subsystem.ActiveSpeciesCount;
            double volume = Math.Exp(workspace.Z[activeSpeciesCount]);
            double ionicStrength = 0;
            for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
            {
                double concentration = Math.Exp(workspace.Z[speciesIndex]);
                workspace.ConcentrationActive[speciesIndex] = concentration;
                ionicStrength += 0.5 * workspace.ChargeSquaredActive[speciesIndex] * concentration;
            }

            // 清空物理物种输出数组, 仅活跃物种与溶剂会被填充.
            int speciesCount = catalog.SpeciesCount;
            Array.Clear(workspace.OutputConcentrations, 0, speciesCount);
            Array.Clear(workspace.OutputActivities, 0, speciesCount);
            Array.Clear(workspace.OutputAmounts, 0, speciesCount);

            for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
            {
                int physicalSpecies = subsystem.ActiveSpeciesIndices[speciesIndex];
                double concentration = workspace.ConcentrationActive[speciesIndex];
                double lnGamma = activityModel.GetLnGamma(workspace.SpeciesCharge[physicalSpecies], ionicStrength);
                double activity = Math.Exp(lnGamma) * concentration;
                workspace.OutputConcentrations[physicalSpecies] = concentration;
                workspace.OutputActivities[physicalSpecies] = activity;
                workspace.OutputAmounts[physicalSpecies] = concentration * volume;
            }

            // 溶剂活度固定为 1, 浓度为水量除以体积.
            int solventSpecies = catalog.SolventSpeciesId;
            workspace.OutputConcentrations[solventSpecies] = state.WaterMoles / volume;
            workspace.OutputActivities[solventSpecies] = 1.0;
            workspace.OutputAmounts[solventSpecies] = state.WaterMoles;

            // 所有活跃固相活度固定为 1, 未析出的候选固相保持零输出.
            int solidCount = subsystem.ActiveSolidCount;
            for (int solid = 0; solid < solidCount; solid++)
            {
                int physicalSolid = subsystem.ActiveSolidSpeciesIndices[solid];
                workspace.OutputActivities[physicalSolid] = 1.0;
            }

            // 写入活跃固相的物质的量、浓度与活度, 负值或非有限值按 0 处理.
            for (int variable = 0; variable < activeSolidCount; variable++)
            {
                int localSolid = workspace.SolidVariableLocalIndices[variable];
                int physicalSolid = subsystem.ActiveSolidSpeciesIndices[localSolid];
                double amount = workspace.SolidAmountsCandidate[localSolid];
                if (!double.IsFinite(amount) || amount < 0)
                {
                    amount = 0;
                }

                workspace.SolidAmountsCandidate[localSolid] = amount;
                workspace.OutputConcentrations[physicalSolid] = amount / volume;
                workspace.OutputActivities[physicalSolid] = 1.0;
                workspace.OutputAmounts[physicalSolid] = amount;
            }

            // 更新暖启动缓存: 记录活跃物种浓度、活跃固相量与体积.
            Array.Clear(workspace.LastAqueousConcentrations, 0, speciesCount);
            Array.Clear(workspace.LastSolidAmounts, 0, speciesCount);
            for (int speciesIndex = 0; speciesIndex < activeSpeciesCount; speciesIndex++)
            {
                int physicalSpecies = subsystem.ActiveSpeciesIndices[speciesIndex];
                workspace.LastAqueousConcentrations[physicalSpecies] = workspace.OutputConcentrations[physicalSpecies];
            }

            for (int variable = 0; variable < activeSolidCount; variable++)
            {
                int localSolid = workspace.SolidVariableLocalIndices[variable];
                int physicalSolid = subsystem.ActiveSolidSpeciesIndices[localSolid];
                workspace.LastSolidAmounts[physicalSolid] = workspace.SolidAmountsCandidate[localSolid];
            }

            workspace.LastVolume = volume;
            workspace.LastMask = mask;
            workspace.HasLastSolution = true;

            // 由质子与氢氧根活度计算 pH 与 pOH, 缺失时保持默认中性值.
            double ph = 7.0;
            double poh = 7.0;
            int protonSpecies = catalog.ProtonSpeciesId;
            if (protonSpecies >= 0)
            {
                double activity = workspace.OutputActivities[protonSpecies];
                if (activity > 0 && double.IsFinite(activity))
                {
                    ph = -Math.Log10(activity);
                }
            }

            int hydroxideSpecies = catalog.HydroxideSpeciesId;
            if (hydroxideSpecies >= 0)
            {
                double activity = workspace.OutputActivities[hydroxideSpecies];
                if (activity > 0 && double.IsFinite(activity))
                {
                    poh = -Math.Log10(activity);
                }
            }

            workspace.ResultVolumeLiters = volume;
            workspace.ResultWaterMoles = state.WaterMoles;
            workspace.ResultIonicStrength = ionicStrength;
            workspace.ResultPH = ph;
            workspace.ResultPOH = poh;
            workspace.ResultIterationCount = totalIterations;
            workspace.ResultMaxResidual = maxResidual;
            workspace.ResultIsConverged = true;
            workspace.ResultFailureReason = null;
            _ = settings;
        }
    }
}
