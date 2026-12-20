namespace HydroLibra.Chemistry.Activity
{
    /// <summary>
    ///     理想活度模型, 所有物种活度系数为 1.
    /// </summary>
    public sealed class IdealActivityModel : IActivityModel
    {
        private const double NaturalLogOfTen = 2.30258509299404568402;

        /// <summary>
        ///     默认实例.
        /// </summary>
        public static IdealActivityModel Instance { get; } = new IdealActivityModel();

        /// <inheritdoc />
        public bool IsIdeal => true;

        /// <summary>
        ///     计算活度系数自然对数, 理想模型恒为 0.
        /// </summary>
        /// <param name="charge">
        ///     物种形式电荷.
        /// </param>
        /// <param name="ionicStrength">
        ///     离子强度.
        /// </param>
        /// <returns>
        ///     0.
        /// </returns>
        public double GetLnGamma(double charge, double ionicStrength)
        {
            return 0;
        }

        /// <summary>
        ///     计算活度系数自然对数对离子强度的导数, 理想模型恒为 0.
        /// </summary>
        /// <param name="charge">
        ///     物种形式电荷.
        /// </param>
        /// <param name="ionicStrength">
        ///     离子强度.
        /// </param>
        /// <returns>
        ///     0.
        /// </returns>
        public double GetDLnGammaDI(double charge, double ionicStrength)
        {
            return 0;
        }
    }
}
