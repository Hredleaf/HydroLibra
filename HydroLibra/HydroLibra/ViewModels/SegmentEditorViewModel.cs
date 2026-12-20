using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using HydroLibra.Chemistry;
using HydroLibra.Operations;
using HydroLibra.Services;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     时间线片段草稿.
    /// </summary>
    /// <param name="Substance">
    ///     滴加物质; 暂停段为 null.
    /// </param>
    /// <param name="Mode">
    ///     计量模式.
    /// </param>
    /// <param name="RateText">
    ///     速率文本.
    /// </param>
    /// <param name="RateUnit">
    ///     速率单位.
    /// </param>
    /// <param name="ConcentrationText">
    ///     溶液浓度文本.
    /// </param>
    /// <param name="ConcentrationUnit">
    ///     溶液浓度单位.
    /// </param>
    /// <param name="DurationText">
    ///     时长文本.
    /// </param>
    public sealed record SegmentDraft
    (
        NeutralSubstance? Substance,
        OperationMode Mode,
        string RateText,
        string RateUnit,
        string ConcentrationText,
        string ConcentrationUnit,
        string DurationText
    );

    /// <summary>
    ///     时间线片段编辑弹框视图模型: 固定片段类型, 填写物质 / 速率 / 浓度 / 时长.
    /// </summary>
    public sealed class SegmentEditorViewModel : ViewModelBase
    {
        private readonly ChemicalCatalog catalog;
        private Action<SegmentDraft>? onConfirm;
        private bool isOpen;
        private bool isDoseMode;
        private bool isSolutionMode;
        private bool isPauseMode;
        private string editorTitle = string.Empty;
        private IonOptionViewModel? selectedCation;
        private IonOptionViewModel? selectedAnion;
        private NeutralSubstance? substance;
        private string pairFormulaText = "—";
        private string pairKindText = "—";
        private string rateText = "0.5";
        private string selectedRateUnit = ChartSegmentViewModel.AmountRateUnits[0];
        private string concentrationText = "0.100";
        private string selectedConcentrationUnit = ChartSegmentViewModel.ConcentrationUnits[0];
        private string durationText = "100";
        private string errorText = string.Empty;

        /// <summary>
        ///     构造片段编辑弹框视图模型.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        public SegmentEditorViewModel(ChemicalCatalog catalog)
        {
            this.catalog = catalog;
            Cations = IonOptionViewModel.CreateCations(catalog);
            Anions = IonOptionViewModel.CreateAnions(catalog);
            ConfirmCommand = new RelayCommand(Confirm);
            CancelCommand = new RelayCommand(Close);
        }

        /// <summary>
        ///     是否打开.
        /// </summary>
        public bool IsOpen
        {
            get => isOpen;
            private set => SetProperty(ref isOpen, value);
        }

        /// <summary>
        ///     是否为滴加段编辑.
        /// </summary>
        public bool IsDoseMode
        {
            get => isDoseMode;
            private set
            {
                if (SetProperty(ref isDoseMode, value))
                {
                    OnPropertyChanged(nameof(IsSolutionMode));
                    OnPropertyChanged(nameof(IsPauseMode));
                }
            }
        }

        /// <summary>
        ///     是否为溶液滴加段.
        /// </summary>
        public bool IsSolutionMode
        {
            get => isSolutionMode;
            private set
            {
                if (SetProperty(ref isSolutionMode, value))
                {
                    OnPropertyChanged(nameof(IsPauseMode));
                    OnPropertyChanged(nameof(RateUnitOptions));
                }
            }
        }

        /// <summary>
        ///     是否为暂停段.
        /// </summary>
        public bool IsPauseMode
        {
            get => isPauseMode;
            private set
            {
                if (SetProperty(ref isPauseMode, value))
                {
                    OnPropertyChanged(nameof(IsDoseMode));
                    OnPropertyChanged(nameof(IsSolutionMode));
                }
            }
        }

        /// <summary>
        ///     弹框标题.
        /// </summary>
        public string EditorTitle
        {
            get => editorTitle;
            private set => SetProperty(ref editorTitle, value);
        }

        /// <summary>
        ///     阳离子选项.
        /// </summary>
        public IReadOnlyList<IonOptionViewModel> Cations { get; }

        /// <summary>
        ///     阴离子选项.
        /// </summary>
        public IReadOnlyList<IonOptionViewModel> Anions { get; }

        /// <summary>
        ///     选中阳离子.
        /// </summary>
        public IonOptionViewModel? SelectedCation
        {
            get => selectedCation;
            set
            {
                if (SetProperty(ref selectedCation, value))
                {
                    UpdatePreview();
                }
            }
        }

        /// <summary>
        ///     选中阴离子.
        /// </summary>
        public IonOptionViewModel? SelectedAnion
        {
            get => selectedAnion;
            set
            {
                if (SetProperty(ref selectedAnion, value))
                {
                    UpdatePreview();
                }
            }
        }

        /// <summary>
        ///     配对化学式.
        /// </summary>
        public string PairFormulaText
        {
            get => pairFormulaText;
            private set => SetProperty(ref pairFormulaText, value);
        }

        /// <summary>
        ///     配对类别标签.
        /// </summary>
        public string PairKindText
        {
            get => pairKindText;
            private set
            {
                if (SetProperty(ref pairKindText, value))
                {
                    OnPropertyChanged(nameof(IsAcidTag));
                    OnPropertyChanged(nameof(IsBaseTag));
                    OnPropertyChanged(nameof(IsWaterTag));
                }
            }
        }

        /// <summary>
        ///     是否酸标签.
        /// </summary>
        public bool IsAcidTag => pairKindText == "酸";

        /// <summary>
        ///     是否碱标签.
        /// </summary>
        public bool IsBaseTag => pairKindText == "碱";

        /// <summary>
        ///     是否水标签.
        /// </summary>
        public bool IsWaterTag => pairKindText == "水";

        /// <summary>
        ///     速率文本.
        /// </summary>
        public string RateText
        {
            get => rateText;
            set => SetProperty(ref rateText, value ?? string.Empty);
        }

        /// <summary>
        ///     速率单位选项.
        /// </summary>
        public IReadOnlyList<string> RateUnitOptions => isSolutionMode
            ? ChartSegmentViewModel.SolutionRateUnits
            : ChartSegmentViewModel.AmountRateUnits;

        /// <summary>
        ///     选中速率单位.
        /// </summary>
        public string SelectedRateUnit
        {
            get => selectedRateUnit;
            set
            {
                if (!string.IsNullOrEmpty(value))
                {
                    SetProperty(ref selectedRateUnit, value);
                }
            }
        }

        /// <summary>
        ///     溶液浓度文本.
        /// </summary>
        public string ConcentrationText
        {
            get => concentrationText;
            set => SetProperty(ref concentrationText, value ?? string.Empty);
        }

        /// <summary>
        ///     浓度单位选项.
        /// </summary>
        public IReadOnlyList<string> ConcentrationUnitOptions => ChartSegmentViewModel.ConcentrationUnits;

        /// <summary>
        ///     选中浓度单位.
        /// </summary>
        public string SelectedConcentrationUnit
        {
            get => selectedConcentrationUnit;
            set
            {
                if (!string.IsNullOrEmpty(value))
                {
                    SetProperty(ref selectedConcentrationUnit, value);
                }
            }
        }

        /// <summary>
        ///     时长文本.
        /// </summary>
        public string DurationText
        {
            get => durationText;
            set => SetProperty(ref durationText, value ?? string.Empty);
        }

        /// <summary>
        ///     错误文本.
        /// </summary>
        public string ErrorText
        {
            get => errorText;
            private set
            {
                if (SetProperty(ref errorText, value))
                {
                    OnPropertyChanged(nameof(HasError));
                }
            }
        }

        /// <summary>
        ///     是否有错误.
        /// </summary>
        public bool HasError => !string.IsNullOrEmpty(errorText);

        /// <summary>
        ///     确认命令.
        /// </summary>
        public ICommand ConfirmCommand { get; }

        /// <summary>
        ///     取消命令.
        /// </summary>
        public ICommand CancelCommand { get; }

        /// <summary>
        ///     打开滴加段编辑框.
        /// </summary>
        /// <param name="solutionMode">
        ///     是否为溶液滴加.
        /// </param>
        /// <param name="initialSubstance">
        ///     初始物质.
        /// </param>
        /// <param name="callback">
        ///     确认回调.
        /// </param>
        public void OpenDose(bool solutionMode, NeutralSubstance? initialSubstance, Action<SegmentDraft> callback)
        {
            onConfirm = callback;
            IsPauseMode = false;
            IsDoseMode = true;
            IsSolutionMode = solutionMode;
            EditorTitle = solutionMode ? "添加滴加溶液段" : "添加滴加段";
            RateText = solutionMode ? "1.0" : "0.5";
            selectedRateUnit = solutionMode
                ? ChartSegmentViewModel.SolutionRateUnits[0]
                : ChartSegmentViewModel.AmountRateUnits[0];
            ConcentrationText = "0.100";
            SelectedConcentrationUnit = ChartSegmentViewModel.ConcentrationUnits[0];
            DurationText = "100";
            IonOptionViewModel? cation = null;
            IonOptionViewModel? anion = null;
            if (initialSubstance != null)
            {
                foreach (IonOptionViewModel option in Cations)
                {
                    if (option.SpeciesId == initialSubstance.CationSpeciesId)
                    {
                        cation = option;
                        break;
                    }
                }

                foreach (IonOptionViewModel option in Anions)
                {
                    if (option.SpeciesId == initialSubstance.AnionSpeciesId)
                    {
                        anion = option;
                        break;
                    }
                }
            }

            if (cation == null || anion == null)
            {
                (cation, anion) = IonOptionViewModel.FindDefaultPair(catalog, Cations, Anions);
            }

            selectedCation = cation;
            selectedAnion = anion;
            OnPropertyChanged(nameof(SelectedCation));
            OnPropertyChanged(nameof(SelectedAnion));
            OnPropertyChanged(nameof(RateUnitOptions));
            OnPropertyChanged(nameof(SelectedRateUnit));
            UpdatePreview();
            ErrorText = string.Empty;
            IsOpen = true;
        }

        /// <summary>
        ///     打开暂停段编辑框.
        /// </summary>
        /// <param name="callback">
        ///     确认回调.
        /// </param>
        public void OpenPause(Action<SegmentDraft> callback)
        {
            onConfirm = callback;
            IsDoseMode = false;
            IsPauseMode = true;
            IsSolutionMode = false;
            EditorTitle = "添加暂停段";
            DurationText = "10";
            ErrorText = string.Empty;
            IsOpen = true;
        }

        /// <summary>
        ///     关闭编辑框.
        /// </summary>
        public void Close()
        {
            IsOpen = false;
            onConfirm = null;
        }

        private void UpdatePreview()
        {
            substance = null;
            if (selectedCation != null && selectedAnion != null)
            {
                try
                {
                    substance = catalog.CreateNeutralSubstance(selectedCation.SpeciesId, selectedAnion.SpeciesId);
                }
                catch (Exception)
                {
                    substance = null;
                }
            }

            if (substance == null)
            {
                PairFormulaText = "—";
                PairKindText = "—";
            }
            else
            {
                PairFormulaText = ChemicalTextFormatter.FormatFormula(substance.Formula);
                PairKindText = ChemicalTextFormatter.GetSubstanceKindLabel(substance, catalog);
            }
        }

        private void Confirm()
        {
            if (!NumberFormatter.TryParse(durationText, out double duration) || !double.IsFinite(duration) || duration <= 0)
            {
                ErrorText = "时长必须为有限正数";
                return;
            }

            if (isPauseMode)
            {
                Action<SegmentDraft>? pauseCallback = onConfirm;
                SegmentDraft pauseDraft = new SegmentDraft(null, OperationMode.Amount, "0", ChartSegmentViewModel.AmountRateUnits[0], string.Empty, ChartSegmentViewModel.ConcentrationUnits[0], durationText);
                Close();
                pauseCallback?.Invoke(pauseDraft);
                return;
            }

            if (substance == null)
            {
                ErrorText = "请选择有效的阴阳离子";
                return;
            }

            if (!NumberFormatter.TryParse(rateText, out double rate) || !double.IsFinite(rate) || rate < 0)
            {
                ErrorText = "速率必须为有限非负数";
                return;
            }

            if (isSolutionMode)
            {
                if (!NumberFormatter.TryParse(concentrationText, out double concentration) || !double.IsFinite(concentration) || concentration < 0)
                {
                    ErrorText = "浓度必须为有限非负数";
                    return;
                }
            }

            Action<SegmentDraft>? callback = onConfirm;
            SegmentDraft draft = new SegmentDraft
            (
                substance,
                isSolutionMode ? OperationMode.Solution : OperationMode.Amount,
                rateText,
                selectedRateUnit,
                concentrationText,
                selectedConcentrationUnit,
                durationText
            );
            Close();
            callback?.Invoke(draft);
        }
    }
}
