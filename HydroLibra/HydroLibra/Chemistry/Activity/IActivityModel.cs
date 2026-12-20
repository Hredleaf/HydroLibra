namespace HydroLibra.Chemistry.Activity
{
    /// <summary>
    ///     水溶液活度系数模型.
    /// </summary>
    public interface IActivityModel
    {
        /// <summary>
        ///     是否为理想模型.
        /// </summary>
        bool IsIdeal { get; }

        /// <summary>
        ///     计算给定电荷与离子强度下的活度系数自然对数.
        /// </summary>
        /// <param name="charge">
        ///     物种形式电荷.
        /// </param>
        /// <param name="ionicStrength">
        ///     离子强度, 单位 mol/L.
        /// </param>
        /// <returns>
        ///     活度系数自然对数.
        /// </returns>
        double GetLnGamma(double charge, double ionicStrength);

        /// <summary>
        ///     计算活度系数自然对数对离子强度的解析导数.
        /// </summary>
        /// <param name="charge">
        ///     物种形式电荷.
        /// </param>
        /// <param name="ionicStrength">
        ///     离子强度, 单位 mol/L.
        /// </param>
        /// <returns>
        ///     导数 d(lnγ)/dI.
        /// </returns>
        double GetDLnGammaDI(double charge, double ionicStrength);
    }
}
