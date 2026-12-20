using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using HydroLibra.Chemistry;
using HydroLibra.Equilibrium;
using HydroLibra.Models;
using HydroLibra.Operations;
using HydroLibra.Services;
using HydroLibra.Views;
using HydroLibra.Views.Dialogs;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     主窗口视图模型: 多溶液、活动溶液、全局设置与右侧宿主协调.
    /// </summary>
    public sealed class MainWindowViewModel : ViewModelBase, IDisposable
    {
        // 窗口级共享状态与面板管理字段.
        /// <summary>
        ///     化学目录.
        /// </summary>
        private readonly ChemicalCatalog catalog;
        /// <summary>
        ///     后台计算服务.
        /// </summary>
        private readonly SolutionComputeService service;
        /// <summary>
        ///     全局浓度表布局.
        /// </summary>
        private readonly ConcentrationTableLayout tableLayout;
        /// <summary>
        ///     独立的额外图像视图列表.
        /// </summary>
        private readonly List<ChartViewModel> extraCharts = new List<ChartViewModel>();
        /// <summary>
        ///     当前激活溶液.
        /// </summary>
        private SolutionItemViewModel? selectedSolution;
        /// <summary>
        ///     主图像视图.
        /// </summary>
        private ChartViewModel? mainChart;
        /// <summary>
        ///     附加的主窗口.
        /// </summary>
        private MainWindow? mainWindow;
        /// <summary>
        ///     当前全局平衡设置.
        /// </summary>
        private EquilibriumSettings settings;
        /// <summary>
        ///     全局设置修订号.
        /// </summary>
        private int settingsRevision;
        /// <summary>
        ///     左侧面板宽度, 单位像素.
        /// </summary>
        private double leftPanelWidth = 400;
        /// <summary>
        ///     右侧面板宽度, 单位像素.
        /// </summary>
        private double rightPanelWidth = 780;
        /// <summary>
        ///     状态栏文本.
        /// </summary>
        private string statusMessage = "就绪";
        /// <summary>
        ///     待逐个显示的提示队列.
        /// </summary>
        private readonly Queue<(string Message, bool IsError)> noticeQueue = new Queue<(string, bool)>();
        /// <summary>
        ///     是否正在逐个显示提示.
        /// </summary>
        private bool showingNotice;
        /// <summary>
        ///     视图模型是否已释放.
        /// </summary>
        private bool disposed;

        /// <summary>
        ///     构造主窗口视图模型.
        /// </summary>
        public MainWindowViewModel()
        {
            // 加载目录并初始化颜色、布局、后台计算服务与各面板视图模型.
            catalog = ChemicalCatalog.LoadDefault();
            SpeciesColorPalette.Initialize(catalog);
            tableLayout = new ConcentrationTableLayout();
            service = new SolutionComputeService(catalog);
            settings = EquilibriumSettings.Default;
            PanelHost = new PanelHostViewModel();
            OperationPanel = new OperationPanelViewModel(catalog, service, this);
            ConcentrationPanel = new ConcentrationPanelViewModel(catalog, tableLayout, this);
            SettingsPanel = new SettingsPanelViewModel(catalog, this);
            WindowManager = new PanelWindowManager(this);

            // 为三个停靠面板注入弹出、返回主窗口与关闭回调.
            ConfigurePanel(OperationPanel);
            ConfigurePanel(ConcentrationPanel);
            ConfigurePanel(SettingsPanel);

            // 订阅停靠宿主属性变化与后台计算服务事件.
            PanelHost.PropertyChanged += OnPanelHostPropertyChanged;
            service.SolutionUpdated += OnSolutionUpdated;
            service.OperationCompleted += OnOperationCompleted;
            service.SimulationCompleted += OnSimulationCompleted;
            service.EvaluationCompleted += OnEvaluationCompleted;

            // 创建各入口按钮与溶液管理命令绑定.
            OpenOperationCommand = new RelayCommand(() => ShowInMain(OperationPanel));
            OpenConcentrationCommand = new RelayCommand(() => ShowInMain(ConcentrationPanel));
            OpenChartCommand = new RelayCommand(OpenChart);
            OpenSettingsCommand = new RelayCommand(() => ShowInMain(SettingsPanel));
            NewSolutionCommand = new AsyncRelayCommand(CreateSolutionAsync);
            CopySolutionCommand = new AsyncRelayCommand(CopyActiveSolutionAsync);
            DeleteSolutionCommand = new AsyncRelayCommand(DeleteActiveSolutionAsync);
            ResetSolutionCommand = new RelayCommand(ResetActiveSolution);
            UndoCommand = new RelayCommand(UndoActiveSolution);
            RedoCommand = new RelayCommand(RedoActiveSolution);
            RenameSolutionCommand = new RelayCommand(() => ActiveSolution?.BeginRename());
            NewImageWindowCommand = new RelayCommand(CreateExtraChartWindow);

            // 创建初始溶液并启动首次后台求解.
            CreateInitialSolution();
        }

        /// <summary>
        ///     化学目录.
        /// </summary>
        public ChemicalCatalog Catalog => catalog;

        /// <summary>
        ///     后台计算服务.
        /// </summary>
        public SolutionComputeService Service => service;

        /// <summary>
        ///     全局浓度表布局.
        /// </summary>
        public ConcentrationTableLayout TableLayout => tableLayout;

        /// <summary>
        ///     右侧面板停靠宿主.
        /// </summary>
        public PanelHostViewModel PanelHost { get; }

        /// <summary>
        ///     操作面板.
        /// </summary>
        public OperationPanelViewModel OperationPanel { get; }

        /// <summary>
        ///     浓度面板.
        /// </summary>
        public ConcentrationPanelViewModel ConcentrationPanel { get; }

        /// <summary>
        ///     设置面板.
        /// </summary>
        public SettingsPanelViewModel SettingsPanel { get; }

        /// <summary>
        ///     独立窗口管理器.
        /// </summary>
        public PanelWindowManager WindowManager { get; }

        /// <summary>
        ///     全部溶液.
        /// </summary>
        public ObservableCollection<SolutionItemViewModel> Solutions { get; } = new ObservableCollection<SolutionItemViewModel>();

        /// <summary>
        ///     当前激活溶液.
        /// </summary>
        public SolutionItemViewModel? ActiveSolution
        {
            get => selectedSolution;
            set
            {
                if (ReferenceEquals(selectedSolution, value))
                {
                    return;
                }

                if (selectedSolution != null)
                {
                    selectedSolution.IsSelected = false;
                }

                // 更新选中标记, 并同步预览、浓度表、命令状态与状态栏.
                selectedSolution = value;
                if (selectedSolution != null)
                {
                    selectedSolution.IsSelected = true;
                }

                OnPropertyChanged();
                OnPropertyChanged(nameof(HasActiveSolution));
                OperationPanel.RefreshPreview();
                ConcentrationPanel.SetSolution(value);
                RefreshActiveCommands();
                ActiveSolutionChanged?.Invoke();
                UpdateIdleStatus();
            }
        }

        /// <summary>
        ///     是否有激活溶液.
        /// </summary>
        public bool HasActiveSolution => selectedSolution != null;

        /// <summary>
        ///     全局设置.
        /// </summary>
        public EquilibriumSettings Settings => settings;

        /// <summary>
        ///     设置修订号.
        /// </summary>
        public int SettingsRevision => settingsRevision;

        /// <summary>
        ///     主图像面板.
        /// </summary>
        public ChartViewModel? MainChart => mainChart;

        /// <summary>
        ///     是否存在独立图像窗口.
        /// </summary>
        public bool HasDetachedCharts => extraCharts.Count > 0;

        /// <summary>
        ///     主窗口标题.
        /// </summary>
        public string WindowTitle => "HydroLibra";

        /// <summary>
        ///     左侧面板宽度.
        /// </summary>
        public double LeftPanelWidth
        {
            get => leftPanelWidth;
            set
            {
                double clamped = Math.Max(value, 340);
                if (SetProperty(ref leftPanelWidth, clamped))
                {
                    LayoutChanged?.Invoke();
                }
            }
        }

        /// <summary>
        ///     右侧面板宽度.
        /// </summary>
        public double RightPanelWidth
        {
            get => rightPanelWidth;
            set
            {
                double clamped = Math.Max(value, 440);
                if (SetProperty(ref rightPanelWidth, clamped))
                {
                    LayoutChanged?.Invoke();
                }
            }
        }

        /// <summary>
        ///     是否可删除当前溶液.
        /// </summary>
        public bool CanDeleteSolution => Solutions.Count > 1;

        /// <summary>
        ///     溶液数量文本.
        /// </summary>
        public string SolutionCountText => Solutions.Count.ToString(CultureInfo.InvariantCulture) + " 个";

        /// <summary>
        ///     删除按钮提示文本.
        /// </summary>
        public string DeleteSolutionToolTip => Solutions.Count > 1 ? "删除当前溶液" : "仅一个溶液时不可删除";

        /// <summary>
        ///     是否有停靠面板.
        /// </summary>
        public bool HasDockedPanel => PanelHost.HasDockedPanel;

        /// <summary>
        ///     当前停靠面板类型.
        /// </summary>
        public PanelKind? ActivePanelKind => PanelHost.ActivePanelKind;

        /// <summary>
        ///     操作面板是否停靠激活.
        /// </summary>
        public bool IsOperationActive => ReferenceEquals(PanelHost.DockedPanel, OperationPanel);

        /// <summary>
        ///     浓度面板是否停靠激活.
        /// </summary>
        public bool IsConcentrationActive => ReferenceEquals(PanelHost.DockedPanel, ConcentrationPanel);

        /// <summary>
        ///     设置面板是否停靠激活.
        /// </summary>
        public bool IsSettingsActive => ReferenceEquals(PanelHost.DockedPanel, SettingsPanel);

        /// <summary>
        ///     图像面板是否停靠激活.
        /// </summary>
        public bool IsChartActive => mainChart != null && ReferenceEquals(PanelHost.DockedPanel, mainChart);

        /// <summary>
        ///     状态栏文本.
        /// </summary>
        public string StatusMessage
        {
            get => statusMessage;
            private set => SetProperty(ref statusMessage, value);
        }

        /// <summary>
        ///     激活溶液变化事件.
        /// </summary>
        public event Action? ActiveSolutionChanged;

        /// <summary>
        ///     任意溶液更新事件.
        /// </summary>
        public event Action<SolutionItemViewModel>? AnySolutionUpdated;

        /// <summary>
        ///     全局设置变化事件.
        /// </summary>
        public event Action? SettingsChanged;

        /// <summary>
        ///     窗口布局变化事件.
        /// </summary>
        public event Action? LayoutChanged;

        /// <summary>
        ///     打开操作面板命令.
        /// </summary>
        public ICommand OpenOperationCommand { get; }

        /// <summary>
        ///     打开浓度面板命令.
        /// </summary>
        public ICommand OpenConcentrationCommand { get; }

        /// <summary>
        ///     打开图像面板命令.
        /// </summary>
        public ICommand OpenChartCommand { get; }

        /// <summary>
        ///     打开设置面板命令.
        /// </summary>
        public ICommand OpenSettingsCommand { get; }

        /// <summary>
        ///     新建溶液命令.
        /// </summary>
        public IAsyncRelayCommand NewSolutionCommand { get; }

        /// <summary>
        ///     复制溶液命令.
        /// </summary>
        public IAsyncRelayCommand CopySolutionCommand { get; }

        /// <summary>
        ///     删除溶液命令.
        /// </summary>
        public IAsyncRelayCommand DeleteSolutionCommand { get; }

        /// <summary>
        ///     重置溶液命令.
        /// </summary>
        public ICommand ResetSolutionCommand { get; }

        /// <summary>
        ///     撤销命令.
        /// </summary>
        public ICommand UndoCommand { get; }

        /// <summary>
        ///     重做命令.
        /// </summary>
        public ICommand RedoCommand { get; }

        /// <summary>
        ///     重命名当前溶液命令.
        /// </summary>
        public ICommand RenameSolutionCommand { get; }

        /// <summary>
        ///     新建额外图像窗口命令.
        /// </summary>
        public ICommand NewImageWindowCommand { get; }

        /// <summary>
        ///     附加主窗口.
        /// </summary>
        /// <param name="window">
        ///     主窗口.
        /// </param>
        public void AttachWindow(MainWindow window)
        {
            mainWindow = window;
            WindowManager.Attach(window);
        }

        /// <summary>
        ///     以模态弹窗形式显示提示, 多个提示按顺序逐个弹出.
        /// </summary>
        /// <param name="message">
        ///     提示内容.
        /// </param>
        /// <param name="isError">
        ///     是否为错误提示.
        /// </param>
        public void ShowNotice(string message, bool isError = false)
        {
            if (string.IsNullOrWhiteSpace(message))
            {
                return;
            }

            // 已在 UI 线程时直接入队, 否则投递到 UI 线程后再入队.
            if (Dispatcher.UIThread.CheckAccess())
            {
                EnqueueNotice(message, isError);
            }
            else
            {
                Dispatcher.UIThread.Post(() => EnqueueNotice(message, isError));
            }
        }

        /// <summary>
        ///     将提示加入队列, 若当前没有正在展示的提示则启动逐个展示流程.
        /// </summary>
        /// <param name="message">
        ///     提示内容.
        /// </param>
        /// <param name="isError">
        ///     是否为错误提示.
        /// </param>
        private void EnqueueNotice(string message, bool isError)
        {
            noticeQueue.Enqueue((message, isError));
            if (!showingNotice)
            {
                showingNotice = true;
                _ = ShowNextNoticeAsync();
            }
        }

        /// <summary>
        ///     按顺序逐个以模态对话框展示提示队列中的提示.
        /// </summary>
        /// <returns>
        ///     表示异步展示过程的任务.
        /// </returns>
        private async Task ShowNextNoticeAsync()
        {
            // 队列非空且未释放时逐条弹出模态提示.
            while (!disposed && noticeQueue.Count > 0)
            {
                (string message, bool isError) = noticeQueue.Dequeue();
                Window? owner = WindowManager.GetNoticeOwner() ?? mainWindow;
                if (owner == null || !owner.IsVisible)
                {
                    continue;
                }

                NoticeDialog dialog = new NoticeDialog(message, isError);
                await dialog.ShowDialog(owner);
            }

            showingNotice = false;
            if (!disposed && noticeQueue.Count > 0)
            {
                showingNotice = true;
                _ = ShowNextNoticeAsync();
            }
        }

        /// <summary>
        ///     应用全局设置.
        /// </summary>
        /// <param name="newSettings">
        ///     新设置.
        /// </param>
        public void ApplySettings(EquilibriumSettings newSettings)
        {
            newSettings.Validate();
            settings = newSettings;
            settingsRevision++;
            // 将所有溶液标记为求解中, 并通知后台服务按新设置重新求解.
            foreach (SolutionItemViewModel solution in Solutions)
            {
                solution.MarkSolving();
            }

            service.UpdateSettings(newSettings);
            SettingsChanged?.Invoke();
            StatusMessage = "设置已更新 · 重新求解中";
        }

        /// <summary>
        ///     弹出置信独窗口请求.
        /// </summary>
        /// <param name="panel">
        ///     面板视图模型.
        /// </param>
        public void RequestPopOut(PanelViewModelBase panel)
        {
            if (ReferenceEquals(panel, mainChart))
            {
                ChartViewModel chart = mainChart!;
                mainChart = null;
                extraCharts.Add(chart);
                chart.DemoteToExtra();
                UpdateCanDock();
                RaisePanelActiveStates();
                WindowManager.ShowDetached(chart);
                return;
            }

            WindowManager.ShowDetached(panel);
        }

        /// <summary>
        ///     停靠面板头部关闭按钮: 收起右视图并保留面板状态.
        /// </summary>
        /// <param name="panel">
        ///     面板视图模型.
        /// </param>
        public void CloseDockedPanel(PanelViewModelBase panel)
        {
            if (ReferenceEquals(PanelHost.DockedPanel, panel))
            {
                PanelHost.Clear();
            }
        }

        /// <summary>
        ///     根据停靠状态更新所有面板的返回与弹出可用性.
        /// </summary>
        public void UpdateCanDock()
        {
            foreach (PanelViewModelBase panel in EnumeratePanels())
            {
                panel.CanDockToMain = panel.IsDetached && !PanelHost.HasDockedPanel;
                bool canPopOut = !panel.IsDetached && !(panel is ChartViewModel chart && chart.IsTransient);
                panel.SetCanPopOut(canPopOut);
            }

            RaisePanelActiveStates();
        }

        /// <summary>
        ///     通知四个入口按钮的激活与独立窗口状态变化.
        /// </summary>
        public void RaisePanelActiveStates()
        {
            OnPropertyChanged(nameof(IsOperationActive));
            OnPropertyChanged(nameof(IsConcentrationActive));
            OnPropertyChanged(nameof(IsSettingsActive));
            OnPropertyChanged(nameof(IsChartActive));
            OnPropertyChanged(nameof(HasDetachedCharts));
            OnPropertyChanged(nameof(HasDockedPanel));
            OnPropertyChanged(nameof(ActivePanelKind));
        }

        /// <summary>
        ///     触发主窗口布局刷新.
        /// </summary>
        public void RaiseLayoutChanged()
        {
            LayoutChanged?.Invoke();
        }

        /// <summary>
        ///     将额外图像视图提升为主图像视图并停靠, 旧主图像视图保留为独立额外窗口.
        /// </summary>
        /// <param name="chart">
        ///     额外图像视图.
        /// </param>
        public void PromoteExtraChartToMain(ChartViewModel chart)
        {
            ChartViewModel? previousMain = mainChart;
            if (previousMain != null && !ReferenceEquals(previousMain, chart))
            {
                extraCharts.Add(previousMain);
                previousMain.DemoteToExtra();
                WindowManager.ShowDetached(previousMain);
            }

            extraCharts.Remove(chart);
            chart.PromoteToMain();
            mainChart = chart;
            PanelHost.Dock(chart);
            UpdateCanDock();
            RaisePanelActiveStates();
            RaiseLayoutChanged();
        }

        /// <summary>
        ///     处理绑定溶液被删除的额外图像视图.
        /// </summary>
        /// <param name="chart">
        ///     图像视图.
        /// </param>
        public void HandleBoundSolutionRemoved(ChartViewModel chart)
        {
            if (extraCharts.Remove(chart))
            {
                WindowManager.CloseDetached(chart);
                chart.Dispose();
                UpdateCanDock();
                RaisePanelActiveStates();
                return;
            }

            if (ReferenceEquals(mainChart, chart))
            {
                if (ReferenceEquals(PanelHost.DockedPanel, chart))
                {
                    PanelHost.Clear();
                }

                mainChart = null;
                chart.Dispose();
                UpdateCanDock();
                RaisePanelActiveStates();
                RaiseLayoutChanged();
            }
        }

        /// <summary>
        ///     用户关闭独立图像窗口: 销毁该图像视图, 不自动停靠.
        /// </summary>
        /// <param name="chart">
        ///     图像视图.
        /// </param>
        public void HandleDetachedChartClosed(ChartViewModel chart)
        {
            HandleBoundSolutionRemoved(chart);
        }

        /// <summary>
        ///     带确认对话框删除指定溶液.
        /// </summary>
        /// <param name="item">
        ///     溶液.
        /// </param>
        public async Task DeleteSolutionWithConfirmAsync(SolutionItemViewModel? item)
        {
            if (item == null || Solutions.Count <= 1)
            {
                return;
            }

            bool confirmed = await ShowConfirmDialogAsync("删除溶液", "确定要删除“" + item.DisplayName + "”吗？此操作不可撤销。", "删除");
            if (!confirmed || !Solutions.Contains(item))
            {
                return;
            }

            DeleteSolutionInternal(item);
        }

        /// <summary>
        ///     释放视图模型.
        /// </summary>
        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            OperationPanel.StopHold();
            WindowManager.CloseAll();
            if (mainChart != null)
            {
                mainChart.Dispose();
            }

            foreach (ChartViewModel chart in extraCharts)
            {
                chart.Dispose();
            }

            extraCharts.Clear();
            service.Dispose();
        }

        /// <summary>
        ///     处理窗口关闭请求.
        /// </summary>
        public void HandleMainWindowClosing()
        {
            OperationPanel.StopHold();
            foreach (SolutionItemViewModel solution in Solutions)
            {
                solution.CancelRename();
            }

            WindowManager.CloseAll();
        }

        /// <summary>
        ///     为面板注入弹出、停靠回主窗口与关闭回调.
        /// </summary>
        /// <param name="panel">
        ///     面板视图模型.
        /// </param>
        private void ConfigurePanel(PanelViewModelBase panel)
        {
            panel.RequestPopOut = RequestPopOut;
            panel.RequestDockToMain = p => WindowManager.ReturnToMain(p);
            panel.RequestClose = CloseDockedPanel;
        }

        /// <summary>
        ///     创建并配置图像视图模型.
        /// </summary>
        /// <param name="followActive">
        ///     是否跟随当前激活溶液.
        /// </param>
        /// <returns>
        ///     图像视图模型.
        /// </returns>
        private ChartViewModel CreateChart(bool followActive)
        {
            ChartViewModel chart = new ChartViewModel(catalog, service, this, followActive);
            ConfigurePanel(chart);
            return chart;
        }

        /// <summary>
        ///     将面板停靠到右侧宿主; 若该面板已停靠则切换为收起状态.
        /// </summary>
        /// <param name="panel">
        ///     面板视图模型.
        /// </param>
        private void ShowInMain(PanelViewModelBase panel)
        {
            // 已停靠的面板再次触发入口按钮时收起右侧视图.
            if (ReferenceEquals(PanelHost.DockedPanel, panel))
            {
                PanelHost.Clear();
                UpdateCanDock();
                RaisePanelActiveStates();
                return;
            }

            if (panel.IsDetached)
            {
                WindowManager.CloseDetached(panel);
                panel.IsDetached = false;
            }

            PanelHost.Dock(panel);
            UpdateCanDock();
            RaisePanelActiveStates();
        }

        /// <summary>
        ///     打开或切换主图像面板.
        /// </summary>
        private void OpenChart()
        {
            if (mainChart == null)
            {
                mainChart = CreateChart(true);
            }

            ShowInMain(mainChart);
        }

        /// <summary>
        ///     为当前激活溶液新建一个独立图像窗口.
        /// </summary>
        private void CreateExtraChartWindow()
        {
            SolutionItemViewModel? active = ActiveSolution;
            if (active == null)
            {
                return;
            }

            ChartViewModel chart = CreateChart(false);
            chart.IsTransient = true;
            extraCharts.Add(chart);
            UpdateCanDock();
            WindowManager.ShowDetached(chart, true);
            StatusMessage = "已新建独立图像窗口";
        }

        /// <summary>
        ///     创建初始溶液 1 并请求后台按 1 L 纯水初始化.
        /// </summary>
        private void CreateInitialSolution()
        {
            SolutionItemViewModel item = new SolutionItemViewModel(catalog, "溶液 1", () => OperationPanel.CurrentSubstance);
            Solutions.Add(item);
            NotifySolutionCollectionChanged();
            ActiveSolution = item;
            item.MarkSolving();
            service.CreateSolution(item.Id, 1.0);
        }

        /// <summary>
        ///     弹窗输入名称后新建溶液并激活.
        /// </summary>
        /// <returns>
        ///     表示异步操作的任务.
        /// </returns>
        private async Task CreateSolutionAsync()
        {
            string defaultName = NextName("溶液");
            string? name = await ShowNamingDialogAsync("新建溶液", defaultName);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            // 去除首尾空白后注册到溶液集合与后台服务.
            string trimmed = name.Trim();
            SolutionItemViewModel item = new SolutionItemViewModel(catalog, trimmed, () => OperationPanel.CurrentSubstance);
            Solutions.Add(item);
            NotifySolutionCollectionChanged();
            ActiveSolution = item;
            item.MarkSolving();
            service.CreateSolution(item.Id, 1.0);
            StatusMessage = "已新建 " + trimmed;
        }

        /// <summary>
        ///     弹窗输入名称后复制当前激活溶液并激活副本.
        /// </summary>
        /// <returns>
        ///     表示异步操作的任务.
        /// </returns>
        private async Task CopyActiveSolutionAsync()
        {
            SolutionItemViewModel? source = ActiveSolution;
            if (source == null)
            {
                return;
            }

            string defaultName = NextCopyName(source.DisplayName);
            string? name = await ShowNamingDialogAsync("复制溶液", defaultName);
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            // 复制当前时间线, 并在后台服务中复制求解状态.
            string trimmed = name.Trim();
            SolutionItemViewModel copy = new SolutionItemViewModel(catalog, trimmed, source.Timeline.Clone());
            Solutions.Add(copy);
            NotifySolutionCollectionChanged();
            ActiveSolution = copy;
            copy.MarkSolving();
            service.DuplicateSolution(source.Id, copy.Id);
            StatusMessage = "已复制为 " + trimmed;
        }

        /// <summary>
        ///     带确认对话框删除当前激活溶液.
        /// </summary>
        /// <returns>
        ///     表示异步操作的任务.
        /// </returns>
        private async Task DeleteActiveSolutionAsync()
        {
            await DeleteSolutionWithConfirmAsync(ActiveSolution);
        }

        /// <summary>
        ///     删除指定溶液, 移除后按需切换激活溶液并通知后台服务删除.
        /// </summary>
        /// <param name="item">
        ///     待删除的溶液.
        /// </param>
        private void DeleteSolutionInternal(SolutionItemViewModel item)
        {
            int index = Solutions.IndexOf(item);
            if (index < 0 || Solutions.Count <= 1)
            {
                return;
            }

            // 若删除的是激活溶液, 优先选择原位置或末尾的溶液作为新激活项.
            bool wasActive = ReferenceEquals(item, ActiveSolution);
            Solutions.Remove(item);
            NotifySolutionCollectionChanged();
            service.DeleteSolution(item.Id);
            if (wasActive)
            {
                int nextIndex = Math.Min(index, Solutions.Count - 1);
                ActiveSolution = Solutions[nextIndex];
            }

            StatusMessage = "已删除 " + item.DisplayName;
        }

        /// <summary>
        ///     将当前激活溶液重置为 1 L 纯水.
        /// </summary>
        private void ResetActiveSolution()
        {
            SolutionItemViewModel? active = ActiveSolution;
            if (active == null)
            {
                return;
            }

            active.MarkSolving();
            service.ResetSolution(active.Id);
            StatusMessage = "已重置为 1 L 纯水";
        }

        /// <summary>
        ///     撤销当前激活溶液的一步操作.
        /// </summary>
        private void UndoActiveSolution()
        {
            SolutionItemViewModel? active = ActiveSolution;
            if (active == null || !active.CanUndo)
            {
                return;
            }

            active.MarkSolving();
            service.Undo(active.Id);
        }

        /// <summary>
        ///     重做当前激活溶液的一步操作.
        /// </summary>
        private void RedoActiveSolution()
        {
            SolutionItemViewModel? active = ActiveSolution;
            if (active == null || !active.CanRedo)
            {
                return;
            }

            active.MarkSolving();
            service.Redo(active.Id);
        }

        /// <summary>
        ///     枚举操作、浓度、设置、主图像与全部额外图像面板.
        /// </summary>
        /// <returns>
        ///     面板视图模型序列.
        /// </returns>
        private IEnumerable<PanelViewModelBase> EnumeratePanels()
        {
            yield return OperationPanel;
            yield return ConcentrationPanel;
            yield return SettingsPanel;
            if (mainChart != null)
            {
                yield return mainChart;
            }

            foreach (ChartViewModel chart in extraCharts)
            {
                yield return chart;
            }
        }

        /// <summary>
        ///     生成不与现有溶液重名的新溶液名称.
        /// </summary>
        /// <param name="prefix">
        ///     名称前缀.
        /// </param>
        /// <returns>
        ///     带递增编号且唯一的名称.
        /// </returns>
        private string NextName(string prefix)
        {
            int index = 1;
            while (true)
            {
                string candidate = prefix + " " + index.ToString(CultureInfo.InvariantCulture);
                if (!Solutions.Any(solution => string.Equals(solution.Name, candidate, StringComparison.Ordinal)))
                {
                    return candidate;
                }

                index++;
            }
        }

        /// <summary>
        ///     生成不与现有溶液重名的副本名称, 并控制长度不超过 48 个字符.
        /// </summary>
        /// <param name="baseName">
        ///     源溶液名称.
        /// </param>
        /// <returns>
        ///     唯一的副本名称.
        /// </returns>
        private string NextCopyName(string baseName)
        {
            string candidate = baseName + " 副本";
            if (candidate.Length > 48)
            {
                candidate = candidate.Substring(0, 48);
            }

            if (!Solutions.Any(solution => string.Equals(solution.Name, candidate, StringComparison.Ordinal)))
            {
                return candidate;
            }

            // 首次副本重名时追加从 2 递增的编号, 必要时截断原名称长度.
            int index = 2;
            while (true)
            {
                string suffix = " 副本 " + index.ToString(CultureInfo.InvariantCulture);
                string root = baseName;
                if (root.Length + suffix.Length > 48)
                {
                    root = root.Substring(0, Math.Max(1, 48 - suffix.Length));
                }

                string numbered = root + suffix;
                if (!Solutions.Any(solution => string.Equals(solution.Name, numbered, StringComparison.Ordinal)))
                {
                    return numbered;
                }

                index++;
            }
        }

        /// <summary>
        ///     通知溶液数量、删除可用性与删除按钮提示文本相关属性变化.
        /// </summary>
        private void NotifySolutionCollectionChanged()
        {
            OnPropertyChanged(nameof(CanDeleteSolution));
            OnPropertyChanged(nameof(SolutionCountText));
            OnPropertyChanged(nameof(DeleteSolutionToolTip));
        }

        /// <summary>
        ///     通知与激活溶液相关的命令状态属性变化.
        /// </summary>
        private void RefreshActiveCommands()
        {
            OnPropertyChanged(nameof(ActiveSolution));
        }

        /// <summary>
        ///     依据当前激活溶液的求解状态更新空闲状态栏文本.
        /// </summary>
        private void UpdateIdleStatus()
        {
            // 无激活溶液或已收敛时显示就绪, 求解中与未收敛显示对应提示.
            SolutionItemViewModel? active = ActiveSolution;
            if (active == null)
            {
                StatusMessage = "就绪";
            }
            else if (active.IsSolving)
            {
                StatusMessage = "求解中…";
            }
            else if (active.IsNotConverged)
            {
                StatusMessage = "平衡求解未收敛";
            }
            else
            {
                StatusMessage = "就绪";
            }
        }

        /// <summary>
        ///     以模态命名对话框获取用户输入的名称.
        /// </summary>
        /// <param name="title">
        ///     对话框标题.
        /// </param>
        /// <param name="defaultName">
        ///     默认名称.
        /// </param>
        /// <returns>
        ///     用户确认的名称; 取消或主窗口未附加时返回 null.
        /// </returns>
        private async Task<string?> ShowNamingDialogAsync(string title, string defaultName)
        {
            Window? owner = mainWindow;
            if (owner == null)
            {
                return null;
            }

            NamingDialog dialog = new NamingDialog(title, defaultName);
            return await dialog.ShowDialog<string?>(owner);
        }

        /// <summary>
        ///     以模态确认对话框获取用户确认结果.
        /// </summary>
        /// <param name="title">
        ///     对话框标题.
        /// </param>
        /// <param name="message">
        ///     确认内容.
        /// </param>
        /// <param name="confirmText">
        ///     确认按钮文本.
        /// </param>
        /// <returns>
        ///     用户确认时返回 true; 取消或主窗口未附加时返回 false.
        /// </returns>
        private async Task<bool> ShowConfirmDialogAsync(string title, string message, string confirmText)
        {
            Window? owner = mainWindow;
            if (owner == null)
            {
                return false;
            }

            ConfirmDialog dialog = new ConfirmDialog(title, message, confirmText);
            return await dialog.ShowDialog<bool>(owner);
        }

        /// <summary>
        ///     响应停靠宿主的活动面板或停靠状态变化, 刷新面板可用性与布局.
        /// </summary>
        /// <param name="sender">
        ///     事件源.
        /// </param>
        /// <param name="e">
        ///     属性变化事件参数.
        /// </param>
        private void OnPanelHostPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(PanelHostViewModel.DockedPanel) || e.PropertyName == nameof(PanelHostViewModel.HasDockedPanel))
            {
                UpdateCanDock();
                RaisePanelActiveStates();
                LayoutChanged?.Invoke();
            }
        }

        /// <summary>
        ///     响应后台操作完成事件, 更新操作面板反馈与状态栏.
        /// </summary>
        /// <param name="solutionId">
        ///     操作所属溶液标识.
        /// </param>
        /// <param name="outcome">
        ///     操作结果.
        /// </param>
        private void OnOperationCompleted(Guid solutionId, OperationOutcome outcome)
        {
            if (disposed)
            {
                return;
            }

            OperationPanel.HandleOperationCompleted(solutionId, outcome);
            if (OperationPanel.HasFeedback)
            {
                StatusMessage = OperationPanel.FeedbackText;
            }
        }

        /// <summary>
        ///     响应后台溶液更新事件, 应用结果并在必要时刷新激活面板.
        /// </summary>
        /// <param name="update">
        ///     溶液求解更新载荷.
        /// </param>
        private void OnSolutionUpdated(SolutionUpdate update)
        {
            if (disposed)
            {
                return;
            }

            SolutionItemViewModel? item = Solutions.FirstOrDefault(solution => solution.Id == update.SolutionId);
            if (item == null)
            {
                return;
            }

            item.ApplyUpdate(update);
            // 仅当更新属于当前激活溶液时刷新操作面板、浓度表与状态栏.
            if (ReferenceEquals(item, ActiveSolution))
            {
                OperationPanel.RefreshPreview();
                ConcentrationPanel.RefreshSolution();
                if (!item.IsReady)
                {
                    StatusMessage = "平衡求解未收敛";
                }
                else if (!OperationPanel.HasFeedback)
                {
                    StatusMessage = "求解完成";
                }
            }

            AnySolutionUpdated?.Invoke(item);
        }

        /// <summary>
        ///     将模拟完成事件分发给主图像与全部额外图像视图.
        /// </summary>
        /// <param name="args">
        ///     模拟完成事件参数.
        /// </param>
        private void OnSimulationCompleted(SimulationCompletedEventArgs args)
        {
            if (disposed)
            {
                return;
            }

            mainChart?.HandleSimulationCompleted(args);
            foreach (ChartViewModel chart in extraCharts)
            {
                chart.HandleSimulationCompleted(args);
            }
        }

        /// <summary>
        ///     将精确求值完成事件分发给主图像与全部额外图像视图.
        /// </summary>
        /// <param name="args">
        ///     精确求值完成事件参数.
        /// </param>
        private void OnEvaluationCompleted(EvaluationCompletedEventArgs args)
        {
            if (disposed)
            {
                return;
            }

            mainChart?.HandleEvaluationCompleted(args);
            foreach (ChartViewModel chart in extraCharts)
            {
                chart.HandleEvaluationCompleted(args);
            }
        }
    }
}
