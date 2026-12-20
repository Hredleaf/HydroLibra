using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Media;
using HydroLibra.Chemistry;
using HydroLibra.Equilibrium;
using HydroLibra.Models;
using HydroLibra.Services;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     左侧溶液列表项与概览状态, 持有该溶液独立的时间线.
    /// </summary>
    public sealed class SolutionItemViewModel : ViewModelBase
    {
        private static readonly Color ClearWaterColor = Color.Parse("#DDF3FF");
        private readonly ChemicalCatalog catalog;
        private string name;
        private bool isEditingName;
        private string editName;
        private bool isSelected;
        private SolutionSolveStatus status;
        private SolutionState state;
        private EquilibriumSnapshot? snapshot;
        private int stateRevision;
        private bool canUndo;
        private bool canRedo;
        private string failureReason = string.Empty;
        private double volumeLiters;
        private double ionicStrength;
        private int dissolvedParticleCount;
        private int precipitateCount;
        private bool hasPrecipitate;
        private int dosePulse;
        private Color solutionColor = ClearWaterColor;
        private IReadOnlyList<PrecipitateLayer> precipitateLayers = Array.Empty<PrecipitateLayer>();

        /// <summary>
        ///     构造溶液列表项并创建默认时间线.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="name">
        ///     初始名称.
        /// </param>
        /// <param name="defaultSubstanceProvider">
        ///     默认滴加物质提供器.
        /// </param>
        public SolutionItemViewModel(ChemicalCatalog catalog, string name, Func<NeutralSubstance?> defaultSubstanceProvider)
            : this(catalog, name, new SolutionTimelineViewModel(catalog, defaultSubstanceProvider))
        {
        }

        /// <summary>
        ///     使用指定时间线构造溶液列表项.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="name">
        ///     初始名称.
        /// </param>
        /// <param name="timeline">
        ///     溶液时间线.
        /// </param>
        public SolutionItemViewModel(ChemicalCatalog catalog, string name, SolutionTimelineViewModel timeline)
        {
            this.catalog = catalog;
            this.name = name;
            editName = name;
            Timeline = timeline;
            Id = Guid.NewGuid();
            state = SolutionState.CreatePureWater(55.5, catalog.ComponentCount);
            status = SolutionSolveStatus.Solving;
        }

        /// <summary>
        ///     溶液标识.
        /// </summary>
        public Guid Id { get; }

        /// <summary>
        ///     该溶液独立的时间线.
        /// </summary>
        public SolutionTimelineViewModel Timeline { get; }

        /// <summary>
        ///     温度文本.
        /// </summary>
        public string TemperatureText => "25.0 °C";

        /// <summary>
        ///     名称.
        /// </summary>
        public string Name
        {
            get => name;
            set
            {
                if (SetProperty(ref name, value))
                {
                    OnPropertyChanged(nameof(DisplayName));
                    DisplayNameChanged?.Invoke();
                }
            }
        }

        /// <summary>
        ///     显示名称.
        /// </summary>
        public string DisplayName => string.IsNullOrWhiteSpace(name) ? "未命名溶液" : name;

        /// <summary>
        ///     显示名称变化事件.
        /// </summary>
        public event Action? DisplayNameChanged;

        /// <summary>
        ///     是否在列表中选中.
        /// </summary>
        public bool IsSelected
        {
            get => isSelected;
            set => SetProperty(ref isSelected, value);
        }

        /// <summary>
        ///     是否正在内联重命名.
        /// </summary>
        public bool IsEditingName
        {
            get => isEditingName;
            set => SetProperty(ref isEditingName, value);
        }

        /// <summary>
        ///     重命名编辑文本.
        /// </summary>
        public string EditName
        {
            get => editName;
            set => SetProperty(ref editName, value);
        }

        /// <summary>
        ///     求解状态.
        /// </summary>
        public SolutionSolveStatus Status
        {
            get => status;
            private set
            {
                if (SetProperty(ref status, value))
                {
                    OnPropertyChanged(nameof(IsSolving));
                    OnPropertyChanged(nameof(IsReady));
                    OnPropertyChanged(nameof(IsNotConverged));
                    OnPropertyChanged(nameof(StatusText));
                    OnPropertyChanged(nameof(StatusBadgeText));
                    OnPropertyChanged(nameof(Subtitle));
                    OnPropertyChanged(nameof(VolumeText));
                    OnPropertyChanged(nameof(VolumeValueText));
                    OnPropertyChanged(nameof(IonicStrengthText));
                    OnPropertyChanged(nameof(IonicStrengthValueText));
                    OnPropertyChanged(nameof(DissolvedParticlesText));
                    OnPropertyChanged(nameof(DissolvedParticlesValueText));
                    OnPropertyChanged(nameof(PrecipitateText));
                    OnPropertyChanged(nameof(PrecipitateValueText));
                    OnPropertyChanged(nameof(PhText));
                }
            }
        }

        /// <summary>
        ///     是否求解中.
        /// </summary>
        public bool IsSolving => status == SolutionSolveStatus.Solving;

        /// <summary>
        ///     是否就绪.
        /// </summary>
        public bool IsReady => status == SolutionSolveStatus.Ready;

        /// <summary>
        ///     是否未收敛.
        /// </summary>
        public bool IsNotConverged => status == SolutionSolveStatus.NotConverged;

        /// <summary>
        ///     状态文本.
        /// </summary>
        public string StatusText => status switch
        {
            SolutionSolveStatus.Solving => "求解中…",
            SolutionSolveStatus.Ready => "就绪",
            SolutionSolveStatus.NotConverged => "未收敛",
            _ => string.Empty
        };

        /// <summary>
        ///     列表中副行.
        /// </summary>
        public string Subtitle => status switch
        {
            SolutionSolveStatus.Solving => "求解中…",
            SolutionSolveStatus.Ready => BuildReadySubtitle(),
            SolutionSolveStatus.NotConverged => "未收敛",
            _ => string.Empty
        };

        /// <summary>
        ///     当前状态.
        /// </summary>
        public SolutionState State
        {
            get => state;
            private set => SetProperty(ref state, value);
        }

        /// <summary>
        ///     当前快照.
        /// </summary>
        public EquilibriumSnapshot? Snapshot
        {
            get => snapshot;
            private set => SetProperty(ref snapshot, value);
        }

        /// <summary>
        ///     状态修订号.
        /// </summary>
        public int StateRevision
        {
            get => stateRevision;
            private set => SetProperty(ref stateRevision, value);
        }

        /// <summary>
        ///     是否可撤销.
        /// </summary>
        public bool CanUndo
        {
            get => canUndo;
            private set => SetProperty(ref canUndo, value);
        }

        /// <summary>
        ///     是否可重做.
        /// </summary>
        public bool CanRedo
        {
            get => canRedo;
            private set => SetProperty(ref canRedo, value);
        }

        /// <summary>
        ///     未收敛原因.
        /// </summary>
        public string FailureReason => failureReason;

        /// <summary>
        ///     当前体积, 单位 L.
        /// </summary>
        public double VolumeLiters => volumeLiters;

        /// <summary>
        ///     沉淀种类数.
        /// </summary>
        public int PrecipitateCount => precipitateCount;

        /// <summary>
        ///     体积文本.
        /// </summary>
        public string VolumeText => status == SolutionSolveStatus.Ready
            ? volumeLiters.ToString("F3", CultureInfo.InvariantCulture) + " L"
            : "—";

        /// <summary>
        ///     体积数值文本, 单位由标签给出.
        /// </summary>
        public string VolumeValueText => status == SolutionSolveStatus.Ready
            ? volumeLiters.ToString("F3", CultureInfo.InvariantCulture)
            : "—";

        /// <summary>
        ///     离子强度文本.
        /// </summary>
        public string IonicStrengthText => status == SolutionSolveStatus.Ready ? NumberFormatter.Format(ionicStrength) + " mol·L⁻¹" : "—";

        /// <summary>
        ///     离子强度数值文本, 单位由标签给出.
        /// </summary>
        public string IonicStrengthValueText => status == SolutionSolveStatus.Ready ? NumberFormatter.Format(ionicStrength) : "—";

        /// <summary>
        ///     溶解粒子数文本.
        /// </summary>
        public string DissolvedParticlesText => status == SolutionSolveStatus.Ready ? dissolvedParticleCount.ToString(CultureInfo.InvariantCulture) + " 种" : "—";

        /// <summary>
        ///     沉淀数文本.
        /// </summary>
        public string PrecipitateText => status == SolutionSolveStatus.Ready ? precipitateCount.ToString(CultureInfo.InvariantCulture) + " 种" : "—";

        /// <summary>
        ///     溶解粒子数数值文本, 单位由标签给出.
        /// </summary>
        public string DissolvedParticlesValueText => status == SolutionSolveStatus.Ready ? dissolvedParticleCount.ToString(CultureInfo.InvariantCulture) : "—";

        /// <summary>
        ///     沉淀数数值文本, 单位由标签给出.
        /// </summary>
        public string PrecipitateValueText => status == SolutionSolveStatus.Ready ? precipitateCount.ToString(CultureInfo.InvariantCulture) : "—";

        /// <summary>
        ///     状态徽标文本.
        /// </summary>
        public string StatusBadgeText => status switch
        {
            SolutionSolveStatus.Solving => "求解中",
            SolutionSolveStatus.Ready => "就绪",
            SolutionSolveStatus.NotConverged => "未收敛",
            _ => string.Empty
        };

        /// <summary>
        ///     pH 文本.
        /// </summary>
        public string PhText => status == SolutionSolveStatus.Ready && snapshot != null
            ? snapshot.PH.ToString("F2", CultureInfo.InvariantCulture)
            : "—";

        /// <summary>
        ///     溶液颜色.
        /// </summary>
        public Color SolutionColor
        {
            get => solutionColor;
            private set => SetProperty(ref solutionColor, value);
        }

        /// <summary>
        ///     烧杯底部沉淀颜色层.
        /// </summary>
        public IReadOnlyList<PrecipitateLayer> PrecipitateLayers
        {
            get => precipitateLayers;
            private set => SetProperty(ref precipitateLayers, value);
        }

        /// <summary>
        ///     是否存在沉淀.
        /// </summary>
        public bool HasPrecipitate
        {
            get => hasPrecipitate;
            private set => SetProperty(ref hasPrecipitate, value);
        }

        /// <summary>
        ///     滴加动画脉冲计数.
        /// </summary>
        public int DosePulse
        {
            get => dosePulse;
            private set => SetProperty(ref dosePulse, value);
        }

        /// <summary>
        ///     触发一次滴加动画.
        /// </summary>
        public void TriggerDosePulse()
        {
            DosePulse = dosePulse == int.MaxValue ? 1 : dosePulse + 1;
        }

        /// <summary>
        ///     操作提交后标记为求解中.
        /// </summary>
        public void MarkSolving()
        {
            Status = SolutionSolveStatus.Solving;
        }

        /// <summary>
        ///     应用后台求解更新.
        /// </summary>
        /// <param name="update">
        ///     求解更新.
        /// </param>
        public void ApplyUpdate(SolutionUpdate update)
        {
            State = update.State;
            Snapshot = update.Snapshot;
            StateRevision = update.StateRevision;
            CanUndo = update.CanUndo;
            CanRedo = update.CanRedo;
            failureReason = update.FailureReason ?? string.Empty;
            SolutionSolveStatus nextStatus;
            if (update.IsConverged && update.Snapshot != null)
            {
                EquilibriumSnapshot current = update.Snapshot;
                volumeLiters = current.VolumeLiters;
                ionicStrength = current.IonicStrength;
                dissolvedParticleCount = 0;
                precipitateCount = 0;
                ReadOnlySpan<double> amounts = current.Amounts.Span;
                for (int species = 0; species < catalog.SpeciesCount; species++)
                {
                    SpeciesInfo info = catalog.GetSpecies(species);
                    if (info.Phase == SpeciesPhase.Aqueous && amounts[species] > 1e-12)
                    {
                        dissolvedParticleCount++;
                    }
                    else if (info.Phase == SpeciesPhase.Solid && amounts[species] > 1e-12)
                    {
                        precipitateCount++;
                    }
                }

                SolutionColor = SolutionAppearanceService.ComputeSolutionColor(catalog, current);
                PrecipitateLayers = SolutionAppearanceService.ComputePrecipitateLayers(catalog, current);
                HasPrecipitate = precipitateCount > 0;
                nextStatus = SolutionSolveStatus.Ready;
            }
            else
            {
                volumeLiters = 0;
                ionicStrength = 0;
                dissolvedParticleCount = 0;
                precipitateCount = 0;
                SolutionColor = ClearWaterColor;
                PrecipitateLayers = Array.Empty<PrecipitateLayer>();
                HasPrecipitate = false;
                nextStatus = SolutionSolveStatus.NotConverged;
            }

            bool statusChanged = status != nextStatus;
            if (statusChanged)
            {
                Status = nextStatus;
            }

            OnPropertyChanged(nameof(VolumeLiters));
            OnPropertyChanged(nameof(PrecipitateCount));
            OnPropertyChanged(nameof(FailureReason));
            if (!statusChanged)
            {
                OnPropertyChanged(nameof(VolumeText));
                OnPropertyChanged(nameof(VolumeValueText));
                OnPropertyChanged(nameof(IonicStrengthText));
                OnPropertyChanged(nameof(IonicStrengthValueText));
                OnPropertyChanged(nameof(DissolvedParticlesText));
                OnPropertyChanged(nameof(DissolvedParticlesValueText));
                OnPropertyChanged(nameof(PrecipitateText));
                OnPropertyChanged(nameof(PrecipitateValueText));
                OnPropertyChanged(nameof(PhText));
                OnPropertyChanged(nameof(StatusBadgeText));
                OnPropertyChanged(nameof(Subtitle));
            }
        }

        /// <summary>
        ///     开始重命名.
        /// </summary>
        public void BeginRename()
        {
            EditName = Name;
            IsEditingName = true;
        }

        /// <summary>
        ///     提交重命名: 去首尾空白, 空名称回退, 最长 48 字符.
        /// </summary>
        public void CommitRename()
        {
            string trimmed = EditName?.Trim() ?? string.Empty;
            if (trimmed.Length > 48)
            {
                trimmed = trimmed.Substring(0, 48);
            }

            if (trimmed.Length > 0)
            {
                Name = trimmed;
            }

            EditName = Name;
            IsEditingName = false;
        }

        /// <summary>
        ///     取消重命名.
        /// </summary>
        public void CancelRename()
        {
            EditName = Name;
            IsEditingName = false;
        }

        private string BuildReadySubtitle()
        {
            string text = volumeLiters.ToString("F3", CultureInfo.InvariantCulture) + " L · " +
                          dissolvedParticleCount.ToString(CultureInfo.InvariantCulture) + " 种粒子";
            if (precipitateCount > 0)
            {
                text += " · 沉淀 " + precipitateCount.ToString(CultureInfo.InvariantCulture) + " 种";
            }

            return text;
        }
    }
}
