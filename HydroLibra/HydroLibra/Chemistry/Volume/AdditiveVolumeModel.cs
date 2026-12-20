namespace HydroLibra.Chemistry.Volume
{
    /// <summary>
    ///     理想体积加和模型.
    /// </summary>
    public sealed class AdditiveVolumeModel : IVolumeModel
    {
        /// <summary>
        ///     默认实例.
        /// </summary>
        public static AdditiveVolumeModel Instance { get; } = new AdditiveVolumeModel();

        /// <inheritdoc />
        public VolumeModelKind Kind => VolumeModelKind.AdditiveVolume;

        /// <inheritdoc />
        public bool IncludesSoluteVolume => true;

        /// <inheritdoc />
        public double ComputeWaterMoles(double solutionVolumeLiters, double soluteVolumeLiters, double waterMolarVolumeLitersPerMole, out bool isValid)
        {
            if
            (
                !double.IsFinite(solutionVolumeLiters) ||
                solutionVolumeLiters <= 0 ||
                !double.IsFinite(waterMolarVolumeLitersPerMole) ||
                waterMolarVolumeLitersPerMole <= 0 ||
                !double.IsFinite(soluteVolumeLiters) ||
                soluteVolumeLiters >= solutionVolumeLiters
            )
            {
                isValid = false;
                return 0;
            }

            double waterVolume = solutionVolumeLiters - soluteVolumeLiters;
            if (waterVolume <= 0 || !double.IsFinite(waterVolume))
            {
                isValid = false;
                return 0;
            }

            isValid = true;
            return waterVolume / waterMolarVolumeLitersPerMole;
        }
    }
}
