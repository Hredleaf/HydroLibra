using System;
using System.Windows.Input;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using HydroLibra.Services;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     曲线添加候选物种.
    /// </summary>
    public sealed class ChartSpeciesChoiceViewModel
    {
        /// <summary>
        ///     构造候选物种.
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <param name="formulaText">
        ///     格式化化学式.
        /// </param>
        /// <param name="name">
        ///     中文名称.
        /// </param>
        /// <param name="phaseTag">
        ///     相态标签.
        /// </param>
        /// <param name="isSolid">
        ///     是否固相.
        /// </param>
        /// <param name="searchText">
        ///     搜索文本.
        /// </param>
        /// <param name="onAdd">
        ///     添加回调.
        /// </param>
        public ChartSpeciesChoiceViewModel
        (
            int speciesId,
            string formulaText,
            string name,
            string phaseTag,
            bool isSolid,
            string searchText,
            Action<ChartSpeciesChoiceViewModel> onAdd
        )
        {
            SpeciesId = speciesId;
            FormulaText = formulaText;
            Name = name;
            PhaseTag = phaseTag;
            IsSolid = isSolid;
            SearchText = searchText;
            ColorBrush = SpeciesColorPalette.GetBrush(speciesId);
            AddCommand = new RelayCommand(() => onAdd(this));
        }

        /// <summary>
        ///     物种索引.
        /// </summary>
        public int SpeciesId { get; }

        /// <summary>
        ///     格式化化学式.
        /// </summary>
        public string FormulaText { get; }

        /// <summary>
        ///     中文名称.
        /// </summary>
        public string Name { get; }

        /// <summary>
        ///     相态标签.
        /// </summary>
        public string PhaseTag { get; }

        /// <summary>
        ///     是否固相.
        /// </summary>
        public bool IsSolid { get; }

        /// <summary>
        ///     该物种的稳定颜色画刷.
        /// </summary>
        public IBrush ColorBrush { get; }

        /// <summary>
        ///     搜索文本.
        /// </summary>
        public string SearchText { get; }

        /// <summary>
        ///     添加命令.
        /// </summary>
        public ICommand AddCommand { get; }
    }
}
