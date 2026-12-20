using Avalonia.Media;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     图表悬浮 / 固定读数行.
    /// </summary>
    public sealed class ChartReadoutRowViewModel : ViewModelBase
    {
        private bool isNearest;
        private string valueText = "—";

        /// <summary>
        ///     物种索引.
        /// </summary>
        public int SpeciesId { get; init; } = -1;

        /// <summary>
        ///     曲线槽位.
        /// </summary>
        public int Slot { get; init; }

        /// <summary>
        ///     曲线颜色.
        /// </summary>
        public IBrush Brush { get; init; } = Brushes.Transparent;

        /// <summary>
        ///     化学式.
        /// </summary>
        public string FormulaText { get; init; } = string.Empty;

        /// <summary>
        ///     数值文本.
        /// </summary>
        public string ValueText
        {
            get => valueText;
            set => SetProperty(ref valueText, value);
        }

        /// <summary>
        ///     是否最近曲线.
        /// </summary>
        public bool IsNearest
        {
            get => isNearest;
            set => SetProperty(ref isNearest, value);
        }
    }
}
