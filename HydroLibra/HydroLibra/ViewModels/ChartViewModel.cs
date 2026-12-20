using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using HydroLibra.Chemistry;
using HydroLibra.Equilibrium;
using HydroLibra.Models;
using HydroLibra.Operations;
using HydroLibra.Services;
using HydroLibra.Simulation;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     单个图像视图视图模型: 绑定溶液 / 时间线、曲线、坐标轴、模拟调度与精确读数.
    /// </summary>
    public sealed class ChartViewModel : PanelViewModelBase
    {
        private readonly ChemicalCatalog catalog;
        private readonly SolutionComputeService service;
        private readonly MainWindowViewModel main;
        private readonly List<ChartSpeciesChoiceViewModel> allSpeciesChoices = new List<ChartSpeciesChoiceViewModel>();
        private readonly DispatcherTimer debounceTimer;
        private readonly DispatcherTimer evaluationTimer;
        private readonly Stopwatch simulationWatch = new Stopwatch();
        private readonly StringBuilder cacheKeyBuilder = new StringBuilder();
        private bool followActive;
        private SolutionItemViewModel? boundSolution;
        private SolutionTimelineViewModel? subscribedTimeline;
        private ChartTimelineProxy? timelineProxy;
        private SimulationResult? simulationResult;
        private int resultVersion;
        private SimulationRequest? currentRequest;
        private string activeCacheKey = string.Empty;
        private bool isSimulating;
        private bool isComplete;
        private bool reachedMaxSamples;
        private bool isStatusWarning;
        private string statusText = "等待溶液求解";
        private string feedbackText = string.Empty;
        private bool isFeedbackError;
        private string rangeHintText = string.Empty;
        private double simulationDuration;
        private bool hasResult;
        private int nextCurveSlot;
        private ChartAxisScale yScale = ChartAxisScale.NegativeLog;
        private bool xLog;
        private bool isPinned;
        private bool cursorActive;
        private double cursorTime;
        private EquilibriumSnapshot? cursorSnapshot;
        private int? nearestCurveSlot;
        private double? pendingEvaluationTime;
        private long evaluationRequestId;
        private double viewXMin;
        private double viewXMax = 100;
        private double viewYMin;
        private double viewYMax = 1;
        private bool yManual;
        private bool userModifiedX;
        private string xMinText = "0";
        private string xMaxText = "100";
        private string yMinText = string.Empty;
        private string yMaxText = string.Empty;
        private bool isCurveAddOpen;
        private string speciesSearchText = string.Empty;
        private bool disposed;
        private int curvesRevision;
        private bool autoYCacheValid;
        private int autoYCacheResultVersion = -1;
        private ChartAxisScale autoYCacheScale;
        private double autoYCacheXMin;
        private double autoYCacheXMax;
        private int autoYCacheCurvesRevision = -1;
        private double autoYCacheYMin;
        private double autoYCacheYMax;

        /// <summary>
        ///     构造图像面板视图模型.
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
        /// <param name="followActive">
        ///     是否跟随激活溶液.
        /// </param>
        public ChartViewModel
        (
            ChemicalCatalog catalog,
            SolutionComputeService service,
            MainWindowViewModel main,
            bool followActive = true
        )
        {
            this.catalog = catalog;
            this.service = service;
            this.main = main;
            this.followActive = followActive;
            ChartId = Guid.NewGuid();
            Title = "图像";
            NewImageWindowCommand = main.NewImageWindowCommand;
            SubstancePicker = new SubstancePickerViewModel(catalog);
            SegmentEditor = new SegmentEditorViewModel(catalog);
            debounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            debounceTimer.Tick += (_, _) =>
            {
                debounceTimer.Stop();
                RunScheduledSimulation();
            };
            evaluationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            evaluationTimer.Tick += (_, _) => OnEvaluationTick();
            OpenDoseSegmentCommand = new RelayCommand(() => OpenSegmentEditor(false));
            OpenSolutionSegmentCommand = new RelayCommand(() => OpenSegmentEditor(true));
            OpenPauseSegmentCommand = new RelayCommand(OpenPauseEditor);
            ResimulateCommand = new RelayCommand(Resimulate);
            CancelSimulationCommand = new RelayCommand(CancelSimulation);
            UnpinCommand = new RelayCommand(Unpin);
            OpenCurveAddCommand = new RelayCommand(OpenCurveAdd);
            CloseCurveAddCommand = new RelayCommand(CloseCurveAdd);
            SetLinearScaleCommand = new RelayCommand(() => SetScale(ChartAxisScale.Linear));
            SetLogScaleCommand = new RelayCommand(() => SetScale(ChartAxisScale.Log));
            SetNegativeLogScaleCommand = new RelayCommand(() => SetScale(ChartAxisScale.NegativeLog));
            SetXLinearCommand = new RelayCommand(() => SetXLog(false));
            SetXLogCommand = new RelayCommand(() => SetXLog(true));
            BuildSpeciesChoices();
            main.ActiveSolutionChanged += OnActiveSolutionChanged;
            main.AnySolutionUpdated += OnAnySolutionUpdated;
            main.SettingsChanged += OnSettingsChanged;
            main.Solutions.CollectionChanged += OnSolutionsCollectionChanged;
            BindSolution(followActive ? main.ActiveSolution : main.ActiveSolution, followActive, false);
        }

        /// <inheritdoc />
        public override PanelKind Kind => PanelKind.Chart;

        /// <summary>
        ///     图像视图唯一标识.
        /// </summary>
        public Guid ChartId { get; }

        /// <summary>
        ///     可复用选择弹层视图模型.
        /// </summary>
        public SubstancePickerViewModel SubstancePicker { get; }

        /// <summary>
        ///     时间线片段编辑弹框视图模型.
        /// </summary>
        public SegmentEditorViewModel SegmentEditor { get; }

        /// <summary>
        ///     曲线列表.
        /// </summary>
        public ObservableCollection<ChartCurveViewModel> Curves { get; } = new ObservableCollection<ChartCurveViewModel>();

        /// <summary>
        ///     过滤后的曲线候选物种.
        /// </summary>
        public ObservableCollection<ChartSpeciesChoiceViewModel> FilteredSpeciesChoices { get; } = new ObservableCollection<ChartSpeciesChoiceViewModel>();

        /// <summary>
        ///     当前读数行.
        /// </summary>
        public ObservableCollection<ChartReadoutRowViewModel> ReadoutRows { get; } = new ObservableCollection<ChartReadoutRowViewModel>();

        /// <summary>
        ///     渲染刷新事件.
        /// </summary>
        public event Action? RenderInvalidated;

        /// <summary>
        ///     是否跟随激活溶液.
        /// </summary>
        public bool FollowActive => followActive;

        /// <summary>
        ///     绑定的溶液时间线.
        /// </summary>
        public SolutionTimelineViewModel? Timeline => EffectiveTimeline;

        /// <summary>
        ///     绑定溶液.
        /// </summary>
        public SolutionItemViewModel? BoundSolution => EffectiveSolution;

        /// <summary>
        ///     当前生效绑定溶液.
        /// </summary>
        public SolutionItemViewModel? EffectiveSolution => followActive ? main.ActiveSolution : boundSolution;

        private SolutionTimelineViewModel? EffectiveTimeline => EffectiveSolution?.Timeline;

        /// <summary>
        ///     当前模拟结果.
        /// </summary>
        public SimulationResult? Result => simulationResult;

        /// <summary>
        ///     结果版本号, 每次新结果到达递增.
        /// </summary>
        public int ResultVersion => resultVersion;

        /// <summary>
        ///     当前模拟请求.
        /// </summary>
        public SimulationRequest? CurrentRequest => currentRequest;

        /// <summary>
        ///     模拟总时长, 单位 s.
        /// </summary>
        public double SimulationDuration => simulationDuration;

        /// <summary>
        ///     是否有模拟结果.
        /// </summary>
        public bool HasResult
        {
            get => hasResult;
            private set
            {
                if (SetProperty(ref hasResult, value))
                {
                    OnPropertyChanged(nameof(ShowEmptyOverlay));
                    OnPropertyChanged(nameof(EmptyOverlayText));
                }
            }
        }

        /// <summary>
        ///     是否显示空状态覆盖.
        /// </summary>
        public bool ShowEmptyOverlay => !hasResult;

        /// <summary>
        ///     空状态提示.
        /// </summary>
        public string EmptyOverlayText => isSimulating ? "正在模拟…" : (simulationResult == null ? "暂无模拟结果" : statusText);

        /// <summary>
        ///     状态文本.
        /// </summary>
        public string StatusText
        {
            get => statusText;
            private set
            {
                if (SetProperty(ref statusText, value))
                {
                    OnPropertyChanged(nameof(EmptyOverlayText));
                }
            }
        }

        /// <summary>
        ///     状态是否为警告.
        /// </summary>
        public bool IsStatusWarning
        {
            get => isStatusWarning;
            private set => SetProperty(ref isStatusWarning, value);
        }

        /// <summary>
        ///     是否正在模拟或等待模拟.
        /// </summary>
        public bool IsSimulating
        {
            get => isSimulating;
            private set
            {
                if (SetProperty(ref isSimulating, value))
                {
                    OnPropertyChanged(nameof(EmptyOverlayText));
                    OnPropertyChanged(nameof(CanCancelSimulation));
                }
            }
        }

        /// <summary>
        ///     是否可取消模拟.
        /// </summary>
        public bool CanCancelSimulation => isSimulating;

        /// <summary>
        ///     是否完整完成.
        /// </summary>
        public bool IsComplete
        {
            get => isComplete;
            private set => SetProperty(ref isComplete, value);
        }

        /// <summary>
        ///     是否达到采样上限.
        /// </summary>
        public bool ReachedMaxSamples
        {
            get => reachedMaxSamples;
            private set => SetProperty(ref reachedMaxSamples, value);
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
        ///     范围输入短提示.
        /// </summary>
        public string RangeHintText
        {
            get => rangeHintText;
            private set
            {
                if (SetProperty(ref rangeHintText, value))
                {
                    OnPropertyChanged(nameof(HasRangeHint));
                }
            }
        }

        /// <summary>
        ///     是否有范围提示.
        /// </summary>
        public bool HasRangeHint => !string.IsNullOrEmpty(rangeHintText);

        /// <summary>
        ///     纵轴刻度类型.
        /// </summary>
        public ChartAxisScale YScale => yScale;

        /// <summary>
        ///     是否线性纵轴.
        /// </summary>
        public bool IsLinearScale => yScale == ChartAxisScale.Linear;

        /// <summary>
        ///     是否对数纵轴.
        /// </summary>
        public bool IsLogScale => yScale == ChartAxisScale.Log;

        /// <summary>
        ///     是否负对数纵轴.
        /// </summary>
        public bool IsNegativeLogScale => yScale == ChartAxisScale.NegativeLog;

        /// <summary>
        ///     横轴是否对数.
        /// </summary>
        public bool XLog => xLog;

        /// <summary>
        ///     横轴是否线性.
        /// </summary>
        public bool IsXLinear => !xLog;

        /// <summary>
        ///     横轴是否对数.
        /// </summary>
        public bool IsXLog => xLog;

        /// <summary>
        ///     曲线添加弹层是否打开.
        /// </summary>
        public bool IsCurveAddOpen
        {
            get => isCurveAddOpen;
            private set => SetProperty(ref isCurveAddOpen, value);
        }

        /// <summary>
        ///     候选物种搜索文本.
        /// </summary>
        public string SpeciesSearchText
        {
            get => speciesSearchText;
            set
            {
                if (SetProperty(ref speciesSearchText, value ?? string.Empty))
                {
                    RebuildSpeciesFilter();
                }
            }
        }

        /// <summary>
        ///     是否已固定读数.
        /// </summary>
        public bool IsPinned
        {
            get => isPinned;
            private set
            {
                if (SetProperty(ref isPinned, value))
                {
                    OnPropertyChanged(nameof(IsReadoutPinned));
                }
            }
        }

        /// <summary>
        ///     固定读数框是否显示强调边框.
        /// </summary>
        public bool IsReadoutPinned => isPinned;

        /// <summary>
        ///     游标是否激活.
        /// </summary>
        public bool CursorActive => cursorActive;

        /// <summary>
        ///     游标时刻.
        /// </summary>
        public double CursorTime => cursorTime;

        /// <summary>
        ///     游标精确快照.
        /// </summary>
        public EquilibriumSnapshot? CursorSnapshot => cursorSnapshot;

        /// <summary>
        ///     最近曲线槽位.
        /// </summary>
        public int? NearestCurveSlot => nearestCurveSlot;

        /// <summary>
        ///     读数框是否显示.
        /// </summary>
        public bool ReadoutVisible => cursorActive && cursorSnapshot != null;

        /// <summary>
        ///     读数时刻文本.
        /// </summary>
        public string ReadoutTimeText => cursorActive ? "t = " + NumberFormatter.Format(cursorTime) + " s" : "—";

        /// <summary>
        ///     横轴范围最小文本.
        /// </summary>
        public string XMinText
        {
            get => xMinText;
            set => SetProperty(ref xMinText, value);
        }

        /// <summary>
        ///     横轴范围最大文本.
        /// </summary>
        public string XMaxText
        {
            get => xMaxText;
            set => SetProperty(ref xMaxText, value);
        }

        /// <summary>
        ///     纵轴范围最小文本.
        /// </summary>
        public string YMinText
        {
            get => yMinText;
            set => SetProperty(ref yMinText, value);
        }

        /// <summary>
        ///     纵轴范围最大文本.
        /// </summary>
        public string YMaxText
        {
            get => yMaxText;
            set => SetProperty(ref yMaxText, value);
        }

        /// <summary>
        ///     打开添加滴加段弹框命令.
        /// </summary>
        public ICommand OpenDoseSegmentCommand { get; }

        /// <summary>
        ///     打开添加滴加溶液段弹框命令.
        /// </summary>
        public ICommand OpenSolutionSegmentCommand { get; }

        /// <summary>
        ///     打开添加暂停段弹框命令.
        /// </summary>
        public ICommand OpenPauseSegmentCommand { get; }

        /// <summary>
        ///     重新模拟命令.
        /// </summary>
        public ICommand ResimulateCommand { get; }

        /// <summary>
        ///     取消模拟命令.
        /// </summary>
        public ICommand CancelSimulationCommand { get; }

        /// <summary>
        ///     解除固定命令.
        /// </summary>
        public ICommand UnpinCommand { get; }

        /// <summary>
        ///     打开曲线添加弹层命令.
        /// </summary>
        public ICommand OpenCurveAddCommand { get; }

        /// <summary>
        ///     关闭曲线添加弹层命令.
        /// </summary>
        public ICommand CloseCurveAddCommand { get; }

        /// <summary>
        ///     设置线性纵轴命令.
        /// </summary>
        public ICommand SetLinearScaleCommand { get; }

        /// <summary>
        ///     设置对数纵轴命令.
        /// </summary>
        public ICommand SetLogScaleCommand { get; }

        /// <summary>
        ///     设置负对数纵轴命令.
        /// </summary>
        public ICommand SetNegativeLogScaleCommand { get; }

        /// <summary>
        ///     设置线性横轴命令.
        /// </summary>
        public ICommand SetXLinearCommand { get; }

        /// <summary>
        ///     设置对数横轴命令.
        /// </summary>
        public ICommand SetXLogCommand { get; }

        /// <summary>
        ///     将当前视图降级为绑定当前溶液的独立额外图像视图.
        /// </summary>
        public void DemoteToExtra()
        {
            SolutionItemViewModel? current = EffectiveSolution ?? main.ActiveSolution;
            IsTransient = true;
            BindSolution(current, false, false);
        }

        /// <summary>
        ///     将额外图像视图提升为主图像视图并绑定当前活动溶液.
        /// </summary>
        public void PromoteToMain()
        {
            IsTransient = false;
            BindSolution(main.ActiveSolution, true, true);
        }

        private void OpenSegmentEditor(bool solutionMode)
        {
            NeutralSubstance? initial = main.OperationPanel.CurrentSubstance;
            SegmentEditor.OpenDose(solutionMode, initial, draft =>
            {
                SolutionTimelineViewModel? timeline = EffectiveTimeline;
                if (timeline == null || draft.Substance == null)
                {
                    return;
                }

                timeline.AddDoseSegment
                (
                    draft.Substance,
                    draft.Mode,
                    draft.RateText,
                    draft.RateUnit,
                    draft.ConcentrationText,
                    draft.ConcentrationUnit,
                    draft.DurationText
                );
            });
        }

        private void OpenPauseEditor()
        {
            SegmentEditor.OpenPause(draft =>
            {
                EffectiveTimeline?.AddPauseSegment(draft.DurationText);
            });
        }

        /// <summary>
        ///     开始选择某片段物质.
        /// </summary>
        /// <param name="segment">
        ///     时间线片段.
        /// </param>
        public void BeginPickSubstance(ChartSegmentViewModel segment)
        {
            if (segment.IsPause)
            {
                return;
            }

            SubstancePicker.Open(segment.Substance, picked => segment.SetSubstance(picked));
        }

        /// <summary>
        ///     处理后台模拟完成事件.
        /// </summary>
        /// <param name="args">
        ///     模拟完成参数.
        /// </param>
        public void HandleSimulationCompleted(SimulationCompletedEventArgs args)
        {
            if (args.ChartId != ChartId)
            {
                return;
            }

            if (!string.Equals(args.CacheKey, activeCacheKey, StringComparison.Ordinal))
            {
                return;
            }

            simulationWatch.Stop();
            IsSimulating = false;
            if (!string.IsNullOrEmpty(args.Error))
            {
                IsComplete = false;
                IsStatusWarning = true;
                StatusText = "模拟失败";
                SetFeedback("模拟失败：" + args.Error, true);
                RaiseRenderInvalidated();
                return;
            }

            SimulationResult? result = args.Result;
            if (result == null)
            {
                return;
            }

            simulationResult = result;
            resultVersion++;
            IsComplete = result.IsComplete;
            ReachedMaxSamples = result.ReachedMaxSamples;
            HasResult = result.SampleCount > 0;
            double elapsed = simulationWatch.Elapsed.TotalMilliseconds;
            if (!result.IsComplete)
            {
                IsStatusWarning = true;
                StatusText = "部分点未收敛";
            }
            else if (result.ReachedMaxSamples)
            {
                IsStatusWarning = true;
                StatusText = "已达采样上限";
            }
            else
            {
                IsStatusWarning = false;
                StatusText = "模拟完成 · " + result.SampleCount.ToString(CultureInfo.InvariantCulture) + " 点 · " +
                             elapsed.ToString("F0", CultureInfo.InvariantCulture) + " ms";
            }

            if (Curves.Count == 0 && result.SampleCount > 0)
            {
                TrySelectDefaultCurves();
            }

            if (!userModifiedX)
            {
                viewXMin = 0;
                viewXMax = Math.Max(simulationDuration, 1e-9);
            }

            RefreshRangeTexts();
            if (cursorActive && cursorTime >= 0 && cursorTime <= simulationDuration)
            {
                QueueEvaluation(cursorTime);
            }

            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     处理后台精确求值完成事件.
        /// </summary>
        /// <param name="args">
        ///     求值完成参数.
        /// </param>
        public void HandleEvaluationCompleted(EvaluationCompletedEventArgs args)
        {
            if (args.ChartId != ChartId || args.RequestId != evaluationRequestId)
            {
                return;
            }

            if (args.Snapshot == null)
            {
                if (cursorSnapshot == null)
                {
                    UpdateReadout();
                    RaiseRenderInvalidated();
                }

                return;
            }

            cursorSnapshot = args.Snapshot;
            UpdateReadout();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     设置悬浮游标.
        /// </summary>
        /// <param name="timeSeconds">
        ///     时刻.
        /// </param>
        /// <param name="nearestSlot">
        ///     最近曲线槽位.
        /// </param>
        public void UpdateHover(double timeSeconds, int? nearestSlot)
        {
            if (isPinned || simulationDuration <= 0)
            {
                return;
            }

            double clamped = Math.Clamp(timeSeconds, 0, simulationDuration);
            bool wasActive = cursorActive;
            bool timeChanged = !cursorActive || Math.Abs(clamped - cursorTime) > 1e-12;
            cursorActive = true;
            cursorTime = clamped;
            nearestCurveSlot = nearestSlot;
            if (!wasActive)
            {
                OnPropertyChanged(nameof(CursorActive));
            }

            if (timeChanged)
            {
                QueueEvaluation(clamped);
            }

            OnPropertyChanged(nameof(ReadoutTimeText));
            UpdateNearestHighlight();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     清除悬浮游标.
        /// </summary>
        public void ClearHover()
        {
            if (isPinned || !cursorActive)
            {
                return;
            }

            cursorActive = false;
            nearestCurveSlot = null;
            pendingEvaluationTime = null;
            evaluationTimer.Stop();
            cursorSnapshot = null;
            service.CancelEvaluation(ChartId);
            OnPropertyChanged(nameof(CursorActive));
            UpdateReadout();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     在指定时刻固定读数.
        /// </summary>
        /// <param name="timeSeconds">
        ///     时刻.
        /// </param>
        public void PinAt(double timeSeconds)
        {
            if (simulationDuration <= 0)
            {
                return;
            }

            double clamped = Math.Clamp(timeSeconds, 0, simulationDuration);
            IsPinned = true;
            cursorActive = true;
            cursorTime = clamped;
            nearestCurveSlot = null;
            OnPropertyChanged(nameof(CursorActive));
            QueueEvaluation(clamped);
            OnPropertyChanged(nameof(ReadoutTimeText));
            UpdateNearestHighlight();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     移动固定读数位置.
        /// </summary>
        /// <param name="timeSeconds">
        ///     时刻.
        /// </param>
        public void UpdatePinnedTime(double timeSeconds)
        {
            if (!isPinned || simulationDuration <= 0)
            {
                return;
            }

            double clamped = Math.Clamp(timeSeconds, 0, simulationDuration);
            if (Math.Abs(clamped - cursorTime) <= 1e-12)
            {
                return;
            }

            cursorTime = clamped;
            QueueEvaluation(clamped);
            OnPropertyChanged(nameof(ReadoutTimeText));
            UpdateNearestHighlight();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     解除固定并关闭读数.
        /// </summary>
        public void Unpin()
        {
            if (!isPinned)
            {
                return;
            }

            IsPinned = false;
            cursorActive = false;
            nearestCurveSlot = null;
            pendingEvaluationTime = null;
            evaluationTimer.Stop();
            cursorSnapshot = null;
            service.CancelEvaluation(ChartId);
            OnPropertyChanged(nameof(CursorActive));
            UpdateReadout();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     获取当前视口范围; 自动纵轴时实时计算.
        /// </summary>
        /// <param name="xMin">
        ///     横轴最小.
        /// </param>
        /// <param name="xMax">
        ///     横轴最大.
        /// </param>
        /// <param name="yMin">
        ///     纵轴最小.
        /// </param>
        /// <param name="yMax">
        ///     纵轴最大.
        /// </param>
        public void GetViewRange(out double xMin, out double xMax, out double yMin, out double yMax)
        {
            xMin = viewXMin;
            xMax = viewXMax;
            if (!(xMax > xMin))
            {
                xMax = xMin + 1;
            }

            if (yManual && viewYMax > viewYMin)
            {
                yMin = viewYMin;
                yMax = viewYMax;
            }
            else
            {
                ComputeAutoYRange(xMin, xMax, out yMin, out yMax);
                viewYMin = yMin;
                viewYMax = yMax;
            }
        }

        /// <summary>
        ///     围绕锚点缩放横轴.
        /// </summary>
        /// <param name="anchorTime">
        ///     锚点时刻.
        /// </param>
        /// <param name="factor">
        ///     缩放因子, 小于 1 为放大.
        /// </param>
        public void ZoomXAt(double anchorTime, double factor)
        {
            if (simulationDuration <= 0 || factor <= 0 || !double.IsFinite(factor))
            {
                return;
            }

            double span = viewXMax - viewXMin;
            if (span <= 0)
            {
                return;
            }

            double minimumSpan = Math.Max(1e-9, simulationDuration * 1e-4);
            double newSpan = Math.Clamp(span * factor, minimumSpan, simulationDuration);
            double newMin = anchorTime - (anchorTime - viewXMin) * (newSpan / span);
            double newMax = newMin + newSpan;
            if (newMin < 0)
            {
                newMin = 0;
                newMax = newSpan;
            }

            if (newMax > simulationDuration)
            {
                newMax = simulationDuration;
                newMin = Math.Max(0, newMax - newSpan);
            }

            viewXMin = newMin;
            viewXMax = newMax;
            userModifiedX = true;
            RangeHintText = string.Empty;
            RefreshRangeTexts();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     平移横轴.
        /// </summary>
        /// <param name="deltaTime">
        ///     时刻增量.
        /// </param>
        public void PanXBy(double deltaTime)
        {
            if (simulationDuration <= 0)
            {
                return;
            }

            double span = viewXMax - viewXMin;
            double newMin = viewXMin + deltaTime;
            if (newMin < 0)
            {
                newMin = 0;
            }

            if (newMin + span > simulationDuration)
            {
                newMin = Math.Max(0, simulationDuration - span);
            }

            viewXMin = newMin;
            viewXMax = newMin + span;
            userModifiedX = true;
            RefreshRangeTexts();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     围绕锚点缩放纵轴.
        /// </summary>
        /// <param name="anchorValue">
        ///     锚点刻度值.
        /// </param>
        /// <param name="factor">
        ///     缩放因子.
        /// </param>
        public void ZoomYAt(double anchorValue, double factor)
        {
            if (factor <= 0 || !double.IsFinite(factor))
            {
                return;
            }

            GetViewRange(out _, out _, out double currentMin, out double currentMax);
            double span = currentMax - currentMin;
            if (!(span > 0))
            {
                return;
            }

            double newSpan = Math.Max(span * factor, 1e-12);
            double newMin = anchorValue - (anchorValue - currentMin) * (newSpan / span);
            double newMax = newMin + newSpan;
            if (!double.IsFinite(newMin) || !double.IsFinite(newMax))
            {
                return;
            }

            yManual = true;
            viewYMin = newMin;
            viewYMax = newMax;
            RangeHintText = string.Empty;
            RefreshRangeTexts();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     平移纵轴.
        /// </summary>
        /// <param name="deltaValue">
        ///     刻度增量.
        /// </param>
        public void PanYBy(double deltaValue)
        {
            if (deltaValue == 0)
            {
                return;
            }

            GetViewRange(out _, out _, out double currentMin, out double currentMax);
            yManual = true;
            viewYMin = currentMin + deltaValue;
            viewYMax = currentMax + deltaValue;
            RefreshRangeTexts();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     恢复自动纵轴与默认横轴范围.
        /// </summary>
        public void ResetViewport()
        {
            viewXMin = 0;
            viewXMax = Math.Max(simulationDuration, 1e-9);
            userModifiedX = false;
            yManual = false;
            RangeHintText = string.Empty;
            RefreshRangeTexts();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     提交范围输入框.
        /// </summary>
        public void CommitRangeInputs()
        {
            if (simulationDuration <= 0)
            {
                RefreshRangeTexts();
                return;
            }

            if (!NumberFormatter.TryParse(xMinText, out double parsedXMin) ||
                !NumberFormatter.TryParse(xMaxText, out double parsedXMax) ||
                parsedXMin < 0 || parsedXMin >= parsedXMax || (xLog && parsedXMin <= 0))
            {
                SetFeedback(xLog ? "横轴范围无效：需满足 0 < 下限 < 上限" : "横轴范围无效：需满足 0 ≤ 下限 < 上限", true);
                RefreshRangeTexts();
                return;
            }

            bool yEmpty = string.IsNullOrWhiteSpace(yMinText) && string.IsNullOrWhiteSpace(yMaxText);
            double newYAxisMin = 0;
            double newYAxisMax = 1;
            bool newYManual = false;
            if (!yEmpty)
            {
                if (string.IsNullOrWhiteSpace(yMinText) ||
                    string.IsNullOrWhiteSpace(yMaxText) ||
                    !NumberFormatter.TryParse(yMinText, out double parsedYMin) ||
                    !NumberFormatter.TryParse(yMaxText, out double parsedYMax) ||
                    parsedYMin >= parsedYMax ||
                    (yScale != ChartAxisScale.Linear && parsedYMin <= 0))
                {
                    SetFeedback(yScale == ChartAxisScale.Linear
                        ? "纵轴范围无效：需满足最小值 < 最大值"
                        : "纵轴范围无效：需满足 0 < 最小值 < 最大值", true);
                    RefreshRangeTexts();
                    return;
                }

                newYManual = true;
                if (yScale == ChartAxisScale.Linear)
                {
                    newYAxisMin = parsedYMin;
                    newYAxisMax = parsedYMax;
                }
                else if (yScale == ChartAxisScale.Log)
                {
                    newYAxisMin = Math.Log10(parsedYMin);
                    newYAxisMax = Math.Log10(parsedYMax);
                }
                else
                {
                    newYAxisMin = -Math.Log10(parsedYMax);
                    newYAxisMax = -Math.Log10(parsedYMin);
                }
            }

            RangeHintText = string.Empty;
            viewXMin = parsedXMin;
            viewXMax = parsedXMax;
            userModifiedX = true;
            if (newYManual)
            {
                yManual = true;
                viewYMin = newYAxisMin;
                viewYMax = newYAxisMax;
            }
            else
            {
                yManual = false;
            }

            RefreshRangeTexts();
            RaiseRenderInvalidated();
        }

        /// <summary>
        ///     释放图像视图.
        /// </summary>
        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            debounceTimer.Stop();
            evaluationTimer.Stop();
            main.ActiveSolutionChanged -= OnActiveSolutionChanged;
            main.AnySolutionUpdated -= OnAnySolutionUpdated;
            main.SettingsChanged -= OnSettingsChanged;
            main.Solutions.CollectionChanged -= OnSolutionsCollectionChanged;
            UnsubscribeTimeline();
            if (boundSolution != null)
            {
                boundSolution.DisplayNameChanged -= UpdateSubtitle;
            }

            service.CancelChart(ChartId);
        }

        /// <summary>
        ///     将浓度转换为指定纵轴刻度值.
        /// </summary>
        /// <param name="scale">
        ///     刻度类型.
        /// </param>
        /// <param name="concentration">
        ///     浓度.
        /// </param>
        /// <returns>
        ///     刻度值; 无效时为 NaN.
        /// </returns>
        public static double ToAxisValue(ChartAxisScale scale, double concentration)
        {
            if (!double.IsFinite(concentration))
            {
                return double.NaN;
            }

            if (scale == ChartAxisScale.Linear)
            {
                return concentration;
            }

            if (concentration <= 0)
            {
                return double.NaN;
            }

            double log = Math.Log10(concentration);
            return scale == ChartAxisScale.Log ? log : -log;
        }

        private void BindSolution(SolutionItemViewModel? solution, bool followActiveMode, bool resetCurves)
        {
            UnsubscribeTimeline();
            if (boundSolution != null)
            {
                boundSolution.DisplayNameChanged -= UpdateSubtitle;
            }

            followActive = followActiveMode;
            boundSolution = solution;
            if (boundSolution != null)
            {
                boundSolution.DisplayNameChanged += UpdateSubtitle;
            }

            SubscribeTimeline();
            OnPropertyChanged(nameof(FollowActive));
            OnPropertyChanged(nameof(BoundSolution));
            OnPropertyChanged(nameof(EffectiveSolution));
            OnPropertyChanged(nameof(Timeline));
            UpdateSubtitle();
            if (resetCurves)
            {
                ResetForNewBinding();
            }
            else
            {
                TrySelectDefaultCurves();
                ScheduleRecompute();
            }
        }

        private void SubscribeTimeline()
        {
            UnsubscribeTimeline();
            SolutionTimelineViewModel? timeline = EffectiveTimeline;
            if (timeline == null)
            {
                return;
            }

            timelineProxy ??= new ChartTimelineProxy(this);
            subscribedTimeline = timeline;
            timeline.Changed += timelineProxy.HandleTimelineChanged;
        }

        private void UnsubscribeTimeline()
        {
            if (subscribedTimeline != null && timelineProxy != null)
            {
                subscribedTimeline.Changed -= timelineProxy.HandleTimelineChanged;
            }

            subscribedTimeline = null;
        }

        private void ResetForNewBinding()
        {
            Curves.Clear();
            curvesRevision++;
            nextCurveSlot = 0;
            simulationResult = null;
            resultVersion++;
            currentRequest = null;
            HasResult = false;
            IsComplete = false;
            ReachedMaxSamples = false;
            simulationDuration = 0;
            yManual = false;
            userModifiedX = false;
            viewXMin = 0;
            viewXMax = 100;
            yMinText = string.Empty;
            yMaxText = string.Empty;
            xMinText = "0";
            xMaxText = "100";
            RangeHintText = string.Empty;
            IsPinned = false;
            cursorActive = false;
            cursorTime = 0;
            cursorSnapshot = null;
            nearestCurveSlot = null;
            pendingEvaluationTime = null;
            evaluationTimer.Stop();
            service.CancelEvaluation(ChartId);
            UpdateReadout();
            TrySelectDefaultCurves();
            ScheduleRecompute();
        }

        private void UpdateSubtitle()
        {
            SolutionItemViewModel? solution = EffectiveSolution;
            if (solution == null)
            {
                Subtitle = string.Empty;
            }
            else if (followActive)
            {
                Subtitle = solution.DisplayName;
            }
            else
            {
                Subtitle = "基于：" + solution.DisplayName;
            }
        }

        private void OnTimelineChanged()
        {
            if (disposed)
            {
                return;
            }

            FeedbackText = string.Empty;
            ScheduleRecompute();
        }

        private void ScheduleRecompute()
        {
            if (disposed)
            {
                return;
            }

            debounceTimer.Stop();
            debounceTimer.Start();
            service.CancelSimulation(ChartId);
            activeCacheKey = string.Empty;
            IsComplete = false;
            IsStatusWarning = false;
            StatusText = "模拟中…";
            IsSimulating = true;
            pendingEvaluationTime = null;
            evaluationTimer.Stop();
            service.CancelEvaluation(ChartId);
            RaiseRenderInvalidated();
        }

        private void RunScheduledSimulation()
        {
            if (disposed)
            {
                return;
            }

            SolutionItemViewModel? solution = EffectiveSolution;
            if (solution == null)
            {
                IsSimulating = false;
                IsStatusWarning = true;
                StatusText = "未绑定溶液";
                SetFeedback("请先选择要模拟的溶液.", true);
                RaiseRenderInvalidated();
                return;
            }

            if (solution.State == null || !solution.IsReady)
            {
                IsSimulating = false;
                IsStatusWarning = !solution.IsSolving;
                StatusText = solution.IsSolving ? "等待溶液求解…" : "当前溶液未收敛";
                RaiseRenderInvalidated();
                return;
            }

            SolutionTimelineViewModel timeline = solution.Timeline;
            if (!timeline.TryBuildRequest(main.Settings, solution.State, out SimulationRequest? request, out string error, out double totalDuration) || request == null)
            {
                IsSimulating = false;
                IsStatusWarning = true;
                StatusText = "时间线无效";
                SetFeedback(error, true);
                RaiseRenderInvalidated();
                return;
            }

            SetFeedback(string.Empty, false);
            string key = BuildCacheKey(solution, timeline, request, totalDuration);
            currentRequest = request;
            simulationDuration = totalDuration;
            activeCacheKey = key;
            if (!userModifiedX)
            {
                viewXMin = 0;
                viewXMax = totalDuration;
            }

            RefreshRangeTexts();
            StatusText = "模拟中…";
            IsStatusWarning = false;
            IsSimulating = true;
            IsComplete = false;
            simulationWatch.Restart();
            service.RunSimulation(ChartId, key, request);
            RaiseRenderInvalidated();
        }

        private string BuildCacheKey(SolutionItemViewModel solution, SolutionTimelineViewModel timeline, SimulationRequest request, double totalDuration)
        {
            cacheKeyBuilder.Clear();
            cacheKeyBuilder.Append(solution.Id.ToString("N")).Append('|');
            cacheKeyBuilder.Append(solution.StateRevision.ToString(CultureInfo.InvariantCulture)).Append('|');
            cacheKeyBuilder.Append(main.SettingsRevision.ToString(CultureInfo.InvariantCulture)).Append('|');
            cacheKeyBuilder.Append(timeline.Signature).Append('|');
            cacheKeyBuilder.Append(totalDuration.ToString("R", CultureInfo.InvariantCulture)).Append('|');
            cacheKeyBuilder.Append(request.MaxSamples.ToString(CultureInfo.InvariantCulture)).Append('|');
            cacheKeyBuilder.Append(request.RelativeTolerance.ToString("R", CultureInfo.InvariantCulture)).Append('|');
            cacheKeyBuilder.Append(request.InitialSampleCount.ToString(CultureInfo.InvariantCulture)).Append('|');
            cacheKeyBuilder.Append(request.MaxSampleStepSeconds.ToString("R", CultureInfo.InvariantCulture));
            return cacheKeyBuilder.ToString();
        }

        private void Resimulate()
        {
            debounceTimer.Stop();
            RunScheduledSimulation();
        }

        private void CancelSimulation()
        {
            debounceTimer.Stop();
            service.CancelSimulation(ChartId);
            activeCacheKey = string.Empty;
            IsSimulating = false;
            IsComplete = false;
            IsStatusWarning = false;
            StatusText = "已取消";
            RaiseRenderInvalidated();
        }

        private void BuildSpeciesChoices()
        {
            allSpeciesChoices.Clear();
            int solventId = catalog.SolventSpeciesId;
            foreach (int speciesId in catalog.AqueousSpeciesIds)
            {
                if (speciesId == solventId)
                {
                    continue;
                }

                SpeciesInfo species = catalog.GetSpecies(speciesId);
                allSpeciesChoices.Add(new ChartSpeciesChoiceViewModel
                (
                    speciesId,
                    ChemicalTextFormatter.FormatSpecies(species),
                    species.Name,
                    "aq",
                    false,
                    species.Id + " " + species.Formula + " " + species.Name,
                    AddSpeciesChoice
                ));
            }

            foreach (int speciesId in catalog.SolidSpeciesIds)
            {
                SpeciesInfo species = catalog.GetSpecies(speciesId);
                allSpeciesChoices.Add(new ChartSpeciesChoiceViewModel
                (
                    speciesId,
                    ChemicalTextFormatter.FormatSpecies(species),
                    species.Name,
                    "s",
                    true,
                    species.Id + " " + species.Formula + " " + species.Name,
                    AddSpeciesChoice
                ));
            }

            RebuildSpeciesFilter();
        }

        private void RebuildSpeciesFilter()
        {
            FilteredSpeciesChoices.Clear();
            string query = speciesSearchText.Trim();
            foreach (ChartSpeciesChoiceViewModel choice in allSpeciesChoices)
            {
                if (query.Length == 0 || choice.SearchText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    FilteredSpeciesChoices.Add(choice);
                }
            }
        }

        private void OpenCurveAdd()
        {
            SpeciesSearchText = string.Empty;
            RebuildSpeciesFilter();
            IsCurveAddOpen = true;
        }

        private void CloseCurveAdd()
        {
            IsCurveAddOpen = false;
        }

        private void AddSpeciesChoice(ChartSpeciesChoiceViewModel choice)
        {
            if (Curves.Count >= 12)
            {
                SetFeedback("最多添加 12 条曲线", true);
                IsCurveAddOpen = false;
                return;
            }

            for (int index = 0; index < Curves.Count; index++)
            {
                if (Curves[index].SpeciesId == choice.SpeciesId)
                {
                    SetFeedback("该物种已在曲线列表中", true);
                    IsCurveAddOpen = false;
                    return;
                }
            }

            AddCurve(choice.SpeciesId);
            SetFeedback(string.Empty, false);
            IsCurveAddOpen = false;
            UpdateReadout();
            RaiseRenderInvalidated();
        }

        private void AddCurve(int speciesId)
        {
            SpeciesInfo species = catalog.GetSpecies(speciesId);
            int slot = nextCurveSlot++;
            string baseHex = SpeciesColorPalette.GetHex(speciesId);
            HashSet<string> usedHex = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ChartCurveViewModel existing in Curves)
            {
                usedHex.Add(existing.ColorHex);
            }

            int fallbackIndex = -1;
            if (usedHex.Contains(baseHex))
            {
                for (int index = 0; index < SpeciesColorPalette.Count; index++)
                {
                    if (!usedHex.Contains(SpeciesColorPalette.HexAt(index)))
                    {
                        fallbackIndex = index;
                        break;
                    }
                }
            }

            ChartCurveViewModel curve = new ChartCurveViewModel
            (
                speciesId,
                ChemicalTextFormatter.FormatSpecies(species),
                species.Name,
                slot,
                fallbackIndex,
                species.Phase == SpeciesPhase.Solid,
                RemoveCurve
            );
            Curves.Add(curve);
            curvesRevision++;
        }

        private void RemoveCurve(ChartCurveViewModel curve)
        {
            if (Curves.Remove(curve))
            {
                curvesRevision++;
                UpdateReadout();
                RaiseRenderInvalidated();
            }
        }

        private void TrySelectDefaultCurves()
        {
            if (Curves.Count > 0)
            {
                return;
            }

            EquilibriumSnapshot? snapshot = EffectiveSolution?.Snapshot;
            if (snapshot == null)
            {
                return;
            }

            int solventId = catalog.SolventSpeciesId;
            List<(int SpeciesId, double Concentration)> candidates = new List<(int, double)>();
            foreach (int speciesId in catalog.AqueousSpeciesIds)
            {
                if (speciesId == solventId)
                {
                    continue;
                }

                double concentration = snapshot.GetConcentration(speciesId);
                if (concentration > 1e-12)
                {
                    candidates.Add((speciesId, concentration));
                }
            }

            candidates.Sort((left, right) => right.Concentration.CompareTo(left.Concentration));
            int take = Math.Min(2, candidates.Count);
            for (int index = 0; index < take; index++)
            {
                AddCurve(candidates[index].SpeciesId);
            }
        }

        private void QueueEvaluation(double timeSeconds)
        {
            if (currentRequest == null || simulationDuration <= 0)
            {
                return;
            }

            pendingEvaluationTime = Math.Clamp(timeSeconds, 0, simulationDuration);
            if (!evaluationTimer.IsEnabled)
            {
                evaluationTimer.Start();
            }
        }

        private void OnEvaluationTick()
        {
            if (disposed || currentRequest == null)
            {
                evaluationTimer.Stop();
                return;
            }

            if (!pendingEvaluationTime.HasValue)
            {
                evaluationTimer.Stop();
                return;
            }

            double time = pendingEvaluationTime.Value;
            pendingEvaluationTime = null;
            evaluationRequestId++;
            service.EvaluateAt(ChartId, evaluationRequestId, currentRequest, time);
        }

        private void UpdateReadout()
        {
            if (cursorActive && cursorSnapshot != null)
            {
                EquilibriumSnapshot snapshot = cursorSnapshot;
                bool rebuild = ReadoutRows.Count != Curves.Count;
                if (!rebuild)
                {
                    for (int index = 0; index < Curves.Count; index++)
                    {
                        if (ReadoutRows[index].SpeciesId != Curves[index].SpeciesId)
                        {
                            rebuild = true;
                            break;
                        }
                    }
                }

                if (rebuild)
                {
                    ReadoutRows.Clear();
                    for (int index = 0; index < Curves.Count; index++)
                    {
                        ChartCurveViewModel curve = Curves[index];
                        ReadoutRows.Add(new ChartReadoutRowViewModel
                        {
                            SpeciesId = curve.SpeciesId,
                            Slot = curve.Slot,
                            Brush = curve.Brush,
                            FormulaText = curve.FormulaText,
                            ValueText = NumberFormatter.Format(snapshot.GetConcentration(curve.SpeciesId)),
                            IsNearest = nearestCurveSlot.HasValue && nearestCurveSlot.Value == curve.Slot
                        });
                    }
                }
                else
                {
                    for (int index = 0; index < Curves.Count; index++)
                    {
                        ChartCurveViewModel curve = Curves[index];
                        ChartReadoutRowViewModel row = ReadoutRows[index];
                        row.ValueText = NumberFormatter.Format(snapshot.GetConcentration(curve.SpeciesId));
                        row.IsNearest = nearestCurveSlot.HasValue && nearestCurveSlot.Value == curve.Slot;
                    }
                }
            }
            else if (ReadoutRows.Count > 0)
            {
                ReadoutRows.Clear();
            }

            OnPropertyChanged(nameof(ReadoutTimeText));
            OnPropertyChanged(nameof(ReadoutVisible));
            OnPropertyChanged(nameof(IsReadoutPinned));
            OnPropertyChanged(nameof(CursorActive));
        }

        private void UpdateNearestHighlight()
        {
            foreach (ChartReadoutRowViewModel row in ReadoutRows)
            {
                row.IsNearest = nearestCurveSlot.HasValue && nearestCurveSlot.Value == row.Slot;
            }
        }

        private void ComputeAutoYRange(double xMin, double xMax, out double yMin, out double yMax)
        {
            if (autoYCacheValid &&
                autoYCacheResultVersion == resultVersion &&
                autoYCacheScale == yScale &&
                autoYCacheXMin == xMin &&
                autoYCacheXMax == xMax &&
                autoYCacheCurvesRevision == curvesRevision)
            {
                yMin = autoYCacheYMin;
                yMax = autoYCacheYMax;
                return;
            }

            ComputeAutoYRangeUncached(xMin, xMax, out yMin, out yMax);
            autoYCacheValid = true;
            autoYCacheResultVersion = resultVersion;
            autoYCacheScale = yScale;
            autoYCacheXMin = xMin;
            autoYCacheXMax = xMax;
            autoYCacheCurvesRevision = curvesRevision;
            autoYCacheYMin = yMin;
            autoYCacheYMax = yMax;
        }

        private void ComputeAutoYRangeUncached(double xMin, double xMax, out double yMin, out double yMax)
        {
            SimulationResult? result = simulationResult;
            if (result == null || result.SampleCount == 0 || Curves.Count == 0)
            {
                if (yScale == ChartAxisScale.Linear)
                {
                    yMin = 0;
                    yMax = 1;
                }
                else
                {
                    yMin = -1;
                    yMax = 1;
                }

                return;
            }

            double minimum = double.PositiveInfinity;
            double maximum = double.NegativeInfinity;
            ReadOnlySpan<double> times = result.Times.Span;
            ReadOnlySpan<double> concentrations = result.Concentrations.Span;
            int speciesCount = result.SpeciesCount;
            foreach (ChartCurveViewModel curve in Curves)
            {
                for (int sample = 0; sample < result.SampleCount; sample++)
                {
                    double time = times[sample];
                    if (time < xMin - 1e-12 || time > xMax + 1e-12)
                    {
                        continue;
                    }

                    double concentration = concentrations[sample * speciesCount + curve.SpeciesId];
                    double axisValue = ToAxisValue(yScale, concentration);
                    if (!double.IsFinite(axisValue))
                    {
                        continue;
                    }

                    if (axisValue < minimum)
                    {
                        minimum = axisValue;
                    }

                    if (axisValue > maximum)
                    {
                        maximum = axisValue;
                    }
                }
            }

            if (!double.IsFinite(minimum) || !double.IsFinite(maximum))
            {
                if (yScale == ChartAxisScale.Linear)
                {
                    yMin = 0;
                    yMax = 1;
                }
                else
                {
                    yMin = -1;
                    yMax = 1;
                }

                return;
            }

            if (yScale == ChartAxisScale.Linear)
            {
                yMin = 0;
                double top = Math.Max(maximum, 0);
                yMax = top > 0 ? top * 1.08 : 1;
                if (yMax <= yMin)
                {
                    yMax = yMin + 1;
                }
            }
            else
            {
                double span = maximum - minimum;
                if (span < 1e-9)
                {
                    span = 1;
                }

                yMin = minimum - span * 0.08;
                yMax = maximum + span * 0.08;
            }
        }

        private void SetScale(ChartAxisScale scale)
        {
            if (yScale == scale)
            {
                return;
            }

            yScale = scale;
            yManual = false;
            RangeHintText = string.Empty;
            OnPropertyChanged(nameof(YScale));
            OnPropertyChanged(nameof(IsLinearScale));
            OnPropertyChanged(nameof(IsLogScale));
            OnPropertyChanged(nameof(IsNegativeLogScale));
            RefreshRangeTexts();
            RaiseRenderInvalidated();
        }

        private void SetXLog(bool value)
        {
            if (xLog == value)
            {
                return;
            }

            xLog = value;
            RangeHintText = string.Empty;
            OnPropertyChanged(nameof(XLog));
            OnPropertyChanged(nameof(IsXLinear));
            OnPropertyChanged(nameof(IsXLog));
            RefreshRangeTexts();
            RaiseRenderInvalidated();
        }

        private void RefreshRangeTexts()
        {
            XMinText = viewXMin.ToString("G6", CultureInfo.InvariantCulture);
            XMaxText = viewXMax.ToString("G6", CultureInfo.InvariantCulture);
            if (!yManual)
            {
                YMinText = string.Empty;
                YMaxText = string.Empty;
                return;
            }

            double yMin;
            double yMax;
            if (yScale == ChartAxisScale.Linear)
            {
                yMin = viewYMin;
                yMax = viewYMax;
            }
            else if (yScale == ChartAxisScale.Log)
            {
                yMin = Math.Pow(10, viewYMin);
                yMax = Math.Pow(10, viewYMax);
            }
            else
            {
                yMin = Math.Pow(10, -viewYMax);
                yMax = Math.Pow(10, -viewYMin);
            }

            YMinText = yMin.ToString("G6", CultureInfo.InvariantCulture);
            YMaxText = yMax.ToString("G6", CultureInfo.InvariantCulture);
        }

        private void SetFeedback(string text, bool isError)
        {
            IsFeedbackError = isError;
            FeedbackText = string.Empty;
            if (!string.IsNullOrEmpty(text))
            {
                main.ShowNotice(text, isError);
            }
        }

        private void RaiseRenderInvalidated()
        {
            RenderInvalidated?.Invoke();
        }

        private void OnActiveSolutionChanged()
        {
            if (disposed)
            {
                return;
            }

            if (followActive)
            {
                BindSolution(main.ActiveSolution, true, true);
            }
        }

        private void OnAnySolutionUpdated(SolutionItemViewModel item)
        {
            if (disposed || !ReferenceEquals(item, EffectiveSolution))
            {
                return;
            }

            TrySelectDefaultCurves();
            ScheduleRecompute();
        }

        private void OnSettingsChanged()
        {
            if (disposed)
            {
                return;
            }

            ScheduleRecompute();
        }

        private void OnSolutionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (disposed || followActive)
            {
                return;
            }

            if (boundSolution != null && !main.Solutions.Contains(boundSolution))
            {
                main.HandleBoundSolutionRemoved(this);
            }
        }

        private sealed class ChartTimelineProxy
        {
            private readonly ChartViewModel owner;

            internal ChartTimelineProxy(ChartViewModel owner)
            {
                this.owner = owner;
            }

            internal void HandleTimelineChanged()
            {
                owner.OnTimelineChanged();
            }
        }
    }
}
