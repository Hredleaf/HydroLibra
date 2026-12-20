using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using HydroLibra.Chemistry;
using HydroLibra.Models;
using HydroLibra.Operations;
using HydroLibra.Services;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     操作面板视图模型: 固定宽离子下拉、配对预览与相关常数、计量单位、单次与长按操作.
    /// </summary>
    public sealed class OperationPanelViewModel : PanelViewModelBase
    {
        private readonly ChemicalCatalog catalog;
        private readonly SolutionComputeService service;
        private readonly MainWindowViewModel main;
        private readonly SubstancePropertyService propertyService;
        private readonly DispatcherTimer holdTimer;
        private readonly Stopwatch holdWatch = new Stopwatch();
        private readonly Queue<PendingOperation> pendingOperations = new Queue<PendingOperation>();
        private IonOptionViewModel? selectedCation;
        private IonOptionViewModel? selectedAnion;
        private NeutralSubstance? currentSubstance;
        private string pairFormulaText = "—";
        private string pairNameText = "—";
        private string pairKindText = "—";
        private string pairMolarMassText = "—";
        private bool isAmountMode = true;
        private string amountValueText = "5.00";
        private string selectedAmountUnit = "mmol";
        private string solutionVolumeText = "10.0";
        private string selectedSolutionVolumeUnit = "mL";
        private string concentrationText = "0.100";
        private string selectedConcentrationUnit = "mol·L⁻¹";
        private string holdRateText = "2.0";
        private string selectedHoldRateUnit = "mmol·s⁻¹";
        private string feedbackText = string.Empty;
        private bool isFeedbackError;
        private bool isHolding;
        private bool holdingDose;
        private bool holdingRemove;
        private bool holdFirstTick;
        private double holdLastSeconds;
        private double holdAccumulated;
        private Guid? holdSolutionId;
        private bool holdIsDose;
        private NeutralSubstance? holdSubstance;
        private OperationMode holdMode;

        /// <summary>
        ///     构造操作面板视图模型.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="service">
        ///     后台计算服务.
        /// </param>
        /// <param name="main">
        ///     主视图模型.
        /// </param>
        public OperationPanelViewModel(ChemicalCatalog catalog, SolutionComputeService service, MainWindowViewModel main)
        {
            this.catalog = catalog;
            this.service = service;
            this.main = main;
            Title = "操作";
            propertyService = new SubstancePropertyService(catalog);
            Cations = IonOptionViewModel.CreateCations(catalog);
            Anions = IonOptionViewModel.CreateAnions(catalog);
            SetAmountModeCommand = new RelayCommand(() => IsAmountMode = true);
            SetSolutionModeCommand = new RelayCommand(() => IsAmountMode = false);
            DoseOnceCommand = new RelayCommand(() => ExecuteOnce(false));
            RemoveOnceCommand = new RelayCommand(() => ExecuteOnce(true));
            holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            holdTimer.Tick += (_, _) => OnHoldTick();
            (IonOptionViewModel? cation, IonOptionViewModel? anion) = IonOptionViewModel.FindDefaultPair(catalog, Cations, Anions);
            selectedCation = cation;
            selectedAnion = anion;
            UpdatePairing();
        }

        /// <inheritdoc />
        public override PanelKind Kind => PanelKind.Operation;

        /// <summary>
        ///     阳离子选项.
        /// </summary>
        public IReadOnlyList<IonOptionViewModel> Cations { get; }

        /// <summary>
        ///     阴离子选项.
        /// </summary>
        public IReadOnlyList<IonOptionViewModel> Anions { get; }

        /// <summary>
        ///     物质的量单位选项.
        /// </summary>
        public string[] AmountUnitOptions { get; } = { "mmol", "mol", "μmol" };

        /// <summary>
        ///     溶液体积单位选项.
        /// </summary>
        public string[] SolutionVolumeUnitOptions { get; } = { "mL", "L" };

        /// <summary>
        ///     浓度单位选项.
        /// </summary>
        public string[] ConcentrationUnitOptions { get; } = { "mol·L⁻¹", "mmol·L⁻¹" };

        /// <summary>
        ///     物质的量模式长按速率单位选项.
        /// </summary>
        public string[] AmountRateUnitOptions { get; } = { "mmol·s⁻¹", "mol·s⁻¹", "μmol·s⁻¹" };

        /// <summary>
        ///     溶液模式长按速率单位选项.
        /// </summary>
        public string[] SolutionRateUnitOptions { get; } = { "mL·s⁻¹", "L·s⁻¹" };

        /// <summary>
        ///     配对相关常数列表.
        /// </summary>
        public ObservableCollection<SubstanceConstantInfo> Constants { get; } = new ObservableCollection<SubstanceConstantInfo>();

        /// <summary>
        ///     当前配对中性物质.
        /// </summary>
        public NeutralSubstance? CurrentSubstance => currentSubstance;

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
                    UpdatePairing();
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
                    UpdatePairing();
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
        ///     配对名称.
        /// </summary>
        public string PairNameText
        {
            get => pairNameText;
            private set => SetProperty(ref pairNameText, value);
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
        ///     配对摩尔质量文本.
        /// </summary>
        public string PairMolarMassText
        {
            get => pairMolarMassText;
            private set => SetProperty(ref pairMolarMassText, value);
        }

        /// <summary>
        ///     是否有相关常数.
        /// </summary>
        public bool HasConstants => Constants.Count > 0;

        /// <summary>
        ///     是否物质的量模式.
        /// </summary>
        public bool IsAmountMode
        {
            get => isAmountMode;
            set
            {
                bool next = value;
                if (isAmountMode == next)
                {
                    return;
                }

                ConvertHoldRate(next);
                isAmountMode = next;
                if (isAmountMode)
                {
                    selectedHoldRateUnit = AmountRateUnitOptions[0];
                }
                else
                {
                    selectedHoldRateUnit = SolutionRateUnitOptions[0];
                }

                OnPropertyChanged(nameof(IsAmountMode));
                OnPropertyChanged(nameof(IsSolutionMode));
                OnPropertyChanged(nameof(ModeHintText));
                OnPropertyChanged(nameof(HasModeHint));
                OnPropertyChanged(nameof(HoldRateUnitOptions));
                OnPropertyChanged(nameof(SelectedHoldRateUnit));
                OnPropertyChanged(nameof(HoldRateText));
                OnPropertyChanged(nameof(CanAct));
                if (!isAmountMode && currentSubstance != null && currentSubstance.IsWater)
                {
                    main.ShowNotice("水仅支持物质的量模式", true);
                }
            }
        }

        /// <summary>
        ///     是否溶液模式.
        /// </summary>
        public bool IsSolutionMode => !isAmountMode;

        /// <summary>
        ///     模式提示.
        /// </summary>
        public string ModeHintText => string.Empty;

        /// <summary>
        ///     是否显示模式提示.
        /// </summary>
        public bool HasModeHint => false;

        /// <summary>
        ///     当前配对是否可使用溶液模式.
        /// </summary>
        public bool CanUseSolutionMode => true;

        /// <summary>
        ///     物质的量输入文本.
        /// </summary>
        public string AmountValueText
        {
            get => amountValueText;
            set => SetProperty(ref amountValueText, value);
        }

        /// <summary>
        ///     物质的量单位.
        /// </summary>
        public string SelectedAmountUnit
        {
            get => selectedAmountUnit;
            set
            {
                if (!string.IsNullOrEmpty(value))
                {
                    SetProperty(ref selectedAmountUnit, value);
                }
            }
        }

        /// <summary>
        ///     溶液体积输入文本.
        /// </summary>
        public string SolutionVolumeText
        {
            get => solutionVolumeText;
            set => SetProperty(ref solutionVolumeText, value);
        }

        /// <summary>
        ///     溶液体积单位.
        /// </summary>
        public string SelectedSolutionVolumeUnit
        {
            get => selectedSolutionVolumeUnit;
            set
            {
                if (!string.IsNullOrEmpty(value))
                {
                    SetProperty(ref selectedSolutionVolumeUnit, value);
                }
            }
        }

        /// <summary>
        ///     溶液浓度输入文本.
        /// </summary>
        public string ConcentrationText
        {
            get => concentrationText;
            set => SetProperty(ref concentrationText, value);
        }

        /// <summary>
        ///     浓度单位.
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
        ///     长按速率文本.
        /// </summary>
        public string HoldRateText
        {
            get => holdRateText;
            set => SetProperty(ref holdRateText, value);
        }

        /// <summary>
        ///     长按速率单位.
        /// </summary>
        public string SelectedHoldRateUnit
        {
            get => selectedHoldRateUnit;
            set
            {
                if (!string.IsNullOrEmpty(value))
                {
                    SetProperty(ref selectedHoldRateUnit, value);
                }
            }
        }

        /// <summary>
        ///     当前模式下的长按速率单位选项.
        /// </summary>
        public string[] HoldRateUnitOptions => isAmountMode ? AmountRateUnitOptions : SolutionRateUnitOptions;

        /// <summary>
        ///     操作反馈文本.
        /// </summary>
        public string FeedbackText
        {
            get => feedbackText;
            private set
            {
                if (SetProperty(ref feedbackText, value))
                {
                    OnPropertyChanged(nameof(HasFeedback));
                }
            }
        }

        /// <summary>
        ///     是否有反馈.
        /// </summary>
        public bool HasFeedback => !string.IsNullOrEmpty(feedbackText);

        /// <summary>
        ///     反馈是否为错误.
        /// </summary>
        public bool IsFeedbackError
        {
            get => isFeedbackError;
            private set => SetProperty(ref isFeedbackError, value);
        }

        /// <summary>
        ///     是否正在按住连续操作.
        /// </summary>
        public bool IsHolding
        {
            get => isHolding;
            private set => SetProperty(ref isHolding, value);
        }

        /// <summary>
        ///     是否按住连续滴加.
        /// </summary>
        public bool IsHoldingDose
        {
            get => holdingDose;
            private set => SetProperty(ref holdingDose, value);
        }

        /// <summary>
        ///     是否按住连续移除.
        /// </summary>
        public bool IsHoldingRemove
        {
            get => holdingRemove;
            private set => SetProperty(ref holdingRemove, value);
        }

        /// <summary>
        ///     是否有可操作的溶液与配对.
        /// </summary>
        public bool CanAct => main.ActiveSolution != null && currentSubstance != null && (isAmountMode || !currentSubstance.IsWater);

        /// <summary>
        ///     是否有激活溶液.
        /// </summary>
        public bool HasActiveSolution => main.ActiveSolution != null;

        /// <summary>
        ///     当前激活溶液名称.
        /// </summary>
        public string ActiveSolutionName => main.ActiveSolution?.DisplayName ?? "无";

        /// <summary>
        ///     切换物质的量模式命令.
        /// </summary>
        public ICommand SetAmountModeCommand { get; }

        /// <summary>
        ///     切换溶液模式命令.
        /// </summary>
        public ICommand SetSolutionModeCommand { get; }

        /// <summary>
        ///     立即滴加命令.
        /// </summary>
        public ICommand DoseOnceCommand { get; }

        /// <summary>
        ///     立即移除命令.
        /// </summary>
        public ICommand RemoveOnceCommand { get; }

        /// <summary>
        ///     刷新激活溶液相关状态.
        /// </summary>
        public void RefreshPreview()
        {
            OnPropertyChanged(nameof(CanAct));
            OnPropertyChanged(nameof(HasActiveSolution));
            OnPropertyChanged(nameof(ActiveSolutionName));
        }

        /// <summary>
        ///     处理操作完成结果.
        /// </summary>
        /// <param name="solutionId">
        ///     溶液标识.
        /// </param>
        /// <param name="outcome">
        ///     操作结果.
        /// </param>
        public void HandleOperationCompleted(Guid solutionId, OperationOutcome outcome)
        {
            PendingOperation pending = pendingOperations.Count > 0
                ? pendingOperations.Dequeue()
                : new PendingOperation(false, false, "操作");
            if (outcome.IsSuccess)
            {
                IsFeedbackError = false;
                string description = pending.Description;
                if (pending.IsHold && !isHolding)
                {
                    description = description.Replace("正在按住滴加", "已滴加").Replace("正在按住移除", "已移除");
                }

                FeedbackText = description;
                if (!pending.IsHold)
                {
                    main.ShowNotice(description, false);
                }

                if (!pending.IsHold && main.ActiveSolution != null && main.ActiveSolution.Id == solutionId)
                {
                    main.ActiveSolution.MarkSolving();
                }

                return;
            }

            bool alreadyError = IsFeedbackError;
            string failureText = DescribeFailure(outcome.FailureReason);
            IsFeedbackError = true;
            FeedbackText = failureText;
            if (!pending.IsHold || !alreadyError)
            {
                main.ShowNotice(failureText, true);
            }

            if (outcome.FailureReason != OperationFailureReason.None || pending.IsHold)
            {
                StopHold();
            }
        }

        /// <summary>
        ///     开始按住连续操作.
        /// </summary>
        /// <param name="dose">
        ///     是否滴加.
        /// </param>
        public void StartHold(bool dose)
        {
            if (isHolding)
            {
                StopHold();
            }

            if (!CanAct)
            {
                SetErrorFeedback("请先选择有效的阴阳离子.");
                return;
            }

            NeutralSubstance? substance = currentSubstance;
            SolutionItemViewModel? active = main.ActiveSolution;
            if (substance == null || active == null)
            {
                SetErrorFeedback("请选择有效的阴阳离子");
                return;
            }

            if (!TryParseHoldRate(out double ratePerSecond, out string rateError))
            {
                SetErrorFeedback(rateError);
                return;
            }

            if (!isAmountMode && !TryParseSolutionConcentration(out _))
            {
                SetErrorFeedback("请输入大于 0 的数值");
                return;
            }

            holdIsDose = dose;
            holdSubstance = substance;
            holdMode = isAmountMode ? OperationMode.Amount : OperationMode.Solution;
            holdSolutionId = active.Id;
            holdFirstTick = true;
            holdLastSeconds = 0;
            holdAccumulated = 0;
            IsHolding = true;
            IsHoldingDose = dose;
            IsHoldingRemove = !dose;
            holdWatch.Restart();
            holdTimer.Start();
            if (ratePerSecond <= 0)
            {
                StopHold();
            }
        }

        /// <summary>
        ///     停止按住连续操作.
        /// </summary>
        public void StopHold()
        {
            if (holdTimer.IsEnabled)
            {
                holdTimer.Stop();
            }

            holdWatch.Reset();
            holdAccumulated = 0;
            NeutralSubstance? stoppedSubstance = holdSubstance;
            bool stoppedDose = holdIsDose;
            holdSubstance = null;
            if (isHolding)
            {
                IsHolding = false;
                IsHoldingDose = false;
                IsHoldingRemove = false;
                if (!IsFeedbackError && stoppedSubstance != null && feedbackText.StartsWith("正在按住", StringComparison.Ordinal))
                {
                    FeedbackText = (stoppedDose ? "已滴加 " : "已移除 ") + ChemicalTextFormatter.FormatFormula(stoppedSubstance.Formula);
                }
            }
        }

        private void OnHoldTick()
        {
            if (!isHolding)
            {
                holdTimer.Stop();
                return;
            }

            double now = holdWatch.Elapsed.TotalSeconds;
            double deltaSeconds = now - holdLastSeconds;
            holdLastSeconds = now;
            if (deltaSeconds <= 0)
            {
                return;
            }

            SolutionItemViewModel? active = main.ActiveSolution;
            if (active == null || active.Id != holdSolutionId || active.IsNotConverged)
            {
                StopHold();
                return;
            }

            if (!TryParseHoldRate(out double ratePerSecond, out string rateError))
            {
                StopHold();
                SetErrorFeedback(rateError);
                return;
            }

            NeutralSubstance? substance = holdSubstance;
            if (substance == null)
            {
                StopHold();
                return;
            }

            if (ratePerSecond <= 0)
            {
                StopHold();
                SetErrorFeedback("请输入大于 0 的数值");
                return;
            }

            double concentrationMolar = 0;
            if (holdMode == OperationMode.Solution && !TryParseSolutionConcentration(out concentrationMolar))
            {
                StopHold();
                SetErrorFeedback("请输入大于 0 的数值");
                return;
            }

            holdAccumulated += ratePerSecond * deltaSeconds;
            if (!(holdAccumulated > 0) || !double.IsFinite(holdAccumulated))
            {
                StopHold();
                SetErrorFeedback("请输入大于 0 的数值");
                return;
            }

            double deltaAmount = holdAccumulated;
            holdAccumulated = 0;
            bool remove = !holdIsDose;
            OperationRequest request;
            if (holdMode == OperationMode.Amount)
            {
                request = remove
                    ? OperationRequest.RemoveAmount(substance, deltaAmount)
                    : OperationRequest.DoseAmount(substance, deltaAmount);
            }
            else
            {
                request = remove
                    ? OperationRequest.RemoveSolution(substance, deltaAmount, concentrationMolar)
                    : OperationRequest.DoseSolution(substance, deltaAmount, concentrationMolar);
            }

            bool recordUndo = holdFirstTick;
            holdFirstTick = false;
            string action = remove ? "正在按住移除 " : "正在按住滴加 ";
            string description = action + ChemicalTextFormatter.FormatFormula(substance.Formula);
            pendingOperations.Enqueue(new PendingOperation(true, holdIsDose, description));
            if (holdIsDose)
            {
                active.TriggerDosePulse();
            }

            service.ApplyOperation(active.Id, request, recordUndo);
        }

        private void ExecuteOnce(bool remove)
        {
            if (!CanAct)
            {
                SetErrorFeedback("请先选择有效的阴阳离子");
                return;
            }

            NeutralSubstance? substance = currentSubstance;
            SolutionItemViewModel? active = main.ActiveSolution;
            if (substance == null || active == null)
            {
                SetErrorFeedback("请选择有效的阴阳离子");
                return;
            }

            OperationRequest request;
            string description;
            if (isAmountMode)
            {
                if (!NumberFormatter.TryParse(amountValueText, out double rawValue) || !double.IsFinite(rawValue) || rawValue <= 0)
                {
                    SetErrorFeedback("请输入大于 0 的数值");
                    return;
                }

                double moles = rawValue * AmountUnitScale(selectedAmountUnit);
                if (!double.IsFinite(moles) || moles <= 0)
                {
                    SetErrorFeedback("请输入大于 0 的数值");
                    return;
                }

                request = remove ? OperationRequest.RemoveAmount(substance, moles) : OperationRequest.DoseAmount(substance, moles);
                description = (remove ? "已移除 " : "已滴加 ") + rawValue.ToString("G4", CultureInfo.InvariantCulture) + " " + selectedAmountUnit + " " + ChemicalTextFormatter.FormatFormula(substance.Formula);
            }
            else
            {
                if (!NumberFormatter.TryParse(solutionVolumeText, out double rawValue) || !double.IsFinite(rawValue) || rawValue <= 0)
                {
                    SetErrorFeedback("请输入大于 0 的数值");
                    return;
                }

                if (!TryParseSolutionConcentration(out double concentration))
                {
                    SetErrorFeedback("请输入大于 0 的数值");
                    return;
                }

                double volumeLiters = rawValue * VolumeUnitScale(selectedSolutionVolumeUnit);
                if (!double.IsFinite(volumeLiters) || volumeLiters <= 0)
                {
                    SetErrorFeedback("请输入大于 0 的数值");
                    return;
                }

                request = remove
                    ? OperationRequest.RemoveSolution(substance, volumeLiters, concentration)
                    : OperationRequest.DoseSolution(substance, volumeLiters, concentration);
                description = (remove ? "已移除 " : "已滴加 ") + rawValue.ToString("G4", CultureInfo.InvariantCulture) + " " + selectedSolutionVolumeUnit + " " + ChemicalTextFormatter.FormatFormula(substance.Formula);
            }

            pendingOperations.Enqueue(new PendingOperation(false, !remove, description));
            if (!remove)
            {
                active.TriggerDosePulse();
            }

            service.ApplyOperation(active.Id, request, true);
        }

        private bool TryParseHoldRate(out double ratePerSecond, out string error)
        {
            ratePerSecond = 0;
            error = "请输入大于 0 的数值";
            if (!NumberFormatter.TryParse(holdRateText, out double raw) || !double.IsFinite(raw) || raw <= 0)
            {
                return false;
            }

            double scale = isAmountMode ? AmountRateScale(selectedHoldRateUnit) : VolumeRateScale(selectedHoldRateUnit);
            ratePerSecond = raw * scale;
            return double.IsFinite(ratePerSecond) && ratePerSecond > 0;
        }

        private bool TryParseSolutionConcentration(out double concentrationMolar)
        {
            concentrationMolar = 0;
            if (!NumberFormatter.TryParse(concentrationText, out double raw) || !double.IsFinite(raw) || raw < 0)
            {
                return false;
            }

            concentrationMolar = raw * ConcentrationUnitScale(selectedConcentrationUnit);
            return double.IsFinite(concentrationMolar) && concentrationMolar >= 0;
        }

        private void ConvertHoldRate(bool toAmountMode)
        {
            if (!NumberFormatter.TryParse(holdRateText, out double raw) || !double.IsFinite(raw) || raw < 0)
            {
                return;
            }

            if (!TryParseSolutionConcentration(out double concentration))
            {
                return;
            }

            if (toAmountMode)
            {
                double litersPerSecond = raw * VolumeRateScale(selectedHoldRateUnit);
                double millimolesPerSecond = litersPerSecond * concentration * 1000.0;
                if (double.IsFinite(millimolesPerSecond) && millimolesPerSecond >= 0)
                {
                    holdRateText = millimolesPerSecond.ToString("G4", CultureInfo.InvariantCulture);
                }
            }
            else
            {
                double molesPerSecond = raw * AmountRateScale(selectedHoldRateUnit);
                if (concentration > 0)
                {
                    double millilitersPerSecond = molesPerSecond / concentration * 1000.0;
                    if (double.IsFinite(millilitersPerSecond) && millilitersPerSecond >= 0)
                    {
                        holdRateText = millilitersPerSecond.ToString("G4", CultureInfo.InvariantCulture);
                    }
                }
            }
        }

        private void UpdatePairing()
        {
            currentSubstance = null;
            if (selectedCation != null && selectedAnion != null)
            {
                try
                {
                    currentSubstance = catalog.CreateNeutralSubstance(selectedCation.SpeciesId, selectedAnion.SpeciesId);
                }
                catch (Exception)
                {
                    currentSubstance = null;
                }
            }

            Constants.Clear();
            if (currentSubstance == null)
            {
                PairFormulaText = "—";
                PairNameText = string.Empty;
                PairKindText = "—";
                PairMolarMassText = "—";
            }
            else
            {
                PairFormulaText = ChemicalTextFormatter.FormatFormula(currentSubstance.Formula);
                PairNameText = ChemicalTextFormatter.GetMatchedSubstanceName(currentSubstance, catalog) ?? string.Empty;
                PairKindText = ChemicalTextFormatter.GetSubstanceKindLabel(currentSubstance, catalog);
                PairMolarMassText = currentSubstance.MolarMassGramsPerMole.ToString("F2", CultureInfo.InvariantCulture) + " g·mol⁻¹";
                foreach (SubstanceConstantInfo constant in propertyService.GetConstants(currentSubstance))
                {
                    Constants.Add(constant);
                }

                if (currentSubstance.IsWater && !isAmountMode)
                {
                    isAmountMode = true;
                    selectedHoldRateUnit = AmountRateUnitOptions[0];
                    OnPropertyChanged(nameof(IsAmountMode));
                    OnPropertyChanged(nameof(IsSolutionMode));
                    OnPropertyChanged(nameof(HoldRateUnitOptions));
                    OnPropertyChanged(nameof(SelectedHoldRateUnit));
                    OnPropertyChanged(nameof(HoldRateText));
                }
            }

            OnPropertyChanged(nameof(HasConstants));
            OnPropertyChanged(nameof(CanUseSolutionMode));
            OnPropertyChanged(nameof(ModeHintText));
            OnPropertyChanged(nameof(HasModeHint));
            OnPropertyChanged(nameof(CanAct));
        }

        private void SetErrorFeedback(string text)
        {
            IsFeedbackError = true;
            FeedbackText = text;
            main.ShowNotice(text, true);
        }

        private static double AmountUnitScale(string unit)
        {
            return unit switch
            {
                "mol" => 1.0,
                "μmol" => 1e-6,
                _ => 1e-3
            };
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

        private static double VolumeUnitScale(string unit)
        {
            return unit == "L" ? 1.0 : 1e-3;
        }

        private static double VolumeRateScale(string unit)
        {
            return unit == "L·s⁻¹" ? 1.0 : 1e-3;
        }

        private static double ConcentrationUnitScale(string unit)
        {
            return unit == "mmol·L⁻¹" ? 1e-3 : 1.0;
        }

        private static string DescribeFailure(OperationFailureReason reason)
        {
            return reason switch
            {
                OperationFailureReason.InsufficientFreeIon => "游离离子不足，无法移除",
                OperationFailureReason.InsufficientWater => "水量不足，无法移除",
                OperationFailureReason.InvalidVolume => "体积无效",
                OperationFailureReason.NonPositiveInput => "请输入大于 0 的数值",
                OperationFailureReason.WaterSolutionUnsupported => "水仅支持物质的量模式",
                OperationFailureReason.InvalidSubstance => "请选择有效的阴阳离子",
                OperationFailureReason.None => "平衡求解未收敛",
                _ => "操作失败"
            };
        }

        private readonly struct PendingOperation
        {
            internal PendingOperation(bool isHold, bool isDose, string description)
            {
                IsHold = isHold;
                IsDose = isDose;
                Description = description;
            }

            internal bool IsHold { get; }

            internal bool IsDose { get; }

            internal string Description { get; }
        }
    }
}
