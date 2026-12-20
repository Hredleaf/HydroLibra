using System;
using System.Threading;
using HydroLibra.Chemistry;
using HydroLibra.Operations;

namespace HydroLibra.Equilibrium
{
    /// <summary>
    ///     单个溶液会话门面, 维护状态、懒求解快照与设置更新.
    /// </summary>
    public sealed class SolutionEngine
    {
        private readonly EquilibriumSolver solver;
        private EquilibriumSettings settings;
        private SolutionState state;
        private EquilibriumSnapshot? currentSnapshot;
        private EquilibriumSolveResult lastSolveResult;

        /// <summary>
        ///     构造溶液会话.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="settings">
        ///     初始平衡设置; 为 null 时使用默认设置.
        /// </param>
        /// <param name="initialVolumeLiters">
        ///     初始纯水体积, 单位 L.
        /// </param>
        public SolutionEngine(ChemicalCatalog catalog, EquilibriumSettings? settings = null, double initialVolumeLiters = 1.0)
        {
            ArgumentNullException.ThrowIfNull(catalog);
            if (!double.IsFinite(initialVolumeLiters) || initialVolumeLiters <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(initialVolumeLiters), "初始体积必须为有限正数.");
            }

            Catalog = catalog;
            this.settings = settings ?? EquilibriumSettings.Default;
            this.settings.Validate();
            solver = new EquilibriumSolver(catalog);
            double waterMoles = initialVolumeLiters / this.settings.WaterMolarVolumeLitersPerMole;
            state = SolutionState.CreatePureWater(waterMoles, catalog.ComponentCount);
            StateRevision = 0;
            currentSnapshot = null;
            lastSolveResult = default;
        }

        /// <summary>
        ///     化学目录.
        /// </summary>
        public ChemicalCatalog Catalog { get; }

        /// <summary>
        ///     当前平衡设置.
        /// </summary>
        public EquilibriumSettings Settings => settings;

        /// <summary>
        ///     当前溶液状态.
        /// </summary>
        public SolutionState State => state;

        /// <summary>
        ///     当前平衡快照; 状态或设置变化后为 null, 直到再次求解成功.
        /// </summary>
        public EquilibriumSnapshot? CurrentSnapshot => currentSnapshot;

        /// <summary>
        ///     状态修订号, 每次成功操作、恢复状态时递增.
        /// </summary>
        public int StateRevision { get; private set; }

        /// <summary>
        ///     最近一次求解结果.
        /// </summary>
        public EquilibriumSolveResult LastSolveResult => lastSolveResult;

        /// <summary>
        ///     确保当前状态已有最新平衡快照.
        /// </summary>
        /// <param name="cancellationToken">
        ///     取消令牌.
        /// </param>
        /// <returns>
        ///     平衡快照; 未收敛时返回 null.
        /// </returns>
        public EquilibriumSnapshot? EnsureSolved(CancellationToken cancellationToken = default)
        {
            if (currentSnapshot != null)
            {
                return currentSnapshot;
            }

            EquilibriumSolveResult result = solver.Solve(state, settings, cancellationToken);
            lastSolveResult = result;
            if (result.IsConverged && result.Snapshot != null)
            {
                currentSnapshot = result.Snapshot;
            }

            return currentSnapshot;
        }

        /// <summary>
        ///     在当前溶液上应用一次操作.
        /// </summary>
        /// <param name="request">
        ///     操作请求.
        /// </param>
        /// <param name="cancellationToken">
        ///     取消令牌.
        /// </param>
        /// <returns>
        ///     操作结果.
        /// </returns>
        public OperationOutcome Apply(OperationRequest request, CancellationToken cancellationToken = default)
        {
            if (request == null)
            {
                return OperationOutcome.Failure(OperationFailureReason.InvalidSubstance);
            }

            EquilibriumSnapshot? snapshot = currentSnapshot;
            if (request.Direction == OperationDirection.Remove && snapshot == null)
            {
                snapshot = EnsureSolved(cancellationToken);
                if (snapshot == null)
                {
                    return OperationOutcome.Failure(OperationFailureReason.None);
                }
            }

            OperationOutcome outcome = OperationExecutor.Execute(state, snapshot, request, settings);
            if (outcome.IsSuccess && outcome.NewState != null)
            {
                state = outcome.NewState;
                currentSnapshot = null;
                StateRevision++;
            }

            return outcome;
        }

        /// <summary>
        ///     更新全局设置并使当前快照失效.
        /// </summary>
        /// <param name="newSettings">
        ///     新的平衡设置.
        /// </param>
        public void UpdateSettings(EquilibriumSettings newSettings)
        {
            ArgumentNullException.ThrowIfNull(newSettings);
            newSettings.Validate();
            settings = newSettings;
            currentSnapshot = null;
            lastSolveResult = default;
        }

        /// <summary>
        ///     恢复为指定状态, 使快照失效并递增修订号, 不触发求解.
        /// </summary>
        /// <param name="newState">
        ///     要恢复的状态.
        /// </param>
        public void RestoreState(SolutionState newState)
        {
            ArgumentNullException.ThrowIfNull(newState);
            if (newState.ComponentTotalsMoles.Length != Catalog.ComponentCount)
            {
                throw new ArgumentException("恢复状态的组分总数与化学目录不一致.", nameof(newState));
            }

            state = newState;
            currentSnapshot = null;
            lastSolveResult = default;
            StateRevision++;
        }
    }
}
