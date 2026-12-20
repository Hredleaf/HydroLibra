namespace HydroLibra.Chemistry.Volume
{
    /// <summary>
    ///     体积模型类型.
    /// </summary>
    public enum VolumeModelKind
    {
        /// <summary>
        ///     水量决定体积.
        /// </summary>
        WaterVolume,

        /// <summary>
        ///     理想体积加和.
        /// </summary>
        AdditiveVolume
    }

    /// <summary>
    ///     溶液体积模型.
    /// </summary>
    public interface IVolumeModel
    {
        /// <summary>
        ///     模型类型.
        /// </summary>
        VolumeModelKind Kind { get; }

        /// <summary>
        ///     是否把溶质表观摩尔体积计入体积.
        /// </summary>
        bool IncludesSoluteVolume { get; }

        /// <summary>
        ///     由溶液总体积与溶质体积换算溶剂水物质的量.
        /// </summary>
        /// <param name="solutionVolumeLiters">
        ///     溶液总体积, 单位 L.
        /// </param>
        /// <param name="soluteVolumeLiters">
        ///     溶质表观摩尔体积之和, 单位 L; 水量模型忽略该参数.
        /// </param>
        /// <param name="waterMolarVolumeLitersPerMole">
        ///     水的摩尔体积, 单位 L/mol.
        /// </param>
        /// <param name="isValid">
        ///     输入是否满足模型约束.
        /// </param>
        /// <returns>
        ///     溶剂水物质的量, 单位 mol.
        /// </returns>
        double ComputeWaterMoles(double solutionVolumeLiters, double soluteVolumeLiters, double waterMolarVolumeLitersPerMole, out bool isValid);
    }
}
