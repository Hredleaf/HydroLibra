using System;

namespace HydroLibra.Chemistry.Volume
{
    /// <summary>
    ///     水量决定体积模型.
    /// </summary>
    public sealed class WaterVolumeModel : IVolumeModel
    {
        /// <summary>
        ///     默认实例.
        /// </summary>
        public static WaterVolumeModel Instance { get; } = new WaterVolumeModel();

        /// <inheritdoc />
        public VolumeModelKind Kind => VolumeModelKind.WaterVolume;

        /// <inheritdoc />
        public bool IncludesSoluteVolume => false;

        /// <inheritdoc />
        public double ComputeWaterMoles(double solutionVolumeLiters, double soluteVolumeLiters, double waterMolarVolumeLitersPerMole, out bool isValid)
        {
            if
            (
                !double.IsFinite(solutionVolumeLiters) ||
                solutionVolumeLiters <= 0 ||
                !double.IsFinite(waterMolarVolumeLitersPerMole) ||
                waterMolarVolumeLitersPerMole <= 0
            )
            {
                isValid = false;
                return 0;
            }

            isValid = true;
            return solutionVolumeLiters / waterMolarVolumeLitersPerMole;
        }
    }
}
