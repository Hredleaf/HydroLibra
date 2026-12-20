using HydroLibra.Equilibrium;

namespace HydroLibra.Operations
{
    /// <summary>
    ///     一次操作的结果.
    /// </summary>
    public sealed class OperationOutcome
    {
        private OperationOutcome(bool isSuccess, OperationFailureReason failureReason, SolutionState? newState)
        {
            IsSuccess = isSuccess;
            FailureReason = failureReason;
            NewState = newState;
        }

        /// <summary>
        ///     是否成功.
        /// </summary>
        public bool IsSuccess { get; }

        /// <summary>
        ///     失败原因.
        /// </summary>
        public OperationFailureReason FailureReason { get; }

        /// <summary>
        ///     成功后的新状态; 失败时为 null.
        /// </summary>
        public SolutionState? NewState { get; }

        internal static OperationOutcome Success(SolutionState newState)
        {
            return new OperationOutcome(true, OperationFailureReason.None, newState);
        }

        internal static OperationOutcome Failure(OperationFailureReason reason)
        {
            return new OperationOutcome(false, reason, null);
        }
    }
}
