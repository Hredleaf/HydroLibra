using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using Avalonia.Threading;
using HydroLibra.Chemistry;
using HydroLibra.Equilibrium;
using HydroLibra.Operations;
using HydroLibra.Simulation;

namespace HydroLibra.Services
{
    /// <summary>
    ///     溶液求解更新载荷.
    /// </summary>
    public sealed class SolutionUpdate
    {
        /// <summary>
        ///     溶液标识.
        /// </summary>
        public Guid SolutionId { get; init; }

        /// <summary>
        ///     最新状态.
        /// </summary>
        public SolutionState State { get; init; } = SolutionState.CreatePureWater(55.5);

        /// <summary>
        ///     最新平衡快照; 未收敛时为 null.
        /// </summary>
        public EquilibriumSnapshot? Snapshot { get; init; }

        /// <summary>
        ///     状态修订号.
        /// </summary>
        public int StateRevision { get; init; }

        /// <summary>
        ///     是否收敛.
        /// </summary>
        public bool IsConverged { get; init; }

        /// <summary>
        ///     是否可撤销.
        /// </summary>
        public bool CanUndo { get; init; }

        /// <summary>
        ///     是否可重做.
        /// </summary>
        public bool CanRedo { get; init; }

        /// <summary>
        ///     未收敛原因.
        /// </summary>
        public string? FailureReason { get; init; }
    }

    /// <summary>
    ///     模拟完成事件参数.
    /// </summary>
    public sealed class SimulationCompletedEventArgs
    {
        /// <summary>
        ///     图像视图标识.
        /// </summary>
        public Guid ChartId { get; init; }

        /// <summary>
        ///     缓存键.
        /// </summary>
        public string CacheKey { get; init; } = string.Empty;

        /// <summary>
        ///     模拟结果.
        /// </summary>
        public SimulationResult? Result { get; init; }

        /// <summary>
        ///     错误信息.
        /// </summary>
        public string? Error { get; init; }
    }

    /// <summary>
    ///     精确求值完成事件参数.
    /// </summary>
    public sealed class EvaluationCompletedEventArgs
    {
        /// <summary>
        ///     图像视图标识.
        /// </summary>
        public Guid ChartId { get; init; }

        /// <summary>
        ///     请求序号.
        /// </summary>
        public long RequestId { get; init; }

        /// <summary>
        ///     精确平衡快照.
        /// </summary>
        public EquilibriumSnapshot? Snapshot { get; init; }
    }

    /// <summary>
    ///     后台计算服务: 单后台工作线程通过 Channel 拥有全部核心求解与模拟对象, 唯一触碰核心引擎.
    /// </summary>
    public sealed class SolutionComputeService : IDisposable
    {
        // 后台工作线程独占的目录、通道与调度状态.
        /// <summary>
        ///     化学目录.
        /// </summary>
        private readonly ChemicalCatalog catalog;
        /// <summary>
        ///     命令无界通道, 由 UI 线程写入、后台工作线程读取.
        /// </summary>
        private readonly Channel<ComputeCommand> channel;
        /// <summary>
        ///     唯一的后台计算线程.
        /// </summary>
        private readonly Thread workerThread;
        /// <summary>
        ///     服务关闭时用于取消全部后台计算的取消源.
        /// </summary>
        private readonly CancellationTokenSource shutdownTokenSource;
        /// <summary>
        ///     各溶液标识对应的运行时状态, 仅工作线程访问.
        /// </summary>
        private readonly Dictionary<Guid, SolutionRuntime> runtimes;
        /// <summary>
        ///     待重新求解的溶液标识集合, 仅工作线程访问.
        /// </summary>
        private readonly HashSet<Guid> dirtySolutions;
        /// <summary>
        ///     各图像视图最新的待处理模拟请求, 仅工作线程访问.
        /// </summary>
        private readonly Dictionary<Guid, PendingSimulation> pendingSimulations;
        /// <summary>
        ///     各图像视图最新的待处理精确求值请求, 仅工作线程访问.
        /// </summary>
        private readonly Dictionary<Guid, PendingEvaluation> pendingEvaluations;
        /// <summary>
        ///     模拟结果缓存.
        /// </summary>
        private readonly SimulationCache simulationCache;
        /// <summary>
        ///     模拟引擎, 仅工作线程访问.
        /// </summary>
        private readonly SimulationEngine simulationEngine;
        /// <summary>
        ///     各图像视图当前运行中模拟的取消源.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, CancellationTokenSource> activeSimulationTokens;
        /// <summary>
        ///     各图像视图当前运行中精确求值的取消源.
        /// </summary>
        private readonly ConcurrentDictionary<Guid, CancellationTokenSource> activeEvaluationTokens;
        /// <summary>
        ///     当前全局平衡设置, 仅工作线程写入.
        /// </summary>
        private EquilibriumSettings settings;
        /// <summary>
        ///     全局设置修订号, 支持跨线程读取.
        /// </summary>
        private int settingsRevision;
        /// <summary>
        ///     服务是否已释放.
        /// </summary>
        private volatile bool disposed;

        /// <summary>
        ///     溶液求解更新事件, 在 UI 线程触发.
        /// </summary>
        public event Action<SolutionUpdate>? SolutionUpdated;

        /// <summary>
        ///     操作执行完成事件, 在 UI 线程触发.
        /// </summary>
        public event Action<Guid, OperationOutcome>? OperationCompleted;

        /// <summary>
        ///     模拟完成事件, 在 UI 线程触发.
        /// </summary>
        public event Action<SimulationCompletedEventArgs>? SimulationCompleted;

        /// <summary>
        ///     精确求值完成事件, 在 UI 线程触发.
        /// </summary>
        public event Action<EvaluationCompletedEventArgs>? EvaluationCompleted;

        /// <summary>
        ///     全局设置修订号.
        /// </summary>
        public int SettingsRevision => Volatile.Read(ref settingsRevision);

        /// <summary>
        ///     构造后台计算服务并启动工作线程.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        public SolutionComputeService(ChemicalCatalog catalog)
        {
            // 初始化通道、工作线程独占状态与默认设置, 然后启动后台计算线程.
            this.catalog = catalog;
            channel = Channel.CreateUnbounded<ComputeCommand>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });
            shutdownTokenSource = new CancellationTokenSource();
            runtimes = new Dictionary<Guid, SolutionRuntime>();
            dirtySolutions = new HashSet<Guid>();
            pendingSimulations = new Dictionary<Guid, PendingSimulation>();
            pendingEvaluations = new Dictionary<Guid, PendingEvaluation>();
            simulationCache = new SimulationCache(8);
            simulationEngine = new SimulationEngine(catalog);
            activeSimulationTokens = new ConcurrentDictionary<Guid, CancellationTokenSource>();
            activeEvaluationTokens = new ConcurrentDictionary<Guid, CancellationTokenSource>();
            settings = EquilibriumSettings.Default;
            workerThread = new Thread(WorkerLoop)
            {
                IsBackground = true,
                Name = "HydroLibra-Compute"
            };
            workerThread.Start();
        }

        /// <summary>
        ///     创建溶液.
        /// </summary>
        /// <param name="solutionId">
        ///     溶液标识.
        /// </param>
        /// <param name="volumeLiters">
        ///     初始纯水体积.
        /// </param>
        public void CreateSolution(Guid solutionId, double volumeLiters)
        {
            Enqueue(new CreateSolutionCmd(solutionId, volumeLiters));
        }

        /// <summary>
        ///     复制溶液当前状态.
        /// </summary>
        /// <param name="sourceSolutionId">
        ///     源溶液标识.
        /// </param>
        /// <param name="newSolutionId">
        ///     新溶液标识.
        /// </param>
        public void DuplicateSolution(Guid sourceSolutionId, Guid newSolutionId)
        {
            Enqueue(new DuplicateSolutionCmd(sourceSolutionId, newSolutionId));
        }

        /// <summary>
        ///     应用一次操作.
        /// </summary>
        /// <param name="solutionId">
        ///     溶液标识.
        /// </param>
        /// <param name="request">
        ///     操作请求.
        /// </param>
        /// <param name="recordUndo">
        ///     是否记录撤销.
        /// </param>
        public void ApplyOperation(Guid solutionId, OperationRequest request, bool recordUndo)
        {
            Enqueue(new ApplyOperationCmd(solutionId, request, recordUndo));
        }

        /// <summary>
        ///     撤销一步.
        /// </summary>
        /// <param name="solutionId">
        ///     溶液标识.
        /// </param>
        public void Undo(Guid solutionId)
        {
            Enqueue(new UndoCmd(solutionId));
        }

        /// <summary>
        ///     重做一步.
        /// </summary>
        /// <param name="solutionId">
        ///     溶液标识.
        /// </param>
        public void Redo(Guid solutionId)
        {
            Enqueue(new RedoCmd(solutionId));
        }

        /// <summary>
        ///     重置为 1 L 纯水.
        /// </summary>
        /// <param name="solutionId">
        ///     溶液标识.
        /// </param>
        public void ResetSolution(Guid solutionId)
        {
            Enqueue(new ResetSolutionCmd(solutionId));
        }

        /// <summary>
        ///     删除溶液.
        /// </summary>
        /// <param name="solutionId">
        ///     溶液标识.
        /// </param>
        public void DeleteSolution(Guid solutionId)
        {
            Enqueue(new DeleteSolutionCmd(solutionId));
        }

        /// <summary>
        ///     更新全局设置并重新求解全部溶液.
        /// </summary>
        /// <param name="newSettings">
        ///     新设置.
        /// </param>
        public void UpdateSettings(EquilibriumSettings newSettings)
        {
            Enqueue(new UpdateSettingsCmd(newSettings));
        }

        /// <summary>
        ///     请求模拟; 同一图像视图的旧模拟被取消, 相同请求键共享缓存.
        /// </summary>
        /// <param name="chartId">
        ///     图像视图标识.
        /// </param>
        /// <param name="cacheKey">
        ///     缓存键.
        /// </param>
        /// <param name="request">
        ///     模拟请求.
        /// </param>
        public void RunSimulation(Guid chartId, string cacheKey, SimulationRequest request)
        {
            CancelActive(activeSimulationTokens, chartId);
            Enqueue(new RunSimulationCmd(chartId, cacheKey, request));
        }

        /// <summary>
        ///     取消某图像视图当前模拟.
        /// </summary>
        /// <param name="chartId">
        ///     图像视图标识.
        /// </param>
        public void CancelSimulation(Guid chartId)
        {
            CancelActive(activeSimulationTokens, chartId);
            Enqueue(new CancelSimulationCmd(chartId));
        }

        /// <summary>
        ///     在指定时刻精确求值, 同一图像视图只保留最新请求.
        /// </summary>
        /// <param name="chartId">
        ///     图像视图标识.
        /// </param>
        /// <param name="requestId">
        ///     请求序号.
        /// </param>
        /// <param name="request">
        ///     模拟请求.
        /// </param>
        /// <param name="timeSeconds">
        ///     时刻.
        /// </param>
        public void EvaluateAt(Guid chartId, long requestId, SimulationRequest request, double timeSeconds)
        {
            CancelActive(activeEvaluationTokens, chartId);
            Enqueue(new EvaluateAtCmd(chartId, requestId, request, timeSeconds));
        }

        /// <summary>
        ///     取消某图像视图的精确求值.
        /// </summary>
        /// <param name="chartId">
        ///     图像视图标识.
        /// </param>
        public void CancelEvaluation(Guid chartId)
        {
            CancelActive(activeEvaluationTokens, chartId);
            Enqueue(new CancelEvaluationCmd(chartId));
        }

        /// <summary>
        ///     取消某图像视图全部计算.
        /// </summary>
        /// <param name="chartId">
        ///     图像视图标识.
        /// </param>
        public void CancelChart(Guid chartId)
        {
            CancelSimulation(chartId);
            CancelEvaluation(chartId);
        }

        /// <summary>
        ///     释放服务: 取消计算, 完成通道并等待工作线程退出.
        /// </summary>
        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            // 标记释放, 取消全部运行中计算, 完成通道并等待工作线程退出.
            disposed = true;
            shutdownTokenSource.Cancel();
            CancelAllActive(activeSimulationTokens);
            CancelAllActive(activeEvaluationTokens);
            channel.Writer.TryComplete();
            try
            {
                workerThread.Join(2000);
            }
            catch (Exception)
            {
            }

            shutdownTokenSource.Dispose();
        }

        /// <summary>
        ///     向后台命令通道投递命令, 服务已释放时忽略.
        /// </summary>
        /// <param name="command">
        ///     待执行的命令.
        /// </param>
        private void Enqueue(ComputeCommand command)
        {
            if (disposed)
            {
                return;
            }

            channel.Writer.TryWrite(command);
        }

        /// <summary>
        ///     取消并移除指定图像视图当前活动的计算取消源.
        /// </summary>
        /// <param name="tokens">
        ///     图像视图标识到取消源的映射.
        /// </param>
        /// <param name="chartId">
        ///     图像视图标识.
        /// </param>
        private static void CancelActive(ConcurrentDictionary<Guid, CancellationTokenSource> tokens, Guid chartId)
        {
            if (tokens.TryRemove(chartId, out CancellationTokenSource? cancellation))
            {
                try
                {
                    cancellation.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        /// <summary>
        ///     取消并移除映射中的全部活动计算取消源.
        /// </summary>
        /// <param name="tokens">
        ///     图像视图标识到取消源的映射.
        /// </param>
        private static void CancelAllActive(ConcurrentDictionary<Guid, CancellationTokenSource> tokens)
        {
            foreach (KeyValuePair<Guid, CancellationTokenSource> pair in tokens)
            {
                if (tokens.TryRemove(pair.Key, out CancellationTokenSource? cancellation))
                {
                    try
                    {
                        cancellation.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }
        }

        /// <summary>
        ///     后台工作线程主循环: 批量排空命令通道并依次处理.
        /// </summary>
        private void WorkerLoop()
        {
            CancellationToken shutdown = shutdownTokenSource.Token;
            ChannelReader<ComputeCommand> reader = channel.Reader;
            List<ComputeCommand> batch = new List<ComputeCommand>();
            try
            {
                // 等待通道可读后一次性排空当前积压命令, 减少线程切换开销.
                while (reader.WaitToReadAsync(shutdown).AsTask().GetAwaiter().GetResult())
                {
                    batch.Clear();
                    while (reader.TryRead(out ComputeCommand? command))
                    {
                        if (command != null)
                        {
                            batch.Add(command);
                        }
                    }

                    if (batch.Count == 0)
                    {
                        continue;
                    }

                    ProcessBatch(batch);
                }
            }
            // 通道取消或关闭属于正常退出路径.
            catch (OperationCanceledException)
            {
            }
            catch (ChannelClosedException)
            {
            }
        }

        /// <summary>
        ///     应用一批命令, 然后统一处理待求解溶液、精确求值与模拟请求.
        /// </summary>
        /// <param name="batch">
        ///     本批次命令列表.
        /// </param>
        private void ProcessBatch(List<ComputeCommand> batch)
        {
            // 先合并应用同一批次中的所有状态变更命令.
            for (int index = 0; index < batch.Count; index++)
            {
                ApplyCommand(batch[index]);
            }

            // 再统一求解受影响溶液, 并处理待办求值与模拟.
            ProcessDirtySolutions();
            ProcessPendingEvaluations();
            ProcessPendingSimulations();
        }

        /// <summary>
        ///     在工作线程上应用单条计算命令, 修改工作线程独占的运行时状态.
        /// </summary>
        /// <param name="command">
        ///     待应用的计算命令.
        /// </param>
        private void ApplyCommand(ComputeCommand command)
        {
            try
            {
                // 命令只修改工作线程独占状态, 必要时将溶液标记为待求解或登记最新请求.
                switch (command)
                {
                    case CreateSolutionCmd create:
                        if (!runtimes.ContainsKey(create.SolutionId))
                        {
                            SolutionEngine engine = new SolutionEngine(catalog, settings, create.VolumeLiters);
                            runtimes[create.SolutionId] = new SolutionRuntime(create.SolutionId, engine);
                            dirtySolutions.Add(create.SolutionId);
                        }

                        break;
                    case DuplicateSolutionCmd duplicate:
                        if (runtimes.TryGetValue(duplicate.SourceSolutionId, out SolutionRuntime? source))
                        {
                            SolutionEngine copyEngine = new SolutionEngine(catalog, settings);
                            copyEngine.RestoreState(source.Engine.State);
                            runtimes[duplicate.NewSolutionId] = new SolutionRuntime(duplicate.NewSolutionId, copyEngine);
                            dirtySolutions.Add(duplicate.NewSolutionId);
                        }

                        break;
                    case ApplyOperationCmd operation:
                        ApplyOperationOnWorker(operation);
                        break;
                    case UndoCmd undo:
                        if (runtimes.TryGetValue(undo.SolutionId, out SolutionRuntime? undoRuntime) && undoRuntime.UndoList.Count > 0)
                        {
                            SolutionState currentState = undoRuntime.Engine.State;
                            SolutionState targetState = undoRuntime.PopUndo();
                            undoRuntime.RedoList.Add(currentState);
                            undoRuntime.Engine.RestoreState(targetState);
                            dirtySolutions.Add(undo.SolutionId);
                        }

                        break;
                    case RedoCmd redo:
                        if (runtimes.TryGetValue(redo.SolutionId, out SolutionRuntime? redoRuntime) && redoRuntime.RedoList.Count > 0)
                        {
                            SolutionState currentState = redoRuntime.Engine.State;
                            int lastIndex = redoRuntime.RedoList.Count - 1;
                            SolutionState targetState = redoRuntime.RedoList[lastIndex];
                            redoRuntime.RedoList.RemoveAt(lastIndex);
                            redoRuntime.PushUndo(currentState);
                            redoRuntime.Engine.RestoreState(targetState);
                            dirtySolutions.Add(redo.SolutionId);
                        }

                        break;
                    case ResetSolutionCmd reset:
                        // 重置先压入撤销栈并清空重做栈, 再恢复为 1 L 纯水状态.
                        if (runtimes.TryGetValue(reset.SolutionId, out SolutionRuntime? resetRuntime))
                        {
                            SolutionState beforeState = resetRuntime.Engine.State;
                            resetRuntime.PushUndo(beforeState);
                            resetRuntime.RedoList.Clear();
                            double waterMoles = 1.0 / settings.WaterMolarVolumeLitersPerMole;
                            SolutionState pureWater = SolutionState.CreatePureWater(waterMoles, catalog.ComponentCount);
                            resetRuntime.Engine.RestoreState(pureWater);
                            dirtySolutions.Add(reset.SolutionId);
                        }

                        break;
                    case DeleteSolutionCmd delete:
                        runtimes.Remove(delete.SolutionId);
                        dirtySolutions.Remove(delete.SolutionId);
                        break;
                    case UpdateSettingsCmd update:
                        ApplySettingsOnWorker(update.Settings);
                        break;
                    case RunSimulationCmd simulation:
                        // 模拟与求值命令仅登记每个图像视图的最新请求, 由后续阶段执行.
                        pendingSimulations[simulation.ChartId] = new PendingSimulation(simulation.ChartId, simulation.CacheKey, simulation.Request);
                        break;
                    case CancelSimulationCmd cancelSimulation:
                        pendingSimulations.Remove(cancelSimulation.ChartId);
                        break;
                    case EvaluateAtCmd evaluation:
                        pendingEvaluations[evaluation.ChartId] = new PendingEvaluation(evaluation.ChartId, evaluation.RequestId, evaluation.Request, evaluation.TimeSeconds);
                        break;
                    case CancelEvaluationCmd cancelEvaluation:
                        pendingEvaluations.Remove(cancelEvaluation.ChartId);
                        break;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        ///     在工作线程上执行操作命令, 成功时记录撤销状态并标记待求解.
        /// </summary>
        /// <param name="operation">
        ///     操作命令.
        /// </param>
        private void ApplyOperationOnWorker(ApplyOperationCmd operation)
        {
            if (!runtimes.TryGetValue(operation.SolutionId, out SolutionRuntime? runtime))
            {
                return;
            }

            // 仅操作成功时记录撤销状态并清除重做栈.
            SolutionState before = runtime.Engine.State;
            OperationOutcome outcome;
            try
            {
                outcome = runtime.Engine.Apply(operation.Request, shutdownTokenSource.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (outcome.IsSuccess)
            {
                if (operation.RecordUndo)
                {
                    runtime.PushUndo(before);
                    runtime.RedoList.Clear();
                }

                dirtySolutions.Add(operation.SolutionId);
            }

            // 操作结果无论成功或失败都回传 UI 线程.
            OperationOutcome captured = outcome;
            PostToUi(() => OperationCompleted?.Invoke(operation.SolutionId, captured));
        }

        /// <summary>
        ///     在工作线程上更新全局设置并安排全部溶液重新求解.
        /// </summary>
        /// <param name="newSettings">
        ///     新的平衡设置.
        /// </param>
        private void ApplySettingsOnWorker(EquilibriumSettings newSettings)
        {
            settings = newSettings;
            Interlocked.Increment(ref settingsRevision);
            // 设置变化后清空模拟缓存与待办请求, 取消全部进行中的计算.
            simulationCache.Clear();
            pendingSimulations.Clear();
            pendingEvaluations.Clear();
            CancelAllActive(activeSimulationTokens);
            CancelAllActive(activeEvaluationTokens);
            // 更新各解决方案引擎的设置并标记为待重新求解.
            foreach (KeyValuePair<Guid, SolutionRuntime> pair in runtimes)
            {
                pair.Value.Engine.UpdateSettings(newSettings);
                dirtySolutions.Add(pair.Key);
            }
        }

        /// <summary>
        ///     求解全部标记为待更新的溶液, 并通过事件在 UI 线程发布更新.
        /// </summary>
        private void ProcessDirtySolutions()
        {
            if (dirtySolutions.Count == 0)
            {
                return;
            }

            // 先取走当前脏集合快照, 避免求解期间新增的脏项被覆盖或重复处理.
            List<Guid> pending = new List<Guid>(dirtySolutions);
            dirtySolutions.Clear();
            foreach (Guid solutionId in pending)
            {
                if (!runtimes.TryGetValue(solutionId, out SolutionRuntime? runtime))
                {
                    continue;
                }

                // 未收敛或抛出异常时记录失败原因, 仍将当前状态回传给 UI.
                EquilibriumSnapshot? snapshot = null;
                string? failureReason = null;
                try
                {
                    snapshot = runtime.Engine.EnsureSolved(shutdownTokenSource.Token);
                    if (snapshot == null)
                    {
                        failureReason = runtime.Engine.LastSolveResult.FailureReason;
                    }
                }
                catch (OperationCanceledException)
                {
                    continue;
                }
                catch (Exception exception)
                {
                    failureReason = exception.Message;
                }

                SolutionUpdate update = new SolutionUpdate
                {
                    SolutionId = solutionId,
                    State = runtime.Engine.State,
                    Snapshot = snapshot,
                    StateRevision = runtime.Engine.StateRevision,
                    IsConverged = snapshot != null,
                    CanUndo = runtime.UndoList.Count > 0,
                    CanRedo = runtime.RedoList.Count > 0,
                    FailureReason = failureReason
                };
                // 在 UI 线程触发溶液更新事件.
                PostToUi(() => SolutionUpdated?.Invoke(update));
            }
        }

        /// <summary>
        ///     处理各图像视图最新的精确求值请求, 并在 UI 线程回传结果.
        /// </summary>
        private void ProcessPendingEvaluations()
        {
            if (pendingEvaluations.Count == 0)
            {
                return;
            }

            // 取走待办快照, 每个图像视图仅保留最新请求.
            List<PendingEvaluation> evaluations = new List<PendingEvaluation>(pendingEvaluations.Values);
            pendingEvaluations.Clear();
            foreach (PendingEvaluation evaluation in evaluations)
            {
                if (shutdownTokenSource.IsCancellationRequested)
                {
                    return;
                }

                // 为本次求值创建链接取消令牌, 可被新请求或服务关闭取消.
                CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(shutdownTokenSource.Token);
                activeEvaluationTokens[evaluation.ChartId] = cancellation;
                try
                {
                    CancellationToken token = cancellation.Token;
                    EquilibriumSnapshot? snapshot = simulationEngine.EvaluateAt(evaluation.Request, evaluation.TimeSeconds, token);
                    if (token.IsCancellationRequested)
                    {
                        continue;
                    }

                    // 仅在未被取消时回传求值结果.
                    EvaluationCompletedEventArgs args = new EvaluationCompletedEventArgs
                    {
                        ChartId = evaluation.ChartId,
                        RequestId = evaluation.RequestId,
                        Snapshot = snapshot
                    };
                    PostToUi(() => EvaluationCompleted?.Invoke(args));
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception)
                {
                    // 求值异常时回传空快照, 由 UI 侧按失败处理.
                    EvaluationCompletedEventArgs failedArgs = new EvaluationCompletedEventArgs
                    {
                        ChartId = evaluation.ChartId,
                        RequestId = evaluation.RequestId,
                        Snapshot = null
                    };
                    PostToUi(() => EvaluationCompleted?.Invoke(failedArgs));
                }
                finally
                {
                    activeEvaluationTokens.TryRemove(new KeyValuePair<Guid, CancellationTokenSource>(evaluation.ChartId, cancellation));
                    cancellation.Dispose();
                }
            }
        }

        /// <summary>
        ///     处理各图像视图最新的模拟请求, 并复用缓存结果.
        /// </summary>
        private void ProcessPendingSimulations()
        {
            if (pendingSimulations.Count == 0)
            {
                return;
            }

            // 取走待办快照, 每个图像视图仅保留最新请求.
            List<PendingSimulation> simulations = new List<PendingSimulation>(pendingSimulations.Values);
            pendingSimulations.Clear();
            foreach (PendingSimulation simulation in simulations)
            {
                if (shutdownTokenSource.IsCancellationRequested)
                {
                    return;
                }

                // 命中缓存时直接回传结果, 避免重复模拟.
                if (simulationCache.TryGet(simulation.CacheKey, out SimulationResult? cached) && cached != null)
                {
                    SimulationCompletedEventArgs cachedArgs = new SimulationCompletedEventArgs
                    {
                        ChartId = simulation.ChartId,
                        CacheKey = simulation.CacheKey,
                        Result = cached
                    };
                    PostToUi(() => SimulationCompleted?.Invoke(cachedArgs));
                    continue;
                }

                // 为本次模拟创建链接取消令牌, 可被新请求或服务关闭取消.
                CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(shutdownTokenSource.Token);
                activeSimulationTokens[simulation.ChartId] = cancellation;
                try
                {
                    CancellationToken token = cancellation.Token;
                    if (token.IsCancellationRequested)
                    {
                        continue;
                    }

                    SimulationResult result = simulationEngine.Simulate(simulation.Request, token);
                    if (token.IsCancellationRequested)
                    {
                        continue;
                    }

                    // 模拟成功后写入缓存, 并在 UI 线程回传结果.
                    simulationCache.Add(simulation.CacheKey, result);
                    SimulationCompletedEventArgs args = new SimulationCompletedEventArgs
                    {
                        ChartId = simulation.ChartId,
                        CacheKey = simulation.CacheKey,
                        Result = result
                    };
                    PostToUi(() => SimulationCompleted?.Invoke(args));
                }
                catch (OperationCanceledException)
                {
                    if (shutdownTokenSource.IsCancellationRequested)
                    {
                        return;
                    }
                }
                catch (Exception exception)
                {
                    // 模拟异常时回传错误信息, 不写入缓存.
                    SimulationCompletedEventArgs failedArgs = new SimulationCompletedEventArgs
                    {
                        ChartId = simulation.ChartId,
                        CacheKey = simulation.CacheKey,
                        Error = exception.Message
                    };
                    PostToUi(() => SimulationCompleted?.Invoke(failedArgs));
                }
                finally
                {
                    activeSimulationTokens.TryRemove(new KeyValuePair<Guid, CancellationTokenSource>(simulation.ChartId, cancellation));
                    cancellation.Dispose();
                }
            }
        }

        /// <summary>
        ///     将动作投递到 Avalonia UI 线程执行.
        /// </summary>
        /// <param name="action">
        ///     待执行的 UI 动作.
        /// </param>
        private static void PostToUi(Action action)
        {
            Dispatcher.UIThread.Post(action);
        }

        /// <summary>
        ///     后台计算命令的抽象基类.
        /// </summary>
        private abstract record ComputeCommand;

        /// <summary>
        ///     创建溶液命令.
        /// </summary>
        private sealed record CreateSolutionCmd(Guid SolutionId, double VolumeLiters) : ComputeCommand;

        /// <summary>
        ///     复制溶液命令.
        /// </summary>
        private sealed record DuplicateSolutionCmd(Guid SourceSolutionId, Guid NewSolutionId) : ComputeCommand;

        /// <summary>
        ///     应用操作命令.
        /// </summary>
        private sealed record ApplyOperationCmd(Guid SolutionId, OperationRequest Request, bool RecordUndo) : ComputeCommand;

        /// <summary>
        ///     撤销一步命令.
        /// </summary>
        private sealed record UndoCmd(Guid SolutionId) : ComputeCommand;

        /// <summary>
        ///     重做一步命令.
        /// </summary>
        private sealed record RedoCmd(Guid SolutionId) : ComputeCommand;

        /// <summary>
        ///     重置溶液命令.
        /// </summary>
        private sealed record ResetSolutionCmd(Guid SolutionId) : ComputeCommand;

        /// <summary>
        ///     删除溶液命令.
        /// </summary>
        private sealed record DeleteSolutionCmd(Guid SolutionId) : ComputeCommand;

        /// <summary>
        ///     更新全局设置命令.
        /// </summary>
        private sealed record UpdateSettingsCmd(EquilibriumSettings Settings) : ComputeCommand;

        /// <summary>
        ///     运行模拟命令.
        /// </summary>
        private sealed record RunSimulationCmd(Guid ChartId, string CacheKey, SimulationRequest Request) : ComputeCommand;

        /// <summary>
        ///     取消模拟命令.
        /// </summary>
        private sealed record CancelSimulationCmd(Guid ChartId) : ComputeCommand;

        /// <summary>
        ///     精确求值命令.
        /// </summary>
        private sealed record EvaluateAtCmd(Guid ChartId, long RequestId, SimulationRequest Request, double TimeSeconds) : ComputeCommand;

        /// <summary>
        ///     取消精确求值命令.
        /// </summary>
        private sealed record CancelEvaluationCmd(Guid ChartId) : ComputeCommand;

        /// <summary>
        ///     待处理模拟请求的轻量值类型快照.
        /// </summary>
        private readonly struct PendingSimulation
        {
            /// <summary>
            ///     构造待处理模拟请求.
            /// </summary>
            /// <param name="chartId">
            ///     图像视图标识.
            /// </param>
            /// <param name="cacheKey">
            ///     缓存键.
            /// </param>
            /// <param name="request">
            ///     模拟请求.
            /// </param>
            internal PendingSimulation(Guid chartId, string cacheKey, SimulationRequest request)
            {
                ChartId = chartId;
                CacheKey = cacheKey;
                Request = request;
            }

            /// <summary>
            ///     图像视图标识.
            /// </summary>
            internal Guid ChartId { get; }

            /// <summary>
            ///     缓存键.
            /// </summary>
            internal string CacheKey { get; }

            /// <summary>
            ///     模拟请求.
            /// </summary>
            internal SimulationRequest Request { get; }
        }

        /// <summary>
        ///     待处理精确求值请求的轻量值类型快照.
        /// </summary>
        private readonly struct PendingEvaluation
        {
            /// <summary>
            ///     构造待处理精确求值请求.
            /// </summary>
            /// <param name="chartId">
            ///     图像视图标识.
            /// </param>
            /// <param name="requestId">
            ///     请求序号.
            /// </param>
            /// <param name="request">
            ///     模拟请求.
            /// </param>
            /// <param name="timeSeconds">
            ///     求值时刻, 单位 s.
            /// </param>
            internal PendingEvaluation(Guid chartId, long requestId, SimulationRequest request, double timeSeconds)
            {
                ChartId = chartId;
                RequestId = requestId;
                Request = request;
                TimeSeconds = timeSeconds;
            }

            /// <summary>
            ///     图像视图标识.
            /// </summary>
            internal Guid ChartId { get; }

            /// <summary>
            ///     请求序号.
            /// </summary>
            internal long RequestId { get; }

            /// <summary>
            ///     模拟请求.
            /// </summary>
            internal SimulationRequest Request { get; }

            /// <summary>
            ///     求值时刻, 单位 s.
            /// </summary>
            internal double TimeSeconds { get; }
        }

        /// <summary>
        ///     单个溶液的运行时状态, 包含求解引擎与撤销重做栈.
        /// </summary>
        private sealed class SolutionRuntime
        {
            /// <summary>
            ///     构造溶液运行时状态.
            /// </summary>
            /// <param name="id">
            ///     溶液标识.
            /// </param>
            /// <param name="engine">
            ///     溶液求解引擎.
            /// </param>
            internal SolutionRuntime(Guid id, SolutionEngine engine)
            {
                Id = id;
                Engine = engine;
                UndoList = new List<SolutionState>();
                RedoList = new List<SolutionState>();
            }

            /// <summary>
            ///     溶液标识.
            /// </summary>
            internal Guid Id { get; }

            /// <summary>
            ///     溶液求解引擎.
            /// </summary>
            internal SolutionEngine Engine { get; }

            /// <summary>
            ///     撤销栈, 末尾为最近一步.
            /// </summary>
            internal List<SolutionState> UndoList { get; }

            /// <summary>
            ///     重做栈, 末尾为最近一步.
            /// </summary>
            internal List<SolutionState> RedoList { get; }

            /// <summary>
            ///     是否存在可重做的状态.
            /// </summary>
            internal bool HasRedo => RedoList.Count > 0;

            /// <summary>
            ///     将状态压入撤销栈, 超过 64 条时丢弃最旧记录.
            /// </summary>
            /// <param name="state">
            ///     待保存的溶液状态.
            /// </param>
            internal void PushUndo(SolutionState state)
            {
                if (UndoList.Count >= 64)
                {
                    UndoList.RemoveAt(0);
                }

                UndoList.Add(state);
            }

            /// <summary>
            ///     弹出撤销栈顶的状态.
            /// </summary>
            /// <returns>
            ///     最近保存的溶液状态.
            /// </returns>
            internal SolutionState PopUndo()
            {
                int lastIndex = UndoList.Count - 1;
                SolutionState state = UndoList[lastIndex];
                UndoList.RemoveAt(lastIndex);
                return state;
            }
        }
    }
}
