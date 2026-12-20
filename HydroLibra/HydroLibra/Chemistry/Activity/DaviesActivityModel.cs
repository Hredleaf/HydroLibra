using System;

namespace HydroLibra.Chemistry.Activity
{
    /// <summary>
    ///     Davies 活度系数模型.
    /// </summary>
    public sealed class DaviesActivityModel : IActivityModel
    {
        private const double NaturalLogOfTen = 2.30258509299404568402;

        /// <summary>
        ///     构造 Davies 模型.
        /// </summary>
        /// <param name="aParameter">
        ///     Davies 公式 A 参数.
        /// </param>
        /// <param name="bParameter">
        ///     Davies 线性项 B 参数.
        /// </param>
        public DaviesActivityModel(double aParameter = 0.509, double bParameter = 0.3)
        {
            if (!double.IsFinite(aParameter) || aParameter <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(aParameter), "Davies A 参数必须为有限正数.");
            }

            if (!double.IsFinite(bParameter) || bParameter < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(bParameter), "Davies B 参数必须为有限非负数.");
            }

            AParameter = aParameter;
            BParameter = bParameter;
        }

        /// <summary>
        ///     Davies 公式 A 参数.
        /// </summary>
        public double AParameter { get; }

        /// <summary>
        ///     Davies 线性项 B 参数.
        /// </summary>
        public double BParameter { get; }

        /// <inheritdoc />
        public bool IsIdeal => false;

        /// <inheritdoc />
        public double GetLnGamma(double charge, double ionicStrength)
        {
            if (charge == 0)
            {
                return 0;
            }

            double strength = ionicStrength > 0 && double.IsFinite(ionicStrength) ? ionicStrength : 0;
            double root = Math.Sqrt(strength);
            double term = root / (1.0 + root) - BParameter * strength;
            double log10Gamma = -AParameter * charge * charge * term;
            return NaturalLogOfTen * log10Gamma;
        }

        /// <inheritdoc />
        public double GetDLnGammaDI(double charge, double ionicStrength)
        {
            if (charge == 0)
            {
                return 0;
            }

            double strength = ionicStrength > 1e-12 && double.IsFinite(ionicStrength) ? ionicStrength : 1e-12;
            double root = Math.Sqrt(strength);
            double denominator = 1.0 + root;
            double derivative = 1.0 / (2.0 * root * denominator * denominator) - BParameter;
            return NaturalLogOfTen * (-AParameter * charge * charge * derivative);
        }
    }
}
