using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using HydroLibra.Chemistry;
using HydroLibra.Equilibrium;
using HydroLibra.Operations;
using HydroLibra.Services;
using HydroLibra.Simulation;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     单个溶液的独立模拟时间线: 片段集合、总时长与签名.
    /// </summary>
    public sealed class SolutionTimelineViewModel : ViewModelBase
    {
        private readonly ChemicalCatalog catalog;
        private readonly Func<NeutralSubstance?> defaultSubstanceProvider;
        private string signature = string.Empty;
        private string totalDurationText = "总时长 0.000 s";

        /// <summary>
        ///     构造时间线并创建默认滴加段.
        /// </summary>
        /// <param name="catalog">
        ///     化学目录.
        /// </param>
        /// <param name="defaultSubstanceProvider">
        ///     默认物质提供器, 取操作面板当前配对.
        /// </param>
        public SolutionTimelineViewModel(ChemicalCatalog catalog, Func<NeutralSubstance?> defaultSubstanceProvider)
        {
            this.catalog = catalog;
            this.defaultSubstanceProvider = defaultSubstanceProvider;
            AddDoseSegmentCommand = new RelayCommand(AddDoseSegment);
            AddPauseSegmentCommand = new RelayCommand(AddPauseSegment);
            AddDefaultDoseSegment();
            RefreshState();
        }

        private SolutionTimelineViewModel(ChemicalCatalog catalog, Func<NeutralSubstance?> defaultSubstanceProvider, bool createDefault)
        {
            this.catalog = catalog;
            this.defaultSubstanceProvider = defaultSubstanceProvider;
            AddDoseSegmentCommand = new RelayCommand(AddDoseSegment);
            AddPauseSegmentCommand = new RelayCommand(AddPauseSegment);
        }

        /// <summary>
        ///     时间线片段集合.
        /// </summary>
        public ObservableCollection<ChartSegmentViewModel> Segments { get; } = new ObservableCollection<ChartSegmentViewModel>();

        /// <summary>
        ///     时间线发生任何编辑后触发.
        /// </summary>
        public event Action? Changed;

        /// <summary>
        ///     时间线签名, 用于模拟缓存键.
        /// </summary>
        public string Signature => signature;

        /// <summary>
        ///     总时长文本.
        /// </summary>
        public string TotalDurationText
        {
            get => totalDurationText;
            private set => SetProperty(ref totalDurationText, value);
        }

        /// <summary>
        ///     是否没有任何片段.
        /// </summary>
        public bool IsEmpty => Segments.Count == 0;

        /// <summary>
        ///     是否存在滴加段.
        /// </summary>
        public bool HasDoseSegment
        {
            get
            {
                foreach (ChartSegmentViewModel segment in Segments)
                {
                    if (!segment.IsPause)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        /// <summary>
        ///     添加滴加段命令.
        /// </summary>
        public ICommand AddDoseSegmentCommand { get; }

        /// <summary>
        ///     添加暂停段命令.
        /// </summary>
        public ICommand AddPauseSegmentCommand { get; }

        /// <summary>
        ///     添加默认滴加段, 物质取操作面板当前配对.
        /// </summary>
        public void AddDoseSegment()
        {
            NeutralSubstance? substance = defaultSubstanceProvider();
            if (substance == null)
            {
                return;
            }

            AddDoseSegment
            (
                substance,
                OperationMode.Amount,
                "0.5",
                ChartSegmentViewModel.AmountRateUnits[0],
                "0.100",
                ChartSegmentViewModel.ConcentrationUnits[0],
                "100"
            );
        }

        /// <summary>
        ///     按指定参数添加滴加段.
        /// </summary>
        /// <param name="substance">
        ///     滴加物质.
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
        public void AddDoseSegment
        (
            NeutralSubstance substance,
            OperationMode mode,
            string rateText,
            string rateUnit,
            string concentrationText,
            string concentrationUnit,
            string durationText
        )
        {
            ChartSegmentViewModel segment = new ChartSegmentViewModel
            (
                catalog,
                substance,
                mode,
                rateText,
                rateUnit,
                concentrationText,
                concentrationUnit,
                durationText,
                HandleSegmentChanged,
                HandleSegmentRemoved,
                NoopPick
            );
            Segments.Add(segment);
            RefreshState();
        }

        /// <summary>
        ///     添加暂停段.
        /// </summary>
        public void AddPauseSegment()
        {
            AddPauseSegment("10");
        }

        /// <summary>
        ///     按指定时长添加暂停段.
        /// </summary>
        /// <param name="durationText">
        ///     时长文本.
        /// </param>
        public void AddPauseSegment(string durationText)
        {
            ChartSegmentViewModel segment = new ChartSegmentViewModel
            (
                catalog,
                null,
                OperationMode.Amount,
                "0",
                ChartSegmentViewModel.AmountRateUnits[0],
                "0.100",
                ChartSegmentViewModel.ConcentrationUnits[0],
                durationText,
                HandleSegmentChanged,
                HandleSegmentRemoved,
                NoopPick
            );
            Segments.Add(segment);
            RefreshState();
        }

        /// <summary>
        ///     移动片段位置.
        /// </summary>
        /// <param name="fromIndex">
        ///     源索引.
        /// </param>
        /// <param name="toIndex">
        ///     目标索引.
        /// </param>
        public void MoveSegment(int fromIndex, int toIndex)
        {
            if (fromIndex < 0 || fromIndex >= Segments.Count || toIndex < 0 || toIndex >= Segments.Count || fromIndex == toIndex)
            {
                return;
            }

            Segments.Move(fromIndex, toIndex);
            RefreshState();
        }

        /// <summary>
        ///     移除指定片段.
        /// </summary>
        /// <param name="segment">
        ///     片段.
        /// </param>
        public void RemoveSegment(ChartSegmentViewModel segment)
        {
            if (Segments.Remove(segment))
            {
                RefreshState();
            }
        }

        /// <summary>
        ///     复制时间线.
        /// </summary>
        /// <returns>
        ///     独立的时间线副本.
        /// </returns>
        public SolutionTimelineViewModel Clone()
        {
            SolutionTimelineViewModel copy = new SolutionTimelineViewModel(catalog, defaultSubstanceProvider, false);
            foreach (ChartSegmentViewModel segment in Segments)
            {
                ChartSegmentViewModel cloned = segment.Clone(copy.HandleSegmentChanged, copy.HandleSegmentRemoved, NoopPick);
                copy.Segments.Add(cloned);
            }

            copy.RefreshState();
            return copy;
        }

        /// <summary>
        ///     构建模拟请求.
        /// </summary>
        /// <param name="settings">
        ///     当前全局设置.
        /// </param>
        /// <param name="baseState">
        ///     基准状态.
        /// </param>
        /// <param name="request">
        ///     模拟请求.
        /// </param>
        /// <param name="error">
        ///     错误信息.
        /// </param>
        /// <param name="totalDuration">
        ///     总时长, 单位 s.
        /// </param>
        /// <returns>
        ///     是否成功.
        /// </returns>
        public bool TryBuildRequest
        (
            EquilibriumSettings settings,
            SolutionState baseState,
            out SimulationRequest? request,
            out string error,
            out double totalDuration
        )
        {
            request = null;
            error = string.Empty;
            totalDuration = 0;
            if (Segments.Count == 0)
            {
                error = "请添加滴加段";
                return false;
            }

            List<SimulationSegment> simulationSegments = new List<SimulationSegment>();
            foreach (ChartSegmentViewModel segment in Segments)
            {
                if (!segment.TryBuildSegment(out SimulationSegment? built, out error) || built == null)
                {
                    return false;
                }

                simulationSegments.Add(built);
                totalDuration += built.DurationSeconds;
            }

            if (!(totalDuration > 0) || !double.IsFinite(totalDuration))
            {
                error = "时间线总时长必须大于 0.";
                return false;
            }

            request = new SimulationRequest
            {
                BaseState = baseState,
                Settings = settings,
                Timeline = new SimulationTimeline(simulationSegments),
                DurationSeconds = totalDuration,
                MaxSamples = 1024,
                RelativeTolerance = 5e-4,
                InitialSampleCount = 65,
                MaxSampleStepSeconds = totalDuration / 240.0
            };
            return true;
        }

        private void AddDefaultDoseSegment()
        {
            NeutralSubstance? substance = defaultSubstanceProvider();
            if (substance == null)
            {
                return;
            }

            ChartSegmentViewModel segment = new ChartSegmentViewModel
            (
                catalog,
                substance,
                OperationMode.Amount,
                "0.5",
                ChartSegmentViewModel.AmountRateUnits[0],
                "0.100",
                ChartSegmentViewModel.ConcentrationUnits[0],
                "100",
                HandleSegmentChanged,
                HandleSegmentRemoved,
                NoopPick
            );
            Segments.Add(segment);
        }

        private void HandleSegmentChanged()
        {
            RefreshState();
        }

        private void HandleSegmentRemoved(ChartSegmentViewModel segment)
        {
            RemoveSegment(segment);
        }

        private static void NoopPick(ChartSegmentViewModel segment)
        {
        }

        private void RefreshState()
        {
            for (int index = 0; index < Segments.Count; index++)
            {
                Segments[index].UpdateIndex(index + 1);
            }

            double total = 0;
            List<string> parts = new List<string>(Segments.Count + 1);
            foreach (ChartSegmentViewModel segment in Segments)
            {
                parts.Add(segment.BuildSignaturePart());
                if (NumberFormatter.TryParse(segment.DurationText, out double duration) && double.IsFinite(duration) && duration > 0)
                {
                    total += duration;
                }
            }

            signature = string.Join("|", parts) + "#" + total.ToString("R", CultureInfo.InvariantCulture);
            TotalDurationText = "总时长 " + total.ToString("F3", CultureInfo.InvariantCulture) + " s";
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(HasDoseSegment));
            Changed?.Invoke();
        }
    }
}
