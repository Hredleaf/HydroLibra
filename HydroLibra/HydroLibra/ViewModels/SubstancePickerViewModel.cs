using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using HydroLibra.Chemistry;
using HydroLibra.Services;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     可复用中性物质选择弹层视图模型: 固定宽度离子下拉与配对预览.
    /// </summary>
    public sealed class SubstancePickerViewModel : ViewModelBase
    {
        private readonly ChemicalCatalog catalog;
        private IonOptionViewModel? selectedCation;
        private IonOptionViewModel? selectedAnion;
        private NeutralSubstance? currentSubstance;
        private Action<NeutralSubstance>? onConfirmed;
        private bool isOpen;
        private string pairFormulaText = "—";
        private string pairNameText = "—";
        private string pairKindText = "—";
        private string pairMolarMassText = "—";

        /// <summary>
        ///     构造选择器.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        public SubstancePickerViewModel(ChemicalCatalog catalog)
        {
            this.catalog = catalog;
            Cations = IonOptionViewModel.CreateCations(catalog);
            Anions = IonOptionViewModel.CreateAnions(catalog);
            ConfirmCommand = new RelayCommand(Confirm, () => currentSubstance != null);
            CancelCommand = new RelayCommand(Close);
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
        ///     是否打开.
        /// </summary>
        public bool IsOpen
        {
            get => isOpen;
            private set => SetProperty(ref isOpen, value);
        }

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
        ///     配对名称.
        /// </summary>
        public string PairNameText
        {
            get => pairNameText;
            private set => SetProperty(ref pairNameText, value);
        }

        /// <summary>
        ///     配对类别.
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
        ///     当前配对物质.
        /// </summary>
        public NeutralSubstance? CurrentSubstance => currentSubstance;

        /// <summary>
        ///     是否可确认.
        /// </summary>
        public bool CanConfirm => currentSubstance != null;

        /// <summary>
        ///     确认命令.
        /// </summary>
        public ICommand ConfirmCommand { get; }

        /// <summary>
        ///     取消命令.
        /// </summary>
        public ICommand CancelCommand { get; }

        /// <summary>
        ///     打开选择器.
        /// </summary>
        /// <param name="initial">
        ///     初始物质.
        /// </param>
        /// <param name="onConfirmed">
        ///     确认回调.
        /// </param>
        public void Open(NeutralSubstance? initial, Action<NeutralSubstance> onConfirmed)
        {
            this.onConfirmed = onConfirmed;
            IonOptionViewModel? cation = null;
            IonOptionViewModel? anion = null;
            if (initial != null)
            {
                cation = FindBySpeciesId(Cations, initial.CationSpeciesId);
                anion = FindBySpeciesId(Anions, initial.AnionSpeciesId);
            }

            if (cation == null || anion == null)
            {
                (cation, anion) = IonOptionViewModel.FindDefaultPair(catalog, Cations, Anions);
            }

            selectedCation = cation;
            selectedAnion = anion;
            OnPropertyChanged(nameof(SelectedCation));
            OnPropertyChanged(nameof(SelectedAnion));
            UpdatePreview();
            IsOpen = true;
        }

        /// <summary>
        ///     关闭选择器.
        /// </summary>
        public void Close()
        {
            if (isOpen)
            {
                IsOpen = false;
            }

            onConfirmed = null;
        }

        private void Confirm()
        {
            NeutralSubstance? substance = currentSubstance;
            Action<NeutralSubstance>? callback = onConfirmed;
            Close();
            if (substance != null)
            {
                callback?.Invoke(substance);
            }
        }

        private static IonOptionViewModel? FindBySpeciesId(IReadOnlyList<IonOptionViewModel> options, int speciesId)
        {
            for (int index = 0; index < options.Count; index++)
            {
                if (options[index].SpeciesId == speciesId)
                {
                    return options[index];
                }
            }

            return null;
        }

        private void UpdatePreview()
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
            }

            OnPropertyChanged(nameof(CurrentSubstance));
            OnPropertyChanged(nameof(CanConfirm));
            (ConfirmCommand as RelayCommand)?.NotifyCanExecuteChanged();
        }
    }
}
