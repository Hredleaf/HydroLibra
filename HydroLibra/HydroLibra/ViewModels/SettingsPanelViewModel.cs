using System;
using System.Globalization;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using HydroLibra.Chemistry;
using HydroLibra.Chemistry.Volume;
using HydroLibra.Equilibrium;
using HydroLibra.Models;
using HydroLibra.Services;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     设置面板视图模型: 全局活度模型、体积模型、目录统计与只读温度.
    /// </summary>
    public sealed class SettingsPanelViewModel : PanelViewModelBase
    {
        private readonly ChemicalCatalog catalog;
        private readonly MainWindowViewModel main;
        private readonly DispatcherTimer applyingTimer;
        private string daviesAText = string.Empty;
        private string daviesBText = string.Empty;
        private string waterMolarVolumeText = string.Empty;
        private string selectedWaterMolarVolumeUnit = "mL·mol⁻¹";
        private string feedbackText = string.Empty;
        private bool isFeedbackError;
        private bool isDavies;
        private bool isAdditive;
        private bool daviesAHasError;
        private bool daviesBHasError;
        private bool waterMolarVolumeHasError;

        /// <summary>
        ///     构造设置面板视图模型.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="main">
        ///     主视图模型.
        /// </param>
        public SettingsPanelViewModel(ChemicalCatalog catalog, MainWindowViewModel main)
        {
            this.catalog = catalog;
            this.main = main;
            Title = "设置";
            SetIdealCommand = new RelayCommand(() => SwitchActivityModel(false));
            SetDaviesCommand = new RelayCommand(() => SwitchActivityModel(true));
            SetWaterVolumeCommand = new RelayCommand(() => SwitchVolumeModel(false));
            SetAdditiveVolumeCommand = new RelayCommand(() => SwitchVolumeModel(true));
            ResetDefaultsCommand = new RelayCommand(ResetDefaults);
            applyingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            applyingTimer.Tick += (_, _) =>
            {
                applyingTimer.Stop();
                if (!isFeedbackError)
                {
                    FeedbackText = string.Empty;
                    main.ShowNotice("设置已应用", false);
                }
            };
            RefreshFromSettings(true);
        }

        /// <inheritdoc />
        public override PanelKind Kind => PanelKind.Settings;

        /// <summary>
        ///     水的摩尔体积单位选项.
        /// </summary>
        public string[] WaterMolarVolumeUnitOptions { get; } = { "mL·mol⁻¹", "L·mol⁻¹" };

        /// <summary>
        ///     Davies A 参数文本.
        /// </summary>
        public string DaviesAText
        {
            get => daviesAText;
            set
            {
                if (SetProperty(ref daviesAText, value))
                {
                    DaviesAHasError = false;
                }
            }
        }

        /// <summary>
        ///     Davies B 参数文本.
        /// </summary>
        public string DaviesBText
        {
            get => daviesBText;
            set
            {
                if (SetProperty(ref daviesBText, value))
                {
                    DaviesBHasError = false;
                }
            }
        }

        /// <summary>
        ///     水的摩尔体积文本.
        /// </summary>
        public string WaterMolarVolumeText
        {
            get => waterMolarVolumeText;
            set
            {
                if (SetProperty(ref waterMolarVolumeText, value))
                {
                    WaterMolarVolumeHasError = false;
                }
            }
        }

        /// <summary>
        ///     水的摩尔体积单位.
        /// </summary>
        public string SelectedWaterMolarVolumeUnit
        {
            get => selectedWaterMolarVolumeUnit;
            set
            {
                if (string.IsNullOrEmpty(value) || !SetProperty(ref selectedWaterMolarVolumeUnit, value))
                {
                    return;
                }

                EquilibriumSettings settings = main.Settings;
                WaterMolarVolumeText = FormatWaterVolume(settings.WaterMolarVolumeLitersPerMole, selectedWaterMolarVolumeUnit);
            }
        }

        /// <summary>
        ///     Davies A 输入是否非法.
        /// </summary>
        public bool DaviesAHasError
        {
            get => daviesAHasError;
            private set => SetProperty(ref daviesAHasError, value);
        }

        /// <summary>
        ///     Davies B 输入是否非法.
        /// </summary>
        public bool DaviesBHasError
        {
            get => daviesBHasError;
            private set => SetProperty(ref daviesBHasError, value);
        }

        /// <summary>
        ///     水的摩尔体积输入是否非法.
        /// </summary>
        public bool WaterMolarVolumeHasError
        {
            get => waterMolarVolumeHasError;
            private set => SetProperty(ref waterMolarVolumeHasError, value);
        }

        /// <summary>
        ///     反馈文本.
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
        ///     是否使用 Davies 模型.
        /// </summary>
        public bool IsDavies
        {
            get => isDavies;
            private set
            {
                if (SetProperty(ref isDavies, value))
                {
                    OnPropertyChanged(nameof(IsIdeal));
                    OnPropertyChanged(nameof(IsDaviesInputEnabled));
                }
            }
        }

        /// <summary>
        ///     是否使用理想活度模型.
        /// </summary>
        public bool IsIdeal => !isDavies;

        /// <summary>
        ///     是否启用 Davies 参数输入.
        /// </summary>
        public bool IsDaviesInputEnabled => isDavies;

        /// <summary>
        ///     是否使用加和体积模型.
        /// </summary>
        public bool IsAdditiveVolume
        {
            get => isAdditive;
            private set
            {
                if (SetProperty(ref isAdditive, value))
                {
                    OnPropertyChanged(nameof(IsWaterVolume));
                }
            }
        }

        /// <summary>
        ///     是否使用水量决定体积.
        /// </summary>
        public bool IsWaterVolume => !isAdditive;

        /// <summary>
        ///     只读温度文本.
        /// </summary>
        public string TemperatureText => "25.0 °C";

        /// <summary>
        ///     水溶液物种数文本.
        /// </summary>
        public string AqueousSpeciesCountText => catalog.AqueousSpeciesIds.Count.ToString(CultureInfo.InvariantCulture) + " 种";

        /// <summary>
        ///     固相物种数文本.
        /// </summary>
        public string SolidSpeciesCountText => catalog.SolidSpeciesIds.Count.ToString(CultureInfo.InvariantCulture) + " 种";

        /// <summary>
        ///     物种总数文本.
        /// </summary>
        public string SpeciesCountText => catalog.SpeciesCount.ToString(CultureInfo.InvariantCulture) + " 种";

        /// <summary>
        ///     反应总数文本.
        /// </summary>
        public string ReactionCountText => catalog.ReactionCount.ToString(CultureInfo.InvariantCulture) + " 个";

        /// <summary>
        ///     阳离子数文本.
        /// </summary>
        public string CationCountText => catalog.CationSpeciesIds.Count.ToString(CultureInfo.InvariantCulture) + " 种";

        /// <summary>
        ///     阴离子数文本.
        /// </summary>
        public string AnionCountText => catalog.AnionSpeciesIds.Count.ToString(CultureInfo.InvariantCulture) + " 种";

        /// <summary>
        ///     选择理想模型命令.
        /// </summary>
        public ICommand SetIdealCommand { get; }

        /// <summary>
        ///     选择 Davies 模型命令.
        /// </summary>
        public ICommand SetDaviesCommand { get; }

        /// <summary>
        ///     选择水量体积模型命令.
        /// </summary>
        public ICommand SetWaterVolumeCommand { get; }

        /// <summary>
        ///     选择加和体积模型命令.
        /// </summary>
        public ICommand SetAdditiveVolumeCommand { get; }

        /// <summary>
        ///     恢复默认设置命令.
        /// </summary>
        public ICommand ResetDefaultsCommand { get; }

        /// <summary>
        ///     从主设置刷新界面与校验状态.
        /// </summary>
        /// <param name="resetUnit">
        ///     是否重置水的摩尔体积单位到 mL·mol⁻¹.
        /// </param>
        public void RefreshFromSettings(bool resetUnit = false)
        {
            EquilibriumSettings settings = main.Settings;
            IsDavies = settings.ActivityModel == ActivityModelKind.Davies;
            IsAdditiveVolume = settings.VolumeModel == VolumeModelKind.AdditiveVolume;
            DaviesAText = FormatNumber(settings.DaviesA);
            DaviesBText = FormatNumber(settings.DaviesB);
            if (resetUnit)
            {
                selectedWaterMolarVolumeUnit = "mL·mol⁻¹";
                OnPropertyChanged(nameof(SelectedWaterMolarVolumeUnit));
            }

            WaterMolarVolumeText = FormatWaterVolume(settings.WaterMolarVolumeLitersPerMole, selectedWaterMolarVolumeUnit);
            DaviesAHasError = false;
            DaviesBHasError = false;
            WaterMolarVolumeHasError = false;
        }

        /// <summary>
        ///     提交文本输入, 在回车或失焦时调用.
        /// </summary>
        public void CommitTextInputs()
        {
            EquilibriumSettings current = main.Settings;
            double parsedA = current.DaviesA;
            double parsedB = current.DaviesB;
            bool valid = true;
            if (isDavies)
            {
                if (!NumberFormatter.TryParse(daviesAText, out parsedA) || !double.IsFinite(parsedA) || parsedA <= 0)
                {
                    DaviesAHasError = true;
                    valid = false;
                }

                if (!NumberFormatter.TryParse(daviesBText, out parsedB) || !double.IsFinite(parsedB) || parsedB < 0)
                {
                    DaviesBHasError = true;
                    valid = false;
                }
            }

            if (!TryParseWaterMolarVolume(out double waterMolarVolume))
            {
                WaterMolarVolumeHasError = true;
                valid = false;
            }

            if (!valid)
            {
                SetErrorFeedback("输入无效，已恢复原值");
                RefreshTextsFromSettings();
                return;
            }

            bool changed = Math.Abs(parsedA - current.DaviesA) > 1e-12 ||
                           Math.Abs(parsedB - current.DaviesB) > 1e-12 ||
                           Math.Abs(waterMolarVolume - current.WaterMolarVolumeLitersPerMole) > 1e-15;
            if (!changed)
            {
                ClearErrorFeedback();
                return;
            }

            EquilibriumSettings updated = current with
            {
                DaviesA = parsedA,
                DaviesB = parsedB,
                WaterMolarVolumeLitersPerMole = waterMolarVolume
            };
            main.ApplySettings(updated);
            ShowApplying();
            RefreshTextsFromSettings();
        }

        private void SwitchActivityModel(bool davies)
        {
            if (davies == isDavies)
            {
                return;
            }

            EquilibriumSettings updated;
            if (davies)
            {
                if (!NumberFormatter.TryParse(daviesAText, out double parsedA) || !double.IsFinite(parsedA) || parsedA <= 0)
                {
                    DaviesAHasError = true;
                    SetErrorFeedback("Davies A 必须为大于 0 的有限数值");
                    return;
                }

                if (!NumberFormatter.TryParse(daviesBText, out double parsedB) || !double.IsFinite(parsedB) || parsedB < 0)
                {
                    DaviesBHasError = true;
                    SetErrorFeedback("Davies B 必须为不小于 0 的有限数值");
                    return;
                }

                updated = main.Settings with { ActivityModel = ActivityModelKind.Davies, DaviesA = parsedA, DaviesB = parsedB };
            }
            else
            {
                updated = main.Settings with { ActivityModel = ActivityModelKind.Ideal };
            }

            main.ApplySettings(updated);
            ShowApplying();
            RefreshFromSettings();
        }

        private void SwitchVolumeModel(bool additive)
        {
            if (additive == isAdditive)
            {
                return;
            }

            EquilibriumSettings updated = main.Settings with
            {
                VolumeModel = additive ? VolumeModelKind.AdditiveVolume : VolumeModelKind.WaterVolume
            };
            main.ApplySettings(updated);
            ShowApplying();
            RefreshFromSettings();
        }

        private void ResetDefaults()
        {
            main.ApplySettings(EquilibriumSettings.Default);
            ShowApplying();
            RefreshFromSettings(true);
        }

        private void RefreshTextsFromSettings()
        {
            EquilibriumSettings settings = main.Settings;
            IsDavies = settings.ActivityModel == ActivityModelKind.Davies;
            IsAdditiveVolume = settings.VolumeModel == VolumeModelKind.AdditiveVolume;
            SetFieldTextSilently(nameof(DaviesAText), FormatNumber(settings.DaviesA));
            SetFieldTextSilently(nameof(DaviesBText), FormatNumber(settings.DaviesB));
            SetFieldTextSilently(nameof(WaterMolarVolumeText), FormatWaterVolume(settings.WaterMolarVolumeLitersPerMole, selectedWaterMolarVolumeUnit));
        }

        private void SetFieldTextSilently(string propertyName, string value)
        {
            if (propertyName == nameof(DaviesAText))
            {
                daviesAText = value;
                OnPropertyChanged(nameof(DaviesAText));
            }
            else if (propertyName == nameof(DaviesBText))
            {
                daviesBText = value;
                OnPropertyChanged(nameof(DaviesBText));
            }
            else
            {
                waterMolarVolumeText = value;
                OnPropertyChanged(nameof(WaterMolarVolumeText));
            }
        }

        private bool TryParseWaterMolarVolume(out double litersPerMole)
        {
            litersPerMole = 0;
            if (!NumberFormatter.TryParse(waterMolarVolumeText, out double parsed) || !double.IsFinite(parsed) || parsed <= 0)
            {
                return false;
            }

            litersPerMole = selectedWaterMolarVolumeUnit == "L·mol⁻¹" ? parsed : parsed / 1000.0;
            return double.IsFinite(litersPerMole) && litersPerMole > 0;
        }

        private static string FormatWaterVolume(double litersPerMole, string unit)
        {
            double value = unit == "L·mol⁻¹" ? litersPerMole : litersPerMole * 1000.0;
            return value.ToString("G6", CultureInfo.InvariantCulture);
        }

        private static string FormatNumber(double value)
        {
            return value.ToString("G6", CultureInfo.InvariantCulture);
        }

        private void ShowApplying()
        {
            IsFeedbackError = false;
            FeedbackText = string.Empty;
            applyingTimer.Stop();
            applyingTimer.Start();
        }

        private void ClearErrorFeedback()
        {
            IsFeedbackError = false;
            FeedbackText = string.Empty;
            applyingTimer.Stop();
        }

        private void SetErrorFeedback(string text)
        {
            applyingTimer.Stop();
            IsFeedbackError = true;
            FeedbackText = string.Empty;
            main.ShowNotice(text, true);
        }
    }
}
