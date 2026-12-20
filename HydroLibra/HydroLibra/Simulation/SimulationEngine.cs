using System;
using System.Threading;
using HydroLibra.Chemistry;
using HydroLibra.Chemistry.Volume;
using HydroLibra.Equilibrium;
using HydroLibra.Operations;

namespace HydroLibra.Simulation
{
    /// <summary>
    ///     时间线模拟引擎, 非线程安全.
    /// </summary>
    public sealed class SimulationEngine
    {
        // 模拟与独立时刻求值使用各自的求解器与工作区, 避免互相覆盖暖启动状态.
        /// <summary>
        ///     化学目录.
        /// </summary>
        private readonly ChemicalCatalog catalog;
        /// <summary>
        ///     时间线模拟使用的平衡求解器.
        /// </summary>
        private readonly EquilibriumSolver simulationSolver;
        /// <summary>
        ///     时间线模拟独占的可复用求解工作区.
        /// </summary>
        private readonly SolverWorkspace simulationWorkspace;
        /// <summary>
        ///     独立时刻精确求值使用的平衡求解器.
        /// </summary>
        private readonly EquilibriumSolver evaluationSolver;

        /// <summary>
        ///     构造模拟引擎.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        public SimulationEngine(ChemicalCatalog catalog)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            this.catalog = catalog;
            simulationSolver = new EquilibriumSolver(catalog);
            simulationWorkspace = simulationSolver.CreateWorkspace();
            evaluationSolver = new EquilibriumSolver(catalog);
        }

        /// <summary>
        ///     获取指定时刻由时间线线性累加得到的溶液状态, 不求解.
        /// </summary>
        /// <param name="request">
        ///     模拟请求.
        /// </param>
        /// <param name="timeSeconds">
        ///     时刻, 单位 s.
        /// </param>
        /// <returns>
        ///     该时刻状态.
        /// </returns>
        public SolutionState GetStateAt(SimulationRequest request, double timeSeconds)
        {
            SimulationRateTable table = ValidateAndCompile(request, out _, out SolutionState baseState);
            ValidateTime(request, timeSeconds);
            double[] totals = new double[catalog.ComponentCount];
            ComputeStateAt(table, baseState, timeSeconds, totals, out double water);
            return new SolutionState(totals, water);
        }

        /// <summary>
        ///     在指定时刻精确求解平衡, 供图表悬浮或固定读数使用.
        /// </summary>
        /// <param name="request">
        ///     模拟请求.
        /// </param>
        /// <param name="timeSeconds">
        ///     时刻, 单位 s.
        /// </param>
        /// <param name="cancellationToken">
        ///     取消令牌.
        /// </param>
        /// <returns>
        ///     该时刻精确平衡快照; 未收敛时返回 null.
        /// </returns>
        public EquilibriumSnapshot? EvaluateAt
        (
            SimulationRequest request,
            double timeSeconds,
            CancellationToken cancellationToken = default
        )
        {
            SimulationRateTable table = ValidateAndCompile(request, out EquilibriumSettings settings, out SolutionState baseState);
            ValidateTime(request, timeSeconds);
            cancellationToken.ThrowIfCancellationRequested();
            // 先由时间线线性累加得到该时刻状态, 再用独立求解器精确求解平衡.
            double[] totals = new double[catalog.ComponentCount];
            ComputeStateAt(table, baseState, timeSeconds, totals, out double water);
            SolutionState state = new SolutionState(totals, water);
            EquilibriumSolveResult result = evaluationSolver.Solve(state, settings, cancellationToken);
            return result.IsConverged ? result.Snapshot : null;
        }

        /// <summary>
        ///     执行自适应采样模拟.
        /// </summary>
        /// <param name="request">
        ///     模拟请求.
        /// </param>
        /// <param name="cancellationToken">
        ///     取消令牌.
        /// </param>
        /// <returns>
        ///     模拟结果.
        /// </returns>
        public SimulationResult Simulate(SimulationRequest request, CancellationToken cancellationToken = default)
        {
            SimulationRateTable table = ValidateAndCompile(request, out EquilibriumSettings settings, out SolutionState baseState);
            cancellationToken.ThrowIfCancellationRequested();

            // 预分配固定容量的采样缓冲, 避免加密过程中频繁扩容.
            int speciesCount = catalog.SpeciesCount;
            int componentCount = catalog.ComponentCount;
            int maxSamples = request.MaxSamples;
            int capacityConcentrations = maxSamples * speciesCount;
            double[] times = new double[maxSamples];
            double[] ph = new double[maxSamples];
            double[] poh = new double[maxSamples];
            double[] ionicStrengths = new double[maxSamples];
            double[] volumes = new double[maxSamples];
            double[] concentrations = new double[capacityConcentrations];

            double[] totalsBuffer = new double[componentCount];
            SolutionState transientState = new SolutionState(componentCount);
            double[] speciesMax = new double[speciesCount];
            double[] intervalErrors = new double[maxSamples];
            bool[] chosen = new bool[maxSamples];
            int[] selected = new int[maxSamples];

            // 确定初始采样点数, 并确保满足最大采样间隔约束.
            double tolerance = request.RelativeTolerance;
            double duration = request.DurationSeconds;
            double maxStep = request.MaxSampleStepSeconds;
            double allowedStep = maxStep > 0 ? maxStep * (1.0 + 1e-9) : 0;
            int initialCount = Math.Max(3, request.InitialSampleCount);
            if (initialCount > maxSamples)
            {
                initialCount = maxSamples;
            }

            if (maxStep > 0)
            {
                double requiredIntervals = Math.Ceiling(duration / maxStep - 1e-9);
                if (requiredIntervals > initialCount - 1)
                {
                    int requiredPoints = requiredIntervals >= maxSamples - 1 ? maxSamples : (int)requiredIntervals + 1;
                    if (requiredPoints > initialCount)
                    {
                        initialCount = requiredPoints;
                    }
                }
            }

            // 先均匀采样并顺序求解, 暖启动会传递到下一个采样点.
            int sampleCount = 0;
            bool completed = true;
            for (int index = 0; index < initialCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                double time = duration * index / (initialCount - 1);
                if (index == initialCount - 1)
                {
                    time = duration;
                }

                ComputeStateAt(table, baseState, time, totalsBuffer, out double water);
                transientState.UpdateTransient(totalsBuffer, water);
                EquilibriumSolveResult solveResult = simulationSolver.SolveInPlace(transientState, settings, simulationWorkspace, cancellationToken);
                if (!solveResult.IsConverged)
                {
                    completed = false;
                    break;
                }

                WriteSample(sampleCount, time, speciesCount, times, ph, poh, ionicStrengths, volumes, concentrations, simulationWorkspace);
                sampleCount++;
            }

            if (!completed || sampleCount < 2)
            {
                return new SimulationResult
                (
                    times,
                    ph,
                    poh,
                    ionicStrengths,
                    volumes,
                    concentrations,
                    sampleCount,
                    speciesCount,
                    sampleCount >= maxSamples,
                    false
                );
            }

            // 自适应加密循环: 以相邻采样中点与线性插值的偏差作为误差度量.
            while (completed && sampleCount < maxSamples)
            {
                cancellationToken.ThrowIfCancellationRequested();
                // 统计当前所有采样点中各物种的最大浓度, 用作相对误差下限.
                Array.Clear(speciesMax, 0, speciesCount);
                for (int sample = 0; sample < sampleCount; sample++)
                {
                    int rowStart = sample * speciesCount;
                    for (int species = 0; species < speciesCount; species++)
                    {
                        double value = concentrations[rowStart + species];
                        if (value > speciesMax[species])
                        {
                            speciesMax[species] = value;
                        }
                    }
                }

                int intervalCount = sampleCount - 1;
                int remaining = maxSamples - sampleCount;
                if (intervalCount <= 0)
                {
                    break;
                }

                // 剩余容量足以覆盖全部区间时逐个检查并立即插入中点.
                if (intervalCount <= remaining)
                {
                    bool anyInserted = false;
                    int index = 0;
                    while (index < sampleCount - 1)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        double left = times[index];
                        double right = times[index + 1];
                        double middle = 0.5 * (left + right);
                        if (!(middle > left && middle < right))
                        {
                            index++;
                            continue;
                        }

                        ComputeStateAt(table, baseState, middle, totalsBuffer, out double water);
                        transientState.UpdateTransient(totalsBuffer, water);
                        EquilibriumSolveResult solveResult = simulationSolver.SolveInPlace(transientState, settings, simulationWorkspace, cancellationToken);
                        if (!solveResult.IsConverged)
                        {
                            completed = false;
                            break;
                        }

                        double error = ComputeErrorScore(simulationWorkspace, concentrations, index, index + 1, speciesCount, speciesMax);
                        bool needsRefine = error > tolerance || (maxStep > 0 && right - left > allowedStep);
                        if (needsRefine)
                        {
                            InsertSample
                            (
                                index + 1,
                                middle,
                                speciesCount,
                                times,
                                ph,
                                poh,
                                ionicStrengths,
                                volumes,
                                concentrations,
                                ref sampleCount,
                                simulationWorkspace
                            );
                            anyInserted = true;
                            index += 2;
                        }
                        else
                        {
                            index++;
                        }
                    }

                    if (!completed)
                    {
                        break;
                    }

                    if (!anyInserted)
                    {
                        break;
                    }
                }
                else
                {
                    // 容量不足时先计算所有区间误差, 再优先选择超长或误差最大的区间.
                    for (int index = 0; index < intervalCount; index++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        double left = times[index];
                        double right = times[index + 1];
                        double middle = 0.5 * (left + right);
                        if (!(middle > left && middle < right))
                        {
                            intervalErrors[index] = 0;
                            continue;
                        }

                        ComputeStateAt(table, baseState, middle, totalsBuffer, out double water);
                        transientState.UpdateTransient(totalsBuffer, water);
                        EquilibriumSolveResult solveResult = simulationSolver.SolveInPlace(transientState, settings, simulationWorkspace, cancellationToken);
                        if (!solveResult.IsConverged)
                        {
                            completed = false;
                            break;
                        }

                        intervalErrors[index] = ComputeErrorScore(simulationWorkspace, concentrations, index, index + 1, speciesCount, speciesMax);
                    }

                    if (!completed)
                    {
                        break;
                    }

                    // 按超长优先、同类按误差降序挑选待插入区间.
                    Array.Clear(chosen, 0, intervalCount);
                    int selectedCount = 0;
                    for (int pick = 0; pick < remaining; pick++)
                    {
                        int bestIndex = -1;
                        double bestError = 0;
                        bool bestTooLong = false;
                        for (int index = 0; index < intervalCount; index++)
                        {
                            if (chosen[index])
                            {
                                continue;
                            }

                            double error = intervalErrors[index];
                            bool tooLong = maxStep > 0 && times[index + 1] - times[index] > allowedStep;
                            if (!tooLong && error <= tolerance)
                            {
                                continue;
                            }

                            bool better = bestIndex < 0 ||
                                          (tooLong && !bestTooLong) ||
                                          (tooLong == bestTooLong && error > bestError);
                            if (better)
                            {
                                bestError = error;
                                bestIndex = index;
                                bestTooLong = tooLong;
                            }
                        }

                        if (bestIndex < 0)
                        {
                            break;
                        }

                        chosen[bestIndex] = true;
                        selected[selectedCount++] = bestIndex;
                    }

                    if (selectedCount == 0)
                    {
                        break;
                    }

                    // 选中区间按索引降序排列, 从后向前插入可避免前面区间索引偏移.
                    for (int i = 0; i < selectedCount - 1; i++)
                    {
                        int maxPosition = i;
                        for (int j = i + 1; j < selectedCount; j++)
                        {
                            if (selected[j] > selected[maxPosition])
                            {
                                maxPosition = j;
                            }
                        }

                        if (maxPosition != i)
                        {
                            int temporary = selected[i];
                            selected[i] = selected[maxPosition];
                            selected[maxPosition] = temporary;
                        }
                    }

                    // 重新求解选中区间中点并插入新采样点.
                    for (int k = 0; k < selectedCount; k++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        int index = selected[k];
                        double left = times[index];
                        double right = times[index + 1];
                        double middle = 0.5 * (left + right);
                        ComputeStateAt(table, baseState, middle, totalsBuffer, out double water);
                        transientState.UpdateTransient(totalsBuffer, water);
                        EquilibriumSolveResult solveResult = simulationSolver.SolveInPlace(transientState, settings, simulationWorkspace, cancellationToken);
                        if (!solveResult.IsConverged)
                        {
                            completed = false;
                            break;
                        }

                        InsertSample
                        (
                            index + 1,
                            middle,
                            speciesCount,
                            times,
                            ph,
                            poh,
                            ionicStrengths,
                            volumes,
                            concentrations,
                            ref sampleCount,
                            simulationWorkspace
                        );
                    }

                    if (!completed)
                    {
                        break;
                    }
                }
            }

            bool reachedMaxSamples = sampleCount >= maxSamples;
            return new SimulationResult
            (
                times,
                ph,
                poh,
                ionicStrengths,
                volumes,
                concentrations,
                sampleCount,
                speciesCount,
                reachedMaxSamples,
                completed
            );
        }

        /// <summary>
        ///     计算单个采样区间的相对误差分数, 取所有物种误差的最大值.
        /// </summary>
        /// <param name="workspace">
        ///     已写入中点求解结果的工作区.
        /// </param>
        /// <param name="concentrations">
        ///     现有采样浓度矩阵, 按采样点行优先存储.
        /// </param>
        /// <param name="leftIndex">
        ///     左端点采样索引.
        /// </param>
        /// <param name="rightIndex">
        ///     右端点采样索引.
        /// </param>
        /// <param name="speciesCount">
        ///     物种数量.
        /// </param>
        /// <param name="speciesMax">
        ///     各物种当前最大浓度.
        /// </param>
        /// <returns>
        ///     区间相对误差分数.
        /// </returns>
        private double ComputeErrorScore
        (
            SolverWorkspace workspace,
            double[] concentrations,
            int leftIndex,
            int rightIndex,
            int speciesCount,
            double[] speciesMax
        )
        {
            // 以中点与两端点线性插值之差的相对值衡量偏差, 分母设置物种峰值与绝对下限保护.
            ReadOnlySpan<double> middleConcentrations = workspace.Concentrations.Span;
            int leftOffset = leftIndex * speciesCount;
            int rightOffset = rightIndex * speciesCount;
            double maxError = 0;
            for (int species = 0; species < speciesCount; species++)
            {
                double middle = middleConcentrations[species];
                double left = concentrations[leftOffset + species];
                double right = concentrations[rightOffset + species];
                double denominator = Math.Max(Math.Abs(middle), Math.Max(speciesMax[species] * 1e-6, 1e-12));
                double error = Math.Abs(middle - 0.5 * (left + right)) / denominator;
                if (error > maxError)
                {
                    maxError = error;
                }
            }

            return maxError;
        }

        /// <summary>
        ///     将工作区当前求解结果写入指定采样位置.
        /// </summary>
        /// <param name="position">
        ///     采样位置索引.
        /// </param>
        /// <param name="time">
        ///     采样时刻, 单位 s.
        /// </param>
        /// <param name="speciesCount">
        ///     物种数量.
        /// </param>
        /// <param name="times">
        ///     时间采样缓冲.
        /// </param>
        /// <param name="ph">
        ///     pH 采样缓冲.
        /// </param>
        /// <param name="poh">
        ///     pOH 采样缓冲.
        /// </param>
        /// <param name="ionicStrengths">
        ///     离子强度采样缓冲.
        /// </param>
        /// <param name="volumes">
        ///     体积采样缓冲.
        /// </param>
        /// <param name="concentrations">
        ///     浓度采样矩阵, 按采样点行优先存储.
        /// </param>
        /// <param name="workspace">
        ///     包含最新求解结果的工作区.
        /// </param>
        private static void WriteSample
        (
            int position,
            double time,
            int speciesCount,
            double[] times,
            double[] ph,
            double[] poh,
            double[] ionicStrengths,
            double[] volumes,
            double[] concentrations,
            SolverWorkspace workspace
        )
        {
            times[position] = time;
            ph[position] = workspace.PH;
            poh[position] = workspace.POH;
            ionicStrengths[position] = workspace.IonicStrength;
            volumes[position] = workspace.VolumeLiters;
            int rowStart = position * speciesCount;
            ReadOnlySpan<double> source = workspace.Concentrations.Span;
            for (int species = 0; species < speciesCount; species++)
            {
                concentrations[rowStart + species] = source[species];
            }
        }

        /// <summary>
        ///     在指定位置插入一个采样点, 并将后续采样记录后移.
        /// </summary>
        /// <param name="position">
        ///     插入位置索引.
        /// </param>
        /// <param name="time">
        ///     插入时刻, 单位 s.
        /// </param>
        /// <param name="speciesCount">
        ///     物种数量.
        /// </param>
        /// <param name="times">
        ///     时间采样缓冲.
        /// </param>
        /// <param name="ph">
        ///     pH 采样缓冲.
        /// </param>
        /// <param name="poh">
        ///     pOH 采样缓冲.
        /// </param>
        /// <param name="ionicStrengths">
        ///     离子强度采样缓冲.
        /// </param>
        /// <param name="volumes">
        ///     体积采样缓冲.
        /// </param>
        /// <param name="concentrations">
        ///     浓度采样矩阵, 按采样点行优先存储.
        /// </param>
        /// <param name="sampleCount">
        ///     当前采样点数量, 插入后递增.
        /// </param>
        /// <param name="workspace">
        ///     包含插入点求解结果的工作区.
        /// </param>
        private static void InsertSample
        (
            int position,
            double time,
            int speciesCount,
            double[] times,
            double[] ph,
            double[] poh,
            double[] ionicStrengths,
            double[] volumes,
            double[] concentrations,
            ref int sampleCount,
            SolverWorkspace workspace
        )
        {
            // 将插入位置及之后的采样记录整体后移一位.
            for (int sample = sampleCount; sample > position; sample--)
            {
                times[sample] = times[sample - 1];
                ph[sample] = ph[sample - 1];
                poh[sample] = poh[sample - 1];
                ionicStrengths[sample] = ionicStrengths[sample - 1];
                volumes[sample] = volumes[sample - 1];
                Array.Copy(concentrations, (sample - 1) * speciesCount, concentrations, sample * speciesCount, speciesCount);
            }

            times[position] = time;
            ph[position] = workspace.PH;
            poh[position] = workspace.POH;
            ionicStrengths[position] = workspace.IonicStrength;
            volumes[position] = workspace.VolumeLiters;
            int rowStart = position * speciesCount;
            ReadOnlySpan<double> source = workspace.Concentrations.Span;
            for (int species = 0; species < speciesCount; species++)
            {
                concentrations[rowStart + species] = source[species];
            }

            sampleCount++;
        }

        /// <summary>
        ///     按时间线线性累加计算指定时刻的组分总量与水量, 不执行平衡求解.
        /// </summary>
        /// <param name="table">
        ///     编译后的时间线速率表.
        /// </param>
        /// <param name="baseState">
        ///     基准溶液状态.
        /// </param>
        /// <param name="time">
        ///     目标时刻, 单位 s.
        /// </param>
        /// <param name="totalsBuffer">
        ///     输出各组分总物质的量, 单位 mol.
        /// </param>
        /// <param name="water">
        ///     输出水的物质的量, 单位 mol.
        /// </param>
        private void ComputeStateAt
        (
            SimulationRateTable table,
            SolutionState baseState,
            double time,
            double[] totalsBuffer,
            out double water
        )
        {
            // 复制基准状态后, 按时间线各片段线性累加组分总量与水量.
            ReadOnlySpan<double> baseTotals = baseState.ComponentTotalsMoles.Span;
            baseTotals.CopyTo(totalsBuffer);
            water = baseState.WaterMoles;
            int componentCount = catalog.ComponentCount;
            for (int segment = 0; segment < table.SegmentCount; segment++)
            {
                double start = table.StartSeconds[segment];
                double end = table.EndSeconds[segment];
                if (time <= start)
                {
                    break;
                }

                // 仅累计片段内已覆盖的时间长度, 超过片段终点时按整段计.
                double covered = (time < end ? time : end) - start;
                if (covered > 0)
                {
                    int offset = segment * componentCount;
                    for (int component = 0; component < componentCount; component++)
                    {
                        totalsBuffer[component] += table.ComponentRates[offset + component] * covered;
                    }

                    water += table.WaterRates[segment] * covered;
                }

                if (time <= end)
                {
                    break;
                }
            }
        }

        /// <summary>
        ///     校验模拟请求的完整性并将时间线编译为线性速率表.
        /// </summary>
        /// <param name="request">
        ///     模拟请求.
        /// </param>
        /// <param name="settings">
        ///     输出解析后的平衡设置.
        /// </param>
        /// <param name="baseState">
        ///     输出基准溶液状态.
        /// </param>
        /// <returns>
        ///     编译后的时间线速率表.
        /// </returns>
        private SimulationRateTable ValidateAndCompile
        (
            SimulationRequest request,
            out EquilibriumSettings settings,
            out SolutionState baseState
        )
        {
            ArgumentNullException.ThrowIfNull(request);
            baseState = request.BaseState ?? throw new ArgumentNullException(nameof(request), "模拟请求缺少基准状态.");
            if (baseState.ComponentTotalsMoles.Length != catalog.ComponentCount)
            {
                throw new ArgumentException("模拟基准状态的组分总数与化学目录不一致.", nameof(request));
            }

            settings = request.Settings ?? EquilibriumSettings.Default;
            settings.Validate();
            if (!double.IsFinite(request.DurationSeconds) || request.DurationSeconds <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(request), "模拟时长必须为有限正数.");
            }

            if (request.MaxSamples < 3)
            {
                throw new ArgumentOutOfRangeException(nameof(request), "采样点上限不能小于 3.");
            }

            if (!double.IsFinite(request.RelativeTolerance) || request.RelativeTolerance <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(request), "相对误差阈值必须为有限正数.");
            }

            if (request.InitialSampleCount < 2)
            {
                throw new ArgumentOutOfRangeException(nameof(request), "初始采样点数不能小于 2.");
            }

            if (!double.IsFinite(request.MaxSampleStepSeconds) || request.MaxSampleStepSeconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(request), "最大采样间隔必须为有限非负数.");
            }

            if (request.Timeline == null)
            {
                throw new ArgumentNullException(nameof(request), "模拟请求缺少时间线.");
            }

            return CompileTimeline(request.Timeline, settings);
        }

        /// <summary>
        ///     将模拟时间线编译为各片段的起止时刻、组分摩尔速率与水量速率.
        /// </summary>
        /// <param name="timeline">
        ///     模拟时间线.
        /// </param>
        /// <param name="settings">
        ///     平衡设置, 提供水的摩尔体积与体积模型.
        /// </param>
        /// <returns>
        ///     编译后的时间线速率表.
        /// </returns>
        private SimulationRateTable CompileTimeline(SimulationTimeline timeline, EquilibriumSettings settings)
        {
            int segmentCount = timeline.Segments.Count;
            int componentCount = catalog.ComponentCount;
            double[] startSeconds = new double[segmentCount];
            double[] endSeconds = new double[segmentCount];
            double[] waterRates = new double[segmentCount];
            double[] componentRates = new double[segmentCount * componentCount];
            double cursor = 0;
            double waterMolarVolume = settings.WaterMolarVolumeLitersPerMole;
            bool additive = settings.VolumeModel == VolumeModelKind.AdditiveVolume;
            // 顺序遍历时间线片段, 累计片段起止时刻并换算速率.
            for (int segmentIndex = 0; segmentIndex < segmentCount; segmentIndex++)
            {
                SimulationSegment segment = timeline.Segments[segmentIndex];
                if (!double.IsFinite(segment.DurationSeconds) || segment.DurationSeconds < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(timeline), "模拟片段时长必须为有限非负数.");
                }

                if (!double.IsFinite(segment.Rate) || segment.Rate < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(timeline), "模拟片段速率必须为有限非负数.");
                }

                startSeconds[segmentIndex] = cursor;
                endSeconds[segmentIndex] = cursor + segment.DurationSeconds;
                cursor = endSeconds[segmentIndex];
                if (segment.Rate == 0)
                {
                    continue;
                }

                if (segment.Mode != OperationMode.Amount && segment.Mode != OperationMode.Solution)
                {
                    throw new ArgumentException("模拟片段计量模式非法.", nameof(timeline));
                }

                NeutralSubstance? substance = segment.Substance;
                if (substance == null)
                {
                    throw new ArgumentException("非暂停片段必须指定滴加物质.", nameof(timeline));
                }

                if (substance.ComponentCounts.Length != componentCount)
                {
                    throw new ArgumentException("滴加物质的组分向量长度与化学目录不一致.", nameof(timeline));
                }

                // 物质的量模式: 组分速率按速率乘组分向量计算, 水速率仅在物质为水时非零.
                int offset = segmentIndex * componentCount;
                if (segment.Mode == OperationMode.Amount)
                {
                    ReadOnlySpan<double> counts = substance.ComponentCounts.Span;
                    for (int component = 0; component < componentCount; component++)
                    {
                        componentRates[offset + component] = segment.Rate * counts[component];
                    }

                    waterRates[segmentIndex] = substance.IsWater ? segment.Rate : 0;
                }
                else
                {
                    // 溶液模式: 溶质速率由浓度乘体积速率得到, 水速率按体积模型反推.
                    if (substance.IsWater)
                    {
                        throw new ArgumentException("水不支持溶液模式.", nameof(timeline));
                    }

                    if (!double.IsFinite(segment.Concentration) || segment.Concentration < 0)
                    {
                        throw new ArgumentOutOfRangeException(nameof(timeline), "溶液模式浓度必须为有限非负数.");
                    }

                    double soluteMolesPerSecond = segment.Concentration * segment.Rate;
                    if (!double.IsFinite(soluteMolesPerSecond))
                    {
                        throw new ArgumentOutOfRangeException(nameof(timeline), "溶质速率溢出.");
                    }

                    double waterRate;
                    if (additive)
                    {
                        double soluteVolumeRate = soluteMolesPerSecond * substance.SoluteMolarVolumeLitersPerMole;
                        if (!double.IsFinite(soluteVolumeRate) || soluteVolumeRate >= segment.Rate)
                        {
                            throw new ArgumentException("溶质体积必须小于滴加溶液体积.", nameof(timeline));
                        }

                        waterRate = (segment.Rate - soluteVolumeRate) / waterMolarVolume;
                    }
                    else
                    {
                        waterRate = segment.Rate / waterMolarVolume;
                    }

                    if (!double.IsFinite(waterRate) || waterRate < 0)
                    {
                        throw new ArgumentException("体积换算得到的水量速率无效.", nameof(timeline));
                    }

                    waterRates[segmentIndex] = waterRate;
                    ReadOnlySpan<double> counts = substance.ComponentCounts.Span;
                    for (int component = 0; component < componentCount; component++)
                    {
                        componentRates[offset + component] = soluteMolesPerSecond * counts[component];
                    }
                }
            }

            return new SimulationRateTable
            {
                SegmentCount = segmentCount,
                StartSeconds = startSeconds,
                EndSeconds = endSeconds,
                WaterRates = waterRates,
                ComponentRates = componentRates
            };
        }

        /// <summary>
        ///     校验目标时刻是否位于模拟时间范围之内.
        /// </summary>
        /// <param name="request">
        ///     模拟请求.
        /// </param>
        /// <param name="timeSeconds">
        ///     待校验时刻, 单位 s.
        /// </param>
        private static void ValidateTime(SimulationRequest request, double timeSeconds)
        {
            if (!double.IsFinite(timeSeconds) || timeSeconds < 0 || timeSeconds > request.DurationSeconds)
            {
                throw new ArgumentOutOfRangeException(nameof(timeSeconds), "时刻必须位于 [0, DurationSeconds] 内.");
            }
        }

        /// <summary>
        ///     编译后的时间线线性速率表.
        /// </summary>
        private sealed class SimulationRateTable
        {
            /// <summary>
            ///     时间段数量.
            /// </summary>
            internal int SegmentCount { get; init; }

            /// <summary>
            ///     各片段起始时刻, 单位 s.
            /// </summary>
            internal double[] StartSeconds { get; init; } = Array.Empty<double>();

            /// <summary>
            ///     各片段结束时刻, 单位 s.
            /// </summary>
            internal double[] EndSeconds { get; init; } = Array.Empty<double>();

            /// <summary>
            ///     各片段水量变化速率, 单位 mol/s.
            /// </summary>
            internal double[] WaterRates { get; init; } = Array.Empty<double>();

            /// <summary>
            ///     各片段的组分变化速率矩阵, 行优先, 维度为片段数与组分数之积.
            /// </summary>
            internal double[] ComponentRates { get; init; } = Array.Empty<double>();
        }
    }
}
