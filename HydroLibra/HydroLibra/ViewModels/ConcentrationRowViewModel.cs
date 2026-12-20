using System;
using Avalonia.Media;
using HydroLibra.Models;
using HydroLibra.Services;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     浓度表行, 包括分组标题行.
    /// </summary>
    public sealed class ConcentrationRowViewModel
    {
        /// <summary>
        ///     是否分组标题行.
        /// </summary>
        public bool IsGroupHeader { get; init; }

        /// <summary>
        ///     分组标题.
        /// </summary>
        public string GroupTitle { get; init; } = string.Empty;

        /// <summary>
        ///     物种索引.
        /// </summary>
        public int SpeciesId { get; init; } = -1;

        /// <summary>
        ///     物种稳定颜色画刷.
        /// </summary>
        public IBrush SpeciesBrush { get; init; } = Brushes.Transparent;

        /// <summary>
        ///     显示化学式.
        /// </summary>
        public string FormulaText { get; init; } = string.Empty;

        /// <summary>
        ///     普通化学式, 用于排序与搜索.
        /// </summary>
        public string PlainFormula { get; init; } = string.Empty;

        /// <summary>
        ///     名称.
        /// </summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>
        ///     是否为沉淀.
        /// </summary>
        public bool IsSolid { get; init; }

        /// <summary>
        ///     摩尔浓度, 单位 mol/L.
        /// </summary>
        public double Concentration { get; init; }

        /// <summary>
        ///     质量分数.
        /// </summary>
        public double MassFraction { get; init; } = double.NaN;

        /// <summary>
        ///     摩尔数, 单位 mol.
        /// </summary>
        public double Amount { get; init; }

        /// <summary>
        ///     质量, 单位 g.
        /// </summary>
        public double Mass { get; init; }

        /// <summary>
        ///     浓度条比例 0 到 1.
        /// </summary>
        public double BarRatio { get; set; }

        /// <summary>
        ///     获取指定列的显示文本.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <returns>
        ///     显示文本.
        /// </returns>
        public string GetCellText(ConcentrationColumnKind kind)
        {
            return kind switch
            {
                ConcentrationColumnKind.Formula => FormulaText,
                ConcentrationColumnKind.Name => Name,
                ConcentrationColumnKind.MolarConcentration => NumberFormatter.Format(Concentration),
                ConcentrationColumnKind.MassFraction => IsSolid || double.IsNaN(MassFraction) ? "—" : NumberFormatter.FormatPercent(MassFraction),
                ConcentrationColumnKind.MoleAmount => NumberFormatter.Format(Amount),
                ConcentrationColumnKind.Mass => NumberFormatter.Format(Mass),
                _ => string.Empty
            };
        }

        /// <summary>
        ///     获取排序数值, 非数值列返回 NaN.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <returns>
        ///     排序值.
        /// </returns>
        public double GetSortValue(ConcentrationColumnKind kind)
        {
            return kind switch
            {
                ConcentrationColumnKind.MolarConcentration => Concentration,
                ConcentrationColumnKind.MassFraction => IsSolid ? double.NaN : MassFraction,
                ConcentrationColumnKind.MoleAmount => Amount,
                ConcentrationColumnKind.Mass => Mass,
                _ => double.NaN
            };
        }
    }
}
