using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using HydroLibra.Chemistry;
using HydroLibra.Equilibrium;
using HydroLibra.Models;
using HydroLibra.Services;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     浓度面板视图模型.
    /// </summary>
    public sealed class ConcentrationPanelViewModel : PanelViewModelBase
    {
        private readonly ChemicalCatalog catalog;
        private readonly ConcentrationTableLayout layout;
        private readonly MainWindowViewModel main;
        private readonly string[] formattedFormulas;
        private SolutionItemViewModel? solution;
        private string searchText = string.Empty;
        private ConcentrationColumnKind sortColumn = ConcentrationColumnKind.MolarConcentration;
        private bool sortAscending;
        private string subtitleText = string.Empty;
        private string footerText = string.Empty;
        private string solutionNameText = "—";
        private string volumeText = "—";
        private string phText = "—";
        private string particleSummaryText = "—";
        private bool isEmpty = true;

        /// <summary>
        ///     构造浓度面板视图模型.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="layout">
        ///     全局共享列布局.
        /// </param>
        /// <param name="main">
        ///     主视图模型.
        /// </param>
        public ConcentrationPanelViewModel(ChemicalCatalog catalog, ConcentrationTableLayout layout, MainWindowViewModel main)
        {
            this.catalog = catalog;
            this.layout = layout;
            this.main = main;
            formattedFormulas = new string[catalog.SpeciesCount];
            for (int speciesId = 0; speciesId < catalog.SpeciesCount; speciesId++)
            {
                formattedFormulas[speciesId] = ChemicalTextFormatter.FormatSpecies(catalog.GetSpecies(speciesId));
            }

            Title = "浓度";
            layout.Changed += OnLayoutChanged;
        }

        /// <inheritdoc />
        public override PanelKind Kind => PanelKind.Concentration;

        /// <summary>
        ///     行数据.
        /// </summary>
        public ObservableCollection<ConcentrationRowViewModel> Rows { get; } = new ObservableCollection<ConcentrationRowViewModel>();

        /// <summary>
        ///     表格结构或数据发生变化事件.
        /// </summary>
        public event Action? TableChanged;

        /// <summary>
        ///     当前绑定溶液.
        /// </summary>
        public SolutionItemViewModel? Solution => solution;

        /// <summary>
        ///     岛头部副标题.
        /// </summary>
        public string SubtitleText
        {
            get => subtitleText;
            private set => SetProperty(ref subtitleText, value);
        }

        /// <summary>
        ///     底部统计文本.
        /// </summary>
        public string FooterText
        {
            get => footerText;
            private set => SetProperty(ref footerText, value);
        }

        /// <summary>
        ///     溶液信息岛: 溶液名称.
        /// </summary>
        public string SolutionNameText
        {
            get => solutionNameText;
            private set => SetProperty(ref solutionNameText, value);
        }

        /// <summary>
        ///     溶液信息岛: 体积文本.
        /// </summary>
        public string VolumeText
        {
            get => volumeText;
            private set => SetProperty(ref volumeText, value);
        }

        /// <summary>
        ///     溶液信息岛: pH 文本.
        /// </summary>
        public string PhText
        {
            get => phText;
            private set => SetProperty(ref phText, value);
        }

        /// <summary>
        ///     溶液信息岛: 粒子统计文本.
        /// </summary>
        public string ParticleSummaryText
        {
            get => particleSummaryText;
            private set => SetProperty(ref particleSummaryText, value);
        }

        /// <summary>
        ///     是否为空表格.
        /// </summary>
        public bool IsEmpty
        {
            get => isEmpty;
            private set
            {
                if (SetProperty(ref isEmpty, value))
                {
                    OnPropertyChanged(nameof(HasRows));
                }
            }
        }

        /// <summary>
        ///     是否有行.
        /// </summary>
        public bool HasRows => !isEmpty;

        /// <summary>
        ///     搜索文本.
        /// </summary>
        public string SearchText
        {
            get => searchText;
            set
            {
                if (SetProperty(ref searchText, value ?? string.Empty))
                {
                    Rebuild();
                }
            }
        }

        /// <summary>
        ///     当前排序列.
        /// </summary>
        public ConcentrationColumnKind SortColumn => sortColumn;

        /// <summary>
        ///     是否升序.
        /// </summary>
        public bool SortAscending => sortAscending;

        /// <summary>
        ///     可见列.
        /// </summary>
        public List<ConcentrationColumnKind> VisibleColumns => layout.GetVisibleColumns();

        /// <summary>
        ///     设置绑定溶液.
        /// </summary>
        /// <param name="item">
        ///     溶液列表项.
        /// </param>
        public void SetSolution(SolutionItemViewModel? item)
        {
            solution = item;
            Rebuild();
        }

        /// <summary>
        ///     重新生成行数据.
        /// </summary>
        public void RefreshSolution()
        {
            Rebuild();
        }

        /// <summary>
        ///     切换排序列或方向.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        public void ToggleSort(ConcentrationColumnKind kind)
        {
            if (sortColumn == kind)
            {
                sortAscending = !sortAscending;
            }
            else
            {
                sortColumn = kind;
                sortAscending = false;
            }

            Rebuild();
        }

        /// <summary>
        ///     按可用宽度计算可见列宽度.
        /// </summary>
        /// <param name="availableWidth">
        ///     可用宽度.
        /// </param>
        /// <returns>
        ///     列宽数组.
        /// </returns>
        public double[] ComputeColumnWidths(double availableWidth)
        {
            return layout.ComputeWidths(availableWidth);
        }

        /// <summary>
        ///     提交拖动边界后的相邻两列宽度.
        /// </summary>
        /// <param name="leftKind">
        ///     左列.
        /// </param>
        /// <param name="rightKind">
        ///     右列.
        /// </param>
        /// <param name="newLeftWidth">
        ///     左列新宽度.
        /// </param>
        /// <param name="newRightWidth">
        ///     右列新宽度.
        /// </param>
        /// <param name="availableWidth">
        ///     可用宽度.
        /// </param>
        /// <returns>
        ///     是否变化.
        /// </returns>
        public bool SetBoundaryWidths(ConcentrationColumnKind leftKind, ConcentrationColumnKind rightKind, double newLeftWidth, double newRightWidth, double availableWidth)
        {
            return layout.SetBoundaryWidths(leftKind, rightKind, newLeftWidth, newRightWidth, availableWidth);
        }

        /// <summary>
        ///     双击边界自适应列宽.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <param name="desiredWidth">
        ///     内容宽度.
        /// </param>
        /// <param name="availableWidth">
        ///     可用宽度.
        /// </param>
        public void AutoFitColumn(ConcentrationColumnKind kind, double desiredWidth, double availableWidth)
        {
            layout.AutoFitColumn(kind, desiredWidth, availableWidth);
        }

        /// <summary>
        ///     移动可见列.
        /// </summary>
        /// <param name="fromIndex">
        ///     源索引.
        /// </param>
        /// <param name="toIndex">
        ///     目标索引.
        /// </param>
        public void MoveVisibleColumn(int fromIndex, int toIndex)
        {
            layout.MoveVisibleColumn(fromIndex, toIndex);
        }

        /// <summary>
        ///     设置列可见性.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <param name="visible">
        ///     是否可见.
        /// </param>
        public void SetColumnVisibility(ConcentrationColumnKind kind, bool visible)
        {
            layout.SetVisibility(kind, visible);
        }

        /// <summary>
        ///     恢复默认列布局.
        /// </summary>
        public void ResetColumns()
        {
            layout.ResetDefault();
        }

        /// <summary>
        ///     判断列是否可见.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <returns>
        ///     是否可见.
        /// </returns>
        public bool IsColumnVisible(ConcentrationColumnKind kind)
        {
            return layout.IsVisible(kind);
        }

        private void OnLayoutChanged()
        {
            Rebuild();
        }

        private void Rebuild()
        {
            Rows.Clear();
            SolutionItemViewModel? target = solution;
            string solutionName = target?.DisplayName ?? "无";
            EquilibriumSnapshot? snapshot = target?.Snapshot;
            SolutionNameText = target?.DisplayName ?? "—";
            if (target == null || !target.IsReady || snapshot == null)
            {
                VolumeText = "—";
                PhText = "—";
                ParticleSummaryText = "—";
                SubtitleText = solutionName + " · 0 种粒子";
                FooterText = "共 0 种粒子 · 溶解 0 种 · 沉淀 0 种";
                IsEmpty = true;
                TableChanged?.Invoke();
                return;
            }

            VolumeText = target.VolumeText;
            PhText = target.PhText;

            int solventId = catalog.SolventSpeciesId;
            SpeciesInfo solvent = catalog.GetSpecies(solventId);
            double waterMass = snapshot.WaterMoles * solvent.MolarMassGramsPerMole;
            ReadOnlySpan<double> concentrations = snapshot.Concentrations.Span;
            ReadOnlySpan<double> amounts = snapshot.Amounts.Span;
            double dissolvedMass = 0;
            for (int speciesId = 0; speciesId < catalog.SpeciesCount; speciesId++)
            {
                SpeciesInfo info = catalog.GetSpecies(speciesId);
                if (info.Phase == SpeciesPhase.Aqueous && speciesId != solventId)
                {
                    dissolvedMass += amounts[speciesId] * info.MolarMassGramsPerMole;
                }
            }

            double totalMass = waterMass + dissolvedMass;
            string query = searchText.Trim();
            List<ConcentrationRowViewModel> dissolved = new List<ConcentrationRowViewModel>();
            List<ConcentrationRowViewModel> precipitates = new List<ConcentrationRowViewModel>();
            double maxDissolvedConcentration = 0;
            for (int speciesId = 0; speciesId < catalog.SpeciesCount; speciesId++)
            {
                SpeciesInfo info = catalog.GetSpecies(speciesId);
                if (info.Phase == SpeciesPhase.Solvent)
                {
                    continue;
                }

                bool isSolid = info.Phase == SpeciesPhase.Solid;
                double concentration = concentrations[speciesId];
                if (isSolid)
                {
                    if (amounts[speciesId] <= 1e-12)
                    {
                        continue;
                    }
                }
                else
                {
                    if (info.Phase != SpeciesPhase.Aqueous || concentration <= 1e-12)
                    {
                        continue;
                    }
                }

                string formattedFormula = formattedFormulas[speciesId];
                if (query.Length > 0 &&
                    info.Formula.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    formattedFormula.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    info.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                    info.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                double mass = amounts[speciesId] * info.MolarMassGramsPerMole;
                double massFraction = isSolid || totalMass <= 0 ? double.NaN : mass / totalMass;
                if (!isSolid && concentration > maxDissolvedConcentration)
                {
                    maxDissolvedConcentration = concentration;
                }

                ConcentrationRowViewModel row = new ConcentrationRowViewModel
                {
                    SpeciesId = speciesId,
                    SpeciesBrush = SpeciesColorPalette.GetBrush(speciesId),
                    FormulaText = formattedFormula,
                    PlainFormula = info.Formula,
                    Name = info.Name,
                    IsSolid = isSolid,
                    Concentration = concentration,
                    MassFraction = massFraction,
                    Amount = amounts[speciesId],
                    Mass = mass
                };
                if (isSolid)
                {
                    precipitates.Add(row);
                }
                else
                {
                    dissolved.Add(row);
                }
            }

            if (maxDissolvedConcentration > 0)
            {
                for (int index = 0; index < dissolved.Count; index++)
                {
                    ConcentrationRowViewModel row = dissolved[index];
                    row.BarRatio = Math.Clamp(row.Concentration / maxDissolvedConcentration, 0, 1);
                }
            }

            Comparison<ConcentrationRowViewModel> comparison = BuildComparison();
            bool groupPrecipitates = sortColumn != ConcentrationColumnKind.Mass && sortColumn != ConcentrationColumnKind.MoleAmount;
            if (!groupPrecipitates)
            {
                List<ConcentrationRowViewModel> combined = new List<ConcentrationRowViewModel>(dissolved.Count + precipitates.Count);
                combined.AddRange(dissolved);
                combined.AddRange(precipitates);
                combined.Sort(comparison);
                foreach (ConcentrationRowViewModel row in combined)
                {
                    Rows.Add(row);
                }
            }
            else
            {
                dissolved.Sort(comparison);
                precipitates.Sort(comparison);
                foreach (ConcentrationRowViewModel row in dissolved)
                {
                    Rows.Add(row);
                }

                if (precipitates.Count > 0)
                {
                    Rows.Add(new ConcentrationRowViewModel
                    {
                        IsGroupHeader = true,
                        GroupTitle = "沉淀 · " + precipitates.Count.ToString(CultureInfo.InvariantCulture) + " 种"
                    });
                    foreach (ConcentrationRowViewModel row in precipitates)
                    {
                        Rows.Add(row);
                    }
                }
            }

            int totalCount = dissolved.Count + precipitates.Count;
            SubtitleText = solutionName + " · " + totalCount.ToString(CultureInfo.InvariantCulture) + " 种粒子";
            FooterText = "共 " + totalCount.ToString(CultureInfo.InvariantCulture) + " 种粒子 · 溶解 " +
                         dissolved.Count.ToString(CultureInfo.InvariantCulture) + " 种 · 沉淀 " +
                         precipitates.Count.ToString(CultureInfo.InvariantCulture) + " 种";
            ParticleSummaryText = FooterText;
            IsEmpty = totalCount == 0;
            TableChanged?.Invoke();
        }

        private Comparison<ConcentrationRowViewModel> BuildComparison()
        {
            bool ascending = sortAscending;
            ConcentrationColumnKind kind = sortColumn;
            return (left, right) =>
            {
                int result;
                if (kind == ConcentrationColumnKind.Formula)
                {
                    result = string.Compare(left.PlainFormula, right.PlainFormula, StringComparison.OrdinalIgnoreCase);
                }
                else if (kind == ConcentrationColumnKind.Name)
                {
                    result = string.Compare(left.Name, right.Name, StringComparison.CurrentCulture);
                }
                else
                {
                    double leftValue = left.GetSortValue(kind);
                    double rightValue = right.GetSortValue(kind);
                    bool leftNaN = double.IsNaN(leftValue);
                    bool rightNaN = double.IsNaN(rightValue);
                    if (leftNaN && rightNaN)
                    {
                        result = 0;
                    }
                    else if (leftNaN)
                    {
                        return 1;
                    }
                    else if (rightNaN)
                    {
                        return -1;
                    }
                    else
                    {
                        result = leftValue.CompareTo(rightValue);
                    }
                }

                if (!ascending)
                {
                    result = -result;
                }

                if (result == 0)
                {
                    result = string.Compare(left.PlainFormula, right.PlainFormula, StringComparison.OrdinalIgnoreCase);
                }

                return result;
            };
        }
    }
}
