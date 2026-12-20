using System;
using HydroLibra.Chemistry.Activity;
using HydroLibra.Chemistry.Volume;

namespace HydroLibra.Equilibrium
{
    /// <summary>
    ///     活度模型类型.
    /// </summary>
    public enum ActivityModelKind
    {
        /// <summary>
        ///     理想活度模型.
        /// </summary>
        Ideal,

        /// <summary>
        ///     Davies 活度模型.
        /// </summary>
        Davies
    }

    /// <summary>
    ///     平衡求解设置, 不可变.
    /// </summary>
    public sealed record EquilibriumSettings
    {
        /// <summary>
        ///     默认设置.
        /// </summary>
        public static EquilibriumSettings Default { get; } = new EquilibriumSettings();

        /// <summary>
        ///     活度模型, 默认理想.
        /// </summary>
        public ActivityModelKind ActivityModel { get; init; } = ActivityModelKind.Ideal;

        /// <summary>
        ///     Davies 公式 A 参数, 默认 0.509.
        /// </summary>
        public double DaviesA { get; init; } = 0.509;

        /// <summary>
        ///     Davies 线性项 B 参数, 默认 0.3.
        /// </summary>
        public double DaviesB { get; init; } = 0.3;

        /// <summary>
        ///     体积模型, 默认水量决定体积.
        /// </summary>
        public VolumeModelKind VolumeModel { get; init; } = VolumeModelKind.WaterVolume;

        /// <summary>
        ///     水的摩尔体积, 单位 L/mol, 默认 1/55.5.
        /// </summary>
        public double WaterMolarVolumeLitersPerMole { get; init; } = 1.0 / 55.5;

        /// <summary>
        ///     校验设置参数是否合法.
        /// </summary>
        public void Validate()
        {
            if (ActivityModel != ActivityModelKind.Ideal && ActivityModel != ActivityModelKind.Davies)
            {
                throw new ArgumentOutOfRangeException(nameof(ActivityModel), "未知的活度模型.");
            }

            if (!double.IsFinite(DaviesA) || DaviesA <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(DaviesA), "Davies A 参数必须为有限正数.");
            }

            if (!double.IsFinite(DaviesB) || DaviesB < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(DaviesB), "Davies B 参数必须为有限非负数.");
            }

            if (VolumeModel != VolumeModelKind.WaterVolume && VolumeModel != VolumeModelKind.AdditiveVolume)
            {
                throw new ArgumentOutOfRangeException(nameof(VolumeModel), "未知的体积模型.");
            }

            if (!double.IsFinite(WaterMolarVolumeLitersPerMole) || WaterMolarVolumeLitersPerMole <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(WaterMolarVolumeLitersPerMole), "水的摩尔体积必须为有限正数.");
            }
        }

        /// <summary>
        ///     创建与当前设置对应的活度模型.
        /// </summary>
        /// <returns>
        ///     活度模型.
        /// </returns>
        public IActivityModel CreateActivityModel()
        {
            if (ActivityModel == ActivityModelKind.Ideal)
            {
                return IdealActivityModel.Instance;
            }

            return new DaviesActivityModel(DaviesA, DaviesB);
        }

        /// <summary>
        ///     创建与当前设置对应的体积模型.
        /// </summary>
        /// <returns>
        ///     体积模型.
        /// </returns>
        public IVolumeModel CreateVolumeModel()
        {
            if (VolumeModel == VolumeModelKind.AdditiveVolume)
            {
                return AdditiveVolumeModel.Instance;
            }

            return WaterVolumeModel.Instance;
        }
    }
}
