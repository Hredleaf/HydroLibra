namespace HydroLibra.Models
{
    /// <summary>
    ///     溶液求解状态.
    /// </summary>
    public enum SolutionSolveStatus
    {
        /// <summary>
        ///     求解中.
        /// </summary>
        Solving,

        /// <summary>
        ///     已就绪.
        /// </summary>
        Ready,

        /// <summary>
        ///     未收敛.
        /// </summary>
        NotConverged
    }
}
