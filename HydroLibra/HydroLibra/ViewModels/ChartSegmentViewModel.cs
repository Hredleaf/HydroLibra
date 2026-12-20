using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using HydroLibra.Chemistry;
using HydroLibra.Operations;
using HydroLibra.Services;
using HydroLibra.Simulation;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     时间线片段编辑视图模型: 滴加段或暂停段, 含速率 / 浓度 / 时长单位选择.
    /// </summary>
    public sealed class ChartSegmentViewModel : ViewModelBase
    {
        /// <summary>
        ///     物质的量模式速率单位.
        /// </summary>
        public static readonly string[] AmountRateUnits = { "mmol·s⁻¹", "mol·s⁻¹", "μmol·s⁻¹" };

        /// <summary>
        ///     溶液模式速率单位.
        /// </summary>
        public static readonly string[] SolutionRateUnits = { "mL·s⁻¹", "L·s⁻¹" };

        /// <summary>
        ///     浓度单位.
        /// </summary>
        public static readonly string[] ConcentrationUnits = { "mol·L⁻¹", "mmol·L⁻¹" };

        private readonly ChemicalCatalog catalog;
        private readonly Action changeCallback;
        private NeutralSubstance? substance;
        private OperationMode mode;
        private string rateText;
        private string rateUnit;
        private string concentrationText = "0.100";
        private string concentrationUnit = "mol·L⁻¹";
        private string durationText;
        private string formulaText = "暂停";
        private string kindLabel = "暂停段";

        /// <summary>
        ///     构造时间线片段.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="substance">
        ///     滴加物质; 暂停段为 null.
        /// </param>
        /// <param name="mode">
        ///     计量模式.
        /// </param>
        /// <param name="rateText">
        ///     速率文本.
        /// </param>
        /// <param name="rateUnit">
        ///     速率单位.
        /// </param>
        /// <param name="concentrationText">
        ///     溶液浓度文本.
        /// </param>
        /// <param name="concentrationUnit">
        ///     溶液浓度单位.
        /// </param>
        /// <param name="durationText">
        ///     时长文本.
        /// </param>
        /// <param name="onChanged">
        ///     变更回调.
        /// </param>
        /// <param name="onRemove">
        ///     移除回调.
        /// </param>
        /// <param name="onPick">
        ///     选择物质回调.
        /// </param>
        public ChartSegmentViewModel
        (
            ChemicalCatalog catalog,
            NeutralSubstance? substance,
            OperationMode mode,
            string rateText,
            string rateUnit,
            string concentrationText,
            string concentrationUnit,
            string durationText,
            Action onChanged,
            Action<ChartSegmentViewModel> onRemove,
            Action<ChartSegmentViewModel> onPick
        )
        {
            this.catalog = catalog;
            this.substance = substance;
            this.mode = mode;
            this.rateText = rateText;
            this.rateUnit = rateUnit;
            this.concentrationText = concentrationText;
            this.concentrationUnit = concentrationUnit;
            this.durationText = durationText;
            changeCallback = onChanged;
            RemoveCommand = new RelayCommand(() => onRemove(this));
            PickCommand = new RelayCommand(() => onPick(this));
            SetAmountModeCommand = new RelayCommand(() => SetMode(OperationMode.Amount));
            SetSolutionModeCommand = new RelayCommand(() =>
            {
                if (CanUseSolutionMode)
                {
                    SetMode(OperationMode.Solution);
                }
            });
            UpdateSubstanceTexts();
        }

        /// <summary>
        ///     序号, 从 1 开始.
        /// </summary>
        public int Index { get; private set; }

        /// <summary>
        ///     更新序号.
        /// </summary>
        /// <param name="newIndex">
        ///     新序号.
        /// </param>
        public void UpdateIndex(int newIndex)
        {
            if (Index == newIndex)
            {
                return;
            }

            Index = newIndex;
            OnPropertyChanged(nameof(Index));
            OnPropertyChanged(nameof(Title));
        }

        /// <summary>
        ///     显示标题.
        /// </summary>
        public string Title => "段 " + Index.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        ///     是否为暂停段.
        /// </summary>
        public bool IsPause => substance == null;

        /// <summary>
        ///     是否滴加段.
        /// </summary>
        public bool IsDose => substance != null;

        /// <summary>
        ///     滴加物质.
        /// </summary>
        public NeutralSubstance? Substance => substance;

        /// <summary>
        ///     计量模式.
        /// </summary>
        public OperationMode Mode => mode;

        /// <summary>
        ///     是否物质的量模式.
        /// </summary>
        public bool IsAmountMode => IsDose && mode == OperationMode.Amount;

        /// <summary>
        ///     是否溶液模式.
        /// </summary>
        public bool IsSolutionMode => IsDose && mode == OperationMode.Solution;

        /// <summary>
        ///     是否可使用溶液模式.
        /// </summary>
        public bool CanUseSolutionMode => substance != null && !substance.IsWater;

        /// <summary>
        ///     显示化学式.
        /// </summary>
        public string FormulaText => formulaText;

        /// <summary>
        ///     时间线卡片显示内容: 滴加物质及是否为溶液.
        /// </summary>
        public string DoseContentText => substance == null
            ? "暂停"
            : ChemicalTextFormatter.FormatFormula(substance.Formula) + (mode == OperationMode.Solution ? " (溶液)" : string.Empty);

        /// <summary>
        ///     只读摘要文本.
        /// </summary>
        public string SummaryText
        {
            get
            {
                if (substance == null)
                {
                    return durationText + " s";
                }

                if (mode == OperationMode.Solution)
                {
                    return rateText + " " + rateUnit + " · " + concentrationText + " " + concentrationUnit + " · " + durationText + " s";
                }

                return rateText + " " + rateUnit + " · " + durationText + " s";
            }
        }

        /// <summary>
        ///     酸 / 碱 / 盐 / 水标签.
        /// </summary>
        public string KindLabel => kindLabel;

        /// <summary>
        ///     当前模式下的速率单位选项.
        /// </summary>
        public IReadOnlyList<string> RateUnitOptions => mode == OperationMode.Solution ? SolutionRateUnits : AmountRateUnits;

        /// <summary>
        ///     浓度单位选项.
        /// </summary>
        public IReadOnlyList<string> ConcentrationUnitOptions => ConcentrationUnits;

        /// <summary>
        ///     更换滴加物质.
        /// </summary>
        /// <param name="next">
        ///     新物质.
        /// </param>
        public void SetSubstance(NeutralSubstance next)
        {
            if (substance == null || substance.Key == next.Key)
            {
                return;
            }

            substance = next;
            if (next.IsWater && mode == OperationMode.Solution)
            {
                mode = OperationMode.Amount;
                rateUnit = AmountRateUnits[0];
                OnPropertyChanged(nameof(Mode));
                OnPropertyChanged(nameof(RateUnitOptions));
                OnPropertyChanged(nameof(IsAmountMode));
                OnPropertyChanged(nameof(IsSolutionMode));
            }

            UpdateSubstanceTexts();
            changeCallback();
        }

        /// <summary>
        ///     速率文本.
        /// </summary>
        public string RateText
        {
            get => rateText;
            set
            {
                if (SetProperty(ref rateText, value))
                {
                    OnPropertyChanged(nameof(SummaryText));
                    changeCallback();
                }
            }
        }

        /// <summary>
        ///     速率单位.
        /// </summary>
        public string RateUnit
        {
            get => rateUnit;
            set
            {
                if (string.IsNullOrEmpty(value) || SetProperty(ref rateUnit, value) == false)
                {
                    return;
                }

                OnPropertyChanged(nameof(SummaryText));
                changeCallback();
            }
        }

        /// <summary>
        ///     浓度文本.
        /// </summary>
        public string ConcentrationText
        {
            get => concentrationText;
            set
            {
                if (SetProperty(ref concentrationText, value))
                {
                    OnPropertyChanged(nameof(SummaryText));
                    changeCallback();
                }
            }
        }

        /// <summary>
        ///     浓度单位.
        /// </summary>
        public string ConcentrationUnit
        {
            get => concentrationUnit;
            set
            {
                if (string.IsNullOrEmpty(value) || !SetProperty(ref concentrationUnit, value))
                {
                    return;
                }

                OnPropertyChanged(nameof(SummaryText));
                changeCallback();
            }
        }

        /// <summary>
        ///     时长文本, 单位 s.
        /// </summary>
        public string DurationText
        {
            get => durationText;
            set
            {
                if (SetProperty(ref durationText, value))
                {
                    OnPropertyChanged(nameof(SummaryText));
                    changeCallback();
                }
            }
        }

        /// <summary>
        ///     移除命令.
        /// </summary>
        public ICommand RemoveCommand { get; }

        /// <summary>
        ///     更换物质命令.
        /// </summary>
        public ICommand PickCommand { get; }

        /// <summary>
        ///     切换物质的量模式命令.
        /// </summary>
        public ICommand SetAmountModeCommand { get; }

        /// <summary>
        ///     切换溶液模式命令.
        /// </summary>
        public ICommand SetSolutionModeCommand { get; }

        /// <summary>
        ///     生成对应的核心模拟片段.
        /// </summary>
        /// <param name="segment">
        ///     生成的模拟片段.
        /// </param>
        /// <param name="error">
        ///     错误信息.
        /// </param>
        /// <returns>
        ///     是否成功.
        /// </returns>
        public bool TryBuildSegment(out SimulationSegment? segment, out string error)
        {
            segment = null;
            error = string.Empty;
            if (!NumberFormatter.TryParse(durationText, out double duration) || !double.IsFinite(duration) || duration <= 0)
            {
                error = "第 " + Index.ToString(CultureInfo.InvariantCulture) + " 段时长必须为有限正数.";
                return false;
            }

            NeutralSubstance? current = substance;
            if (current == null)
            {
                segment = SimulationSegment.Pause(duration);
                return true;
            }

            if (!NumberFormatter.TryParse(rateText, out double rate) || !double.IsFinite(rate) || rate < 0)
            {
                error = "第 " + Index.ToString(CultureInfo.InvariantCulture) + " 段速率必须为有限非负数.";
                return false;
            }

            if (mode == OperationMode.Amount)
            {
                double molesPerSecond = rate * AmountRateScale(rateUnit);
                if (!double.IsFinite(molesPerSecond) || molesPerSecond < 0)
                {
                    error = "第 " + Index.ToString(CultureInfo.InvariantCulture) + " 段速率无效.";
                    return false;
                }

                segment = SimulationSegment.DoseAmount(current, molesPerSecond, duration);
                return true;
            }

            if (current.IsWater)
            {
                error = "水仅支持物质的量模式，请切换计量模式.";
                return false;
            }

            if (!NumberFormatter.TryParse(concentrationText, out double concentration) || !double.IsFinite(concentration) || concentration < 0)
            {
                error = "第 " + Index.ToString(CultureInfo.InvariantCulture) + " 段浓度无效.";
                return false;
            }

            double volumeRate = rate * VolumeRateScale(rateUnit);
            double concentrationMolesPerLiter = concentration * ConcentrationScale(concentrationUnit);
            if (!double.IsFinite(volumeRate) || volumeRate < 0 || !double.IsFinite(concentrationMolesPerLiter) || concentrationMolesPerLiter < 0)
            {
                error = "第 " + Index.ToString(CultureInfo.InvariantCulture) + " 段溶液参数无效.";
                return false;
            }

            segment = SimulationSegment.DoseSolution(current, volumeRate, concentrationMolesPerLiter, duration);
            return true;
        }

        /// <summary>
        ///     复制为新的片段实例.
        /// </summary>
        /// <param name="onChanged">
        ///     变更回调.
        /// </param>
        /// <param name="onRemove">
        ///     移除回调.
        /// </param>
        /// <param name="onPick">
        ///     选择物质回调.
        /// </param>
        /// <returns>
        ///     新片段.
        /// </returns>
        public ChartSegmentViewModel Clone(Action onChanged, Action<ChartSegmentViewModel> onRemove, Action<ChartSegmentViewModel> onPick)
        {
            ChartSegmentViewModel copy = new ChartSegmentViewModel
            (
                catalog,
                substance,
                mode,
                rateText,
                rateUnit,
                concentrationText,
                concentrationUnit,
                durationText,
                onChanged,
                onRemove,
                onPick
            );
            return copy;
        }

        /// <summary>
        ///     生成用于缓存键的签名片段.
        /// </summary>
        /// <returns>
        ///     签名文本.
        /// </returns>
        public string BuildSignaturePart()
        {
            if (substance == null)
            {
                return "P:" + durationText;
            }

            string rate = NumberFormatter.TryParse(rateText, out double rateValue)
                ? (rateValue * (mode == OperationMode.Solution ? VolumeRateScale(rateUnit) : AmountRateScale(rateUnit))).ToString("R", CultureInfo.InvariantCulture)
                : "invalid";
            string concentration = NumberFormatter.TryParse(concentrationText, out double concentrationValue)
                ? (concentrationValue * ConcentrationScale(concentrationUnit)).ToString("R", CultureInfo.InvariantCulture)
                : "invalid";
            return "D:" + substance.Key + ":" + (mode == OperationMode.Solution ? "S" : "A") + ":" + rate + ":" + concentration + ":" + durationText;
        }

        private static double AmountRateScale(string unit)
        {
            return unit switch
            {
                "mol·s⁻¹" => 1.0,
                "μmol·s⁻¹" => 1e-6,
                _ => 1e-3
            };
        }

        private static double VolumeRateScale(string unit)
        {
            return unit == "L·s⁻¹" ? 1.0 : 1e-3;
        }

        private static double ConcentrationScale(string unit)
        {
            return unit == "mmol·L⁻¹" ? 1e-3 : 1.0;
        }

        private void SetMode(OperationMode next)
        {
            if (mode == next || IsPause)
            {
                return;
            }

            OperationMode previousMode = mode;
            string previousUnit = rateUnit;
            double concentration = 0;
            bool hasConcentration = NumberFormatter.TryParse(concentrationText, out double parsedConcentration) &&
                                    double.IsFinite(parsedConcentration) &&
                                    parsedConcentration >= 0;
            if (hasConcentration)
            {
                concentration = parsedConcentration * ConcentrationScale(concentrationUnit);
            }

            bool hasRate = NumberFormatter.TryParse(rateText, out double rateValue) && double.IsFinite(rateValue) && rateValue >= 0;
            mode = next;
            if (next == OperationMode.Solution)
            {
                rateUnit = SolutionRateUnits[0];
                if (hasRate && hasConcentration && concentration > 0)
                {
                    double molesPerSecond = rateValue * AmountRateScale(previousUnit);
                    double millilitersPerSecond = molesPerSecond / concentration * 1000.0;
                    if (double.IsFinite(millilitersPerSecond) && millilitersPerSecond >= 0)
                    {
                        rateText = millilitersPerSecond.ToString("G4", CultureInfo.InvariantCulture);
                    }
                }
            }
            else
            {
                rateUnit = AmountRateUnits[0];
                if (hasRate && hasConcentration)
                {
                    double litersPerSecond = previousMode == OperationMode.Solution ? rateValue * VolumeRateScale(previousUnit) : 0;
                    double millimolesPerSecond = litersPerSecond * concentration * 1000.0;
                    if (double.IsFinite(millimolesPerSecond) && millimolesPerSecond >= 0)
                    {
                        rateText = millimolesPerSecond.ToString("G4", CultureInfo.InvariantCulture);
                    }
                }
            }

            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(RateUnitOptions));
            OnPropertyChanged(nameof(IsAmountMode));
            OnPropertyChanged(nameof(IsSolutionMode));
            OnPropertyChanged(nameof(RateUnit));
            OnPropertyChanged(nameof(RateText));
            OnPropertyChanged(nameof(DoseContentText));
            OnPropertyChanged(nameof(SummaryText));
            changeCallback();
        }

        private void UpdateSubstanceTexts()
        {
            if (substance != null)
            {
                formulaText = ChemicalTextFormatter.FormatFormula(substance.Formula);
                kindLabel = ChemicalTextFormatter.GetSubstanceKindLabel(substance, catalog);
            }
            else
            {
                formulaText = "暂停";
                kindLabel = "暂停段";
            }

            OnPropertyChanged(nameof(Substance));
            OnPropertyChanged(nameof(FormulaText));
            OnPropertyChanged(nameof(KindLabel));
            OnPropertyChanged(nameof(IsPause));
            OnPropertyChanged(nameof(IsDose));
            OnPropertyChanged(nameof(IsAmountMode));
            OnPropertyChanged(nameof(IsSolutionMode));
            OnPropertyChanged(nameof(CanUseSolutionMode));
            OnPropertyChanged(nameof(RateUnitOptions));
            OnPropertyChanged(nameof(Title));
            OnPropertyChanged(nameof(DoseContentText));
            OnPropertyChanged(nameof(SummaryText));
        }
    }
}
