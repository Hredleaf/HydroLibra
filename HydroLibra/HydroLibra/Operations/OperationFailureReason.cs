namespace HydroLibra.Operations
{
    /// <summary>
    ///     操作失败原因.
    /// </summary>
    public enum OperationFailureReason
    {
        /// <summary>
        ///     未失败.
        /// </summary>
        None,

        /// <summary>
        ///     物质无效.
        /// </summary>
        InvalidSubstance,

        /// <summary>
        ///     输入为非正数或非有限值.
        /// </summary>
        NonPositiveInput,

        /// <summary>
        ///     水不支持溶液模式.
        /// </summary>
        WaterSolutionUnsupported,

        /// <summary>
        ///     游离离子不足.
        /// </summary>
        InsufficientFreeIon,

        /// <summary>
        ///     水量不足.
        /// </summary>
        InsufficientWater,

        /// <summary>
        ///     体积无效.
        /// </summary>
        InvalidVolume
    }
}
