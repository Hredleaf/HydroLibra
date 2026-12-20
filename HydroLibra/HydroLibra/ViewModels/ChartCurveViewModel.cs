using System;
using System.Windows.Input;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using HydroLibra.Services;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     图表曲线项: 颜色取粒子 16 色板, 同图表内自动避开重复颜色.
    /// </summary>
    public sealed class ChartCurveViewModel : ViewModelBase
    {
        /// <summary>
        ///     构造曲线项.
        /// </summary>
        /// <param name="speciesId">
        ///     物种索引.
        /// </param>
        /// <param name="formulaText">
        ///     显示化学式.
        /// </param>
        /// <param name="name">
        ///     物种名称.
        /// </param>
        /// <param name="slot">
        ///     线型槽位.
        /// </param>
        /// <param name="fallbackColorIndex">
        ///     与已有曲线撞色时使用的备用色板索引; -1 表示使用物种属性配色.
        /// </param>
        /// <param name="isSolid">
        ///     是否为固相.
        /// </param>
        /// <param name="onRemove">
        ///     移除回调.
        /// </param>
        public ChartCurveViewModel
        (
            int speciesId,
            string formulaText,
            string name,
            int slot,
            int fallbackColorIndex,
            bool isSolid,
            Action<ChartCurveViewModel> onRemove
        )
        {
            SpeciesId = speciesId;
            FormulaText = formulaText;
            Name = name;
            Slot = slot;
            ColorIndex = fallbackColorIndex;
            if (fallbackColorIndex >= 0)
            {
                ColorHex = SpeciesColorPalette.HexAt(fallbackColorIndex);
                Brush = SpeciesColorPalette.BrushAt(fallbackColorIndex);
            }
            else
            {
                ColorHex = SpeciesColorPalette.GetHex(speciesId);
                Brush = SpeciesColorPalette.GetBrush(speciesId);
            }

            IsSolid = isSolid;
            RemoveCommand = new RelayCommand(() => onRemove(this));
        }

        /// <summary>
        ///     物种索引.
        /// </summary>
        public int SpeciesId { get; }

        /// <summary>
        ///     显示化学式.
        /// </summary>
        public string FormulaText { get; }

        /// <summary>
        ///     物种名称.
        /// </summary>
        public string Name { get; }

        /// <summary>
        ///     线型槽位.
        /// </summary>
        public int Slot { get; }

        /// <summary>
        ///     撞色时使用的备用色板索引; -1 表示物种属性配色.
        /// </summary>
        public int ColorIndex { get; }

        /// <summary>
        ///     颜色十六进制.
        /// </summary>
        public string ColorHex { get; }

        /// <summary>
        ///     曲线画刷.
        /// </summary>
        public IBrush Brush { get; }

        /// <summary>
        ///     是否固相.
        /// </summary>
        public bool IsSolid { get; }

        /// <summary>
        ///     移除命令.
        /// </summary>
        public ICommand RemoveCommand { get; }
    }
}
