using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HydroLibra.ViewModels;

namespace HydroLibra.Views
{
    /// <summary>
    ///     图像面板视图: 响应式绘图区布局、分段编辑器与曲线添加面板动画、时间线卡片拖拽排序.
    /// </summary>
    public partial class ChartPanelView : UserControl
    {
        /// <summary>
        ///     时间线卡片的拖拽快照, 缓存卡片控件、对应分段、平移变换及纵向几何信息.
        /// </summary>
        private sealed class TimelineCard
        {
            /// <summary>
            ///     卡片外框控件.
            /// </summary>
            internal Control Card { get; init; } = null!;

            /// <summary>
            ///     卡片对应的图表分段视图模型.
            /// </summary>
            internal ChartSegmentViewModel Segment { get; init; } = null!;

            /// <summary>
            ///     卡片使用的纵向平移变换, 拖拽与让位动画修改其 Y 值.
            /// </summary>
            internal TranslateTransform Transform { get; init; } = null!;

            /// <summary>
            ///     卡片在时间线容器中的顶部位置 (DIP).
            /// </summary>
            internal double Top { get; init; }

            /// <summary>
            ///     卡片高度 (DIP).
            /// </summary>
            internal double Height { get; init; }

            /// <summary>
            ///     当前动画偏移量 (DIP), 用于连续动画之间平滑衔接.
            /// </summary>
            internal double CurrentOffset { get; set; }
        }

        /// <summary>
        ///     当前附加的图像面板视图模型.
        /// </summary>
        private ChartViewModel? attachedViewModel;

        /// <summary>
        ///     当前是否采用左右并排布局, 为 null 表示尚未计算过.
        /// </summary>
        private bool? plotSideLayout;

        /// <summary>
        ///     按时间线分段顺序收集的卡片快照集合.
        /// </summary>
        private readonly List<TimelineCard> timelineCards = new List<TimelineCard>();

        /// <summary>
        ///     正在运行的时间线卡片偏移动画句柄.
        /// </summary>
        private AnimationHandle? timelineOffsetAnimation;

        /// <summary>
        ///     时间线指针拖拽状态: 是否已按下、是否进入拖拽、起止槽位与纵向位移.
        /// </summary>
        private bool timelinePointerPressed;
        private bool timelineDragging;
        private int timelineDragFrom;
        private int timelineDragTarget;
        private double timelineDragStartY;
        private double timelineDragDeltaY;

        /// <summary>
        ///     相邻时间线卡片之间的默认间距 (DIP).
        /// </summary>
        private double timelineGap = 6;

        /// <summary>
        ///     当前被拖拽的卡片控件及其纵向平移变换.
        /// </summary>
        private Control? timelineDragCard;
        private TranslateTransform? timelineDragTransform;

        /// <summary>
        ///     拖拽期间被临时抬高层级的视觉树祖先控件, 结束后恢复原层级.
        /// </summary>
        private readonly List<Control> timelineRaisedControls = new List<Control>();

        /// <summary>
        ///     构造图像面板视图.
        /// </summary>
        public ChartPanelView()
        {
            InitializeComponent();
            DataContextChanged += (_, _) => AttachViewModel(DataContext as ChartViewModel);
            AttachedToVisualTree += (_, _) =>
            {
                AttachViewModel(DataContext as ChartViewModel);
                ViewAnimations.PlayEntrance(RootContent, 0, 1, 8, 180);
                plotSideLayout = null;
                Dispatcher.UIThread.Post(UpdatePlotLayout, DispatcherPriority.Loaded);
            };
            DetachedFromVisualTree += (_, _) => AttachViewModel(null);
            CanvasIsland.SizeChanged += (_, _) => UpdatePlotLayout();
            TimelineItems.AddHandler(InputElement.PointerPressedEvent, OnTimelinePointerPressed, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
            TimelineItems.AddHandler(InputElement.PointerMovedEvent, OnTimelinePointerMoved, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
            TimelineItems.AddHandler(InputElement.PointerReleasedEvent, OnTimelinePointerReleased, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
            TimelineItems.AddHandler(InputElement.PointerCaptureLostEvent, OnTimelinePointerCaptureLost, RoutingStrategies.Tunnel | RoutingStrategies.Bubble, true);
        }

        /// <summary>
        ///     根据画布岛可用宽度切换绘图区与读数面板的左右并排或上下堆叠布局.
        /// </summary>
        private void UpdatePlotLayout()
        {
            if (PlotAreaGrid == null || CanvasIsland == null || Canvas == null || ReadoutPanel == null)
            {
                return;
            }

            double islandWidth = CanvasIsland.Bounds.Width;
            if (!(islandWidth > 0))
            {
                return;
            }

            double innerWidth = islandWidth - 34;
            bool side = innerWidth >= 620;
            if (plotSideLayout == side)
            {
                return;
            }

            plotSideLayout = side;
            // 宽布局: 左侧画布伸展, 右侧固定宽度读数面板与画布并排.
            if (side)
            {
                ColumnDefinitions columns = new ColumnDefinitions();
                columns.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
                columns.Add(new ColumnDefinition(new GridLength(8, GridUnitType.Pixel)));
                columns.Add(new ColumnDefinition(new GridLength(200, GridUnitType.Pixel)));
                RowDefinitions rows = new RowDefinitions();
                rows.Add(new RowDefinition(new GridLength(1, GridUnitType.Star)));
                PlotAreaGrid.ColumnDefinitions = columns;
                PlotAreaGrid.RowDefinitions = rows;
                PlotAreaGrid.Height = 350;
                Grid.SetRow(Canvas, 0);
                Grid.SetColumn(Canvas, 0);
                Grid.SetRow(ReadoutPanel, 0);
                Grid.SetColumn(ReadoutPanel, 2);
                ReadoutPanel.Width = 200;
                ReadoutPanel.Height = double.NaN;
                ReadoutPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
                ReadoutPanel.VerticalAlignment = VerticalAlignment.Stretch;
            }
            // 窄布局: 画布在上、固定高度读数面板在下.
            else
            {
                ColumnDefinitions columns = new ColumnDefinitions();
                columns.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
                RowDefinitions rows = new RowDefinitions();
                rows.Add(new RowDefinition(new GridLength(350, GridUnitType.Pixel)));
                rows.Add(new RowDefinition(new GridLength(8, GridUnitType.Pixel)));
                rows.Add(new RowDefinition(new GridLength(96, GridUnitType.Pixel)));
                PlotAreaGrid.ColumnDefinitions = columns;
                PlotAreaGrid.RowDefinitions = rows;
                PlotAreaGrid.Height = double.NaN;
                Grid.SetRow(Canvas, 0);
                Grid.SetColumn(Canvas, 0);
                Grid.SetRow(ReadoutPanel, 2);
                Grid.SetColumn(ReadoutPanel, 0);
                ReadoutPanel.Width = double.NaN;
                ReadoutPanel.Height = 96;
                ReadoutPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
                ReadoutPanel.VerticalAlignment = VerticalAlignment.Stretch;
            }
        }

        /// <summary>
        ///     切换视图模型绑定, 同时订阅主视图模型与分段编辑器的属性变化.
        /// </summary>
        /// <param name="next">
        ///     待附加的视图模型, 为 null 时仅解除旧订阅.
        /// </param>
        private void AttachViewModel(ChartViewModel? next)
        {
            if (ReferenceEquals(attachedViewModel, next))
            {
                return;
            }

            if (attachedViewModel != null)
            {
                attachedViewModel.PropertyChanged -= OnViewModelPropertyChanged;
                attachedViewModel.SegmentEditor.PropertyChanged -= OnSegmentEditorPropertyChanged;
            }

            attachedViewModel = next;
            if (attachedViewModel != null)
            {
                attachedViewModel.PropertyChanged += OnViewModelPropertyChanged;
                attachedViewModel.SegmentEditor.PropertyChanged += OnSegmentEditorPropertyChanged;
            }
        }

        /// <summary>
        ///     视图模型属性变化时, 在添加曲线面板打开后播放入场动画.
        /// </summary>
        private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(ChartViewModel.IsCurveAddOpen) && attachedViewModel != null && attachedViewModel.IsCurveAddOpen)
            {
                Dispatcher.UIThread.Post(() => ViewAnimations.PlayEntrance(CurveAddPanel, 0, 0.97, 4, 120));
            }
        }

        /// <summary>
        ///     分段编辑器属性变化时, 在编辑器打开后播放入场动画.
        /// </summary>
        private void OnSegmentEditorPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(SegmentEditorViewModel.IsOpen) && attachedViewModel != null && attachedViewModel.SegmentEditor.IsOpen)
            {
                Dispatcher.UIThread.Post(() => ViewAnimations.PlayEntrance(SegmentEditorPanel, 0, 0.97, 4, 120));
            }
        }

        /// <inheritdoc />
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key != Key.Escape || DataContext is not ChartViewModel viewModel)
            {
                return;
            }

            // 按界面层级依次关闭分段编辑器、添加曲线面板或取消视口固定.
            if (viewModel.SegmentEditor.IsOpen)
            {
                viewModel.SegmentEditor.Close();
                e.Handled = true;
            }
            else if (viewModel.IsCurveAddOpen)
            {
                viewModel.CloseCurveAddCommand.Execute(null);
                e.Handled = true;
            }
            else if (viewModel.IsPinned)
            {
                viewModel.Unpin();
                e.Handled = true;
            }
        }

        /// <summary>
        ///     处理范围输入框的回车提交, 以及固定状态下的 Esc 取消固定.
        /// </summary>
        private void OnRangeKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                (DataContext as ChartViewModel)?.CommitRangeInputs();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape && DataContext is ChartViewModel viewModel && viewModel.IsPinned)
            {
                viewModel.Unpin();
                e.Handled = true;
            }
        }

        /// <summary>
        ///     范围输入框失焦时提交已输入的范围值.
        /// </summary>
        private void OnRangeLostFocus(object? sender, RoutedEventArgs e)
        {
            (DataContext as ChartViewModel)?.CommitRangeInputs();
        }

        /// <summary>
        ///     点击复位按钮时复位绘图视口.
        /// </summary>
        private void OnResetViewportClick(object? sender, RoutedEventArgs e)
        {
            (DataContext as ChartViewModel)?.ResetViewport();
        }

        /// <summary>
        ///     点击添加曲线面板的背景遮罩时关闭该面板.
        /// </summary>
        private void OnCurveAddBackdropPressed(object? sender, PointerPressedEventArgs e)
        {
            if (ReferenceEquals(e.Source, sender) && DataContext is ChartViewModel viewModel)
            {
                viewModel.CloseCurveAddCommand.Execute(null);
                e.Handled = true;
            }
        }

        /// <summary>
        ///     点击分段编辑面板的背景遮罩时关闭该编辑器.
        /// </summary>
        private void OnSegmentEditorBackdropPressed(object? sender, PointerPressedEventArgs e)
        {
            if (ReferenceEquals(e.Source, sender) && DataContext is ChartViewModel viewModel)
            {
                viewModel.SegmentEditor.Close();
                e.Handled = true;
            }
        }

        /// <summary>
        ///     时间线按下事件: 仅在按下分段拖拽手柄时初始化卡片拖拽并捕获指针.
        /// </summary>
        private void OnTimelinePointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (DataContext is not ChartViewModel viewModel || viewModel.Timeline == null)
            {
                return;
            }

            if (!e.GetCurrentPoint(TimelineItems).Properties.IsLeftButtonPressed || e.Source is not Visual source)
            {
                return;
            }

            Button? handle = FindSelfOrAncestor<Button>(source);
            if (handle == null || !handle.Classes.Contains("segmentDragHandle"))
            {
                return;
            }

            Border? card = FindCard(handle);
            if (card?.DataContext is not ChartSegmentViewModel segment)
            {
                return;
            }

            int index = viewModel.Timeline.Segments.IndexOf(segment);
            if (index < 0)
            {
                return;
            }

            CollectTimelineCards(viewModel.Timeline);
            if (timelineCards.Count != viewModel.Timeline.Segments.Count)
            {
                return;
            }

            // 初始化拖拽状态并捕获指针, 保证快速拖动时仍能持续接收移动与松开事件.
            timelinePointerPressed = true;
            timelineDragging = false;
            timelineDragFrom = index;
            timelineDragTarget = index;
            timelineDragStartY = e.GetPosition(TimelineItems).Y;
            timelineDragDeltaY = 0;
            timelineDragCard = card;
            timelineDragTransform = timelineCards[index].Transform;
            timelineGap = ComputeTimelineGap();
            e.Pointer.Capture(TimelineItems);
            e.Handled = true;
        }

        /// <summary>
        ///     时间线指针移动事件: 超过拖动阈值后抬升被拖卡片并更新位移与目标槽位.
        /// </summary>
        private void OnTimelinePointerMoved(object? sender, PointerEventArgs e)
        {
            if (!timelinePointerPressed || timelineDragCard == null)
            {
                return;
            }

            double delta = ClampTimelineDragDelta(e.GetPosition(TimelineItems).Y - timelineDragStartY);
            if (!timelineDragging)
            {
                if (Math.Abs(delta) < 4)
                {
                    return;
                }

                // 超过阈值后进入拖拽状态, 抬升视觉层级并降低不透明度以示区分.
                timelineDragging = true;
                RaiseTimelineDragLayer(timelineDragCard);
                timelineDragCard.Opacity = 0.94;
            }

            timelineDragDeltaY = delta;
            if (timelineDragTransform != null)
            {
                timelineDragTransform.Y = delta;
            }

            UpdateTimelineDragTarget();
            e.Handled = true;
        }

        /// <summary>
        ///     计算被拖卡片允许纵向移动的最小与最大位移, 防止其超出所有卡片的总范围.
        /// </summary>
        /// <param name="minDelta">
        ///     向上允许的最大位移 (负数或 0).
        /// </param>
        /// <param name="maxDelta">
        ///     向下允许的最大位移 (正数或 0).
        /// </param>
        /// <returns>
        ///     是否成功计算位移边界.
        /// </returns>
        private bool TryGetTimelineDragBounds(out double minDelta, out double maxDelta)
        {
            minDelta = 0;
            maxDelta = 0;
            if (timelineDragFrom < 0 || timelineDragFrom >= timelineCards.Count)
            {
                return false;
            }

            double minTop = double.PositiveInfinity;
            double maxBottom = double.NegativeInfinity;
            foreach (TimelineCard card in timelineCards)
            {
                if (card.Top < minTop)
                {
                    minTop = card.Top;
                }

                double bottom = card.Top + card.Height;
                if (bottom > maxBottom)
                {
                    maxBottom = bottom;
                }
            }

            TimelineCard dragged = timelineCards[timelineDragFrom];
            minDelta = minTop - dragged.Top;
            maxDelta = maxBottom - (dragged.Top + dragged.Height);
            if (maxDelta < minDelta)
            {
                maxDelta = minDelta;
            }

            return true;
        }

        /// <summary>
        ///     将拖拽纵向位移限制在允许范围内.
        /// </summary>
        /// <param name="delta">
        ///     原始纵向位移 (DIP).
        /// </param>
        /// <returns>
        ///     裁剪后的纵向位移 (DIP).
        /// </returns>
        private double ClampTimelineDragDelta(double delta)
        {
            return TryGetTimelineDragBounds(out double minDelta, out double maxDelta)
                ? Math.Clamp(delta, minDelta, maxDelta)
                : delta;
        }

        /// <summary>
        ///     临时抬升被拖卡片及其视觉树祖先的层级, 避免拖动时被相邻卡片遮挡.
        /// </summary>
        /// <param name="card">
        ///     被拖拽的卡片控件.
        /// </param>
        private void RaiseTimelineDragLayer(Control card)
        {
            RestoreTimelineDragLayer();
            Control? current = card;
            while (current != null && !ReferenceEquals(current, TimelineItems))
            {
                timelineRaisedControls.Add(current);
                current = current.GetVisualParent() as Control;
            }

            foreach (Control control in timelineRaisedControls)
            {
                control.ZIndex = 200;
            }
        }

        /// <summary>
        ///     恢复被抬升控件的原始层级并清空记录.
        /// </summary>
        private void RestoreTimelineDragLayer()
        {
            foreach (Control control in timelineRaisedControls)
            {
                control.ZIndex = 0;
            }

            timelineRaisedControls.Clear();
        }

        /// <summary>
        ///     时间线指针松开事件: 发生过拖动则完成换位, 否则仅重置拖拽状态.
        /// </summary>
        private void OnTimelinePointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (!timelinePointerPressed)
            {
                return;
            }

            bool dragged = timelineDragging;
            int from = timelineDragFrom;
            int target = timelineDragTarget;
            timelinePointerPressed = false;
            e.Pointer.Capture(null);
            if (dragged)
            {
                FinishTimelineDrag(from, target);
            }
            else
            {
                ResetTimelineDragState();
            }

            e.Handled = true;
        }

        /// <summary>
        ///     指针捕获丢失事件: 重置拖拽状态并停止偏移动画、还原卡片位置.
        /// </summary>
        private void OnTimelinePointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            if (!timelinePointerPressed)
            {
                return;
            }

            bool dragged = timelineDragging;
            ResetTimelineDragState();
            if (dragged)
            {
                StopTimelineOffsetTimer();
                foreach (TimelineCard item in timelineCards)
                {
                    item.Transform.Y = 0;
                    item.CurrentOffset = 0;
                }
            }
        }

        /// <summary>
        ///     收集时间线卡片的视觉信息, 并按分段顺序生成拖拽快照集合.
        /// </summary>
        /// <param name="timeline">
        ///     当前方案的时间线视图模型.
        /// </param>
        private void CollectTimelineCards(SolutionTimelineViewModel timeline)
        {
            // 先建立分段到 segmentCard 外框的映射, 再按分段顺序生成快照.
            timelineCards.Clear();
            Dictionary<ChartSegmentViewModel, Border> map = new Dictionary<ChartSegmentViewModel, Border>();
            foreach (Border border in TimelineItems.GetVisualDescendants().OfType<Border>())
            {
                if (border.Classes.Contains("segmentCard") && border.DataContext is ChartSegmentViewModel segment)
                {
                    map[segment] = border;
                }
            }

            foreach (ChartSegmentViewModel segment in timeline.Segments)
            {
                if (!map.TryGetValue(segment, out Border? border))
                {
                    continue;
                }

                Point? topLeft = border.TranslatePoint(default, TimelineItems);
                TranslateTransform transform = border.RenderTransform as TranslateTransform ?? new TranslateTransform();
                if (!ReferenceEquals(border.RenderTransform, transform))
                {
                    border.RenderTransform = transform;
                }

                timelineCards.Add(new TimelineCard
                {
                    Card = border,
                    Segment = segment,
                    Transform = transform,
                    Top = topLeft?.Y ?? 0,
                    Height = border.Bounds.Height
                });
            }
        }

        /// <summary>
        ///     根据前两张卡片的实际位置推算卡片间距, 无法推算时回退为默认值.
        /// </summary>
        /// <returns>
        ///     相邻卡片的纵向间距 (DIP).
        /// </returns>
        private double ComputeTimelineGap()
        {
            if (timelineCards.Count >= 2)
            {
                double gap = timelineCards[1].Top - (timelineCards[0].Top + timelineCards[0].Height);
                if (gap > 0 && gap < 40)
                {
                    return gap;
                }
            }

            return 6;
        }

        /// <summary>
        ///     按被拖卡片中心的纵向位置计算目标槽位, 目标变化时触发其他卡片的让位动画.
        /// </summary>
        private void UpdateTimelineDragTarget()
        {
            if (timelineDragCard == null || timelineDragFrom >= timelineCards.Count)
            {
                return;
            }

            // 统计中心点位于被拖卡片中心上方的其他卡片数量, 作为目标槽位.
            TimelineCard dragged = timelineCards[timelineDragFrom];
            double center = dragged.Top + dragged.Height * 0.5 + timelineDragDeltaY;
            int target = 0;
            for (int index = 0; index < timelineCards.Count; index++)
            {
                if (index == timelineDragFrom)
                {
                    continue;
                }

                TimelineCard card = timelineCards[index];
                if (center > card.Top + card.Height * 0.5)
                {
                    target++;
                }
            }

            if (TryGetTimelineDragBounds(out double minDelta, out double maxDelta))
            {
                if (timelineDragDeltaY <= minDelta + 0.01)
                {
                    target = 0;
                }
                else if (timelineDragDeltaY >= maxDelta - 0.01)
                {
                    target = timelineCards.Count - 1;
                }
            }

            if (target == timelineDragTarget)
            {
                return;
            }

            // 被跨越的卡片沿拖拽反方向让出一个卡片高度加间距.
            timelineDragTarget = target;
            double shift = dragged.Height + timelineGap;
            double[] targets = new double[timelineCards.Count];
            for (int index = 0; index < timelineCards.Count; index++)
            {
                if (index == timelineDragFrom)
                {
                    targets[index] = timelineDragDeltaY;
                    continue;
                }

                if (timelineDragFrom < target && index > timelineDragFrom && index <= target)
                {
                    targets[index] = -shift;
                }
                else if (target < timelineDragFrom && index >= target && index < timelineDragFrom)
                {
                    targets[index] = shift;
                }
            }

            AnimateTimelineOffsets(targets, timelineDragFrom, 180);
        }

        /// <summary>
        ///     以三次缓出曲线将时间线卡片纵向偏移量过渡到目标值, 跳过被拖卡片的位移设置.
        /// </summary>
        /// <param name="targets">
        ///     各卡片的目标纵向偏移量数组.
        /// </param>
        /// <param name="skipIndex">
        ///     需要跳过位移设置的卡片索引, 传入负值表示不跳过.
        /// </param>
        /// <param name="durationMilliseconds">
        ///     动画时长 (毫秒), 小于等于 0 时立即生效.
        /// </param>
        private void AnimateTimelineOffsets(double[] targets, int skipIndex, int durationMilliseconds)
        {
            StopTimelineOffsetTimer();
            int count = Math.Min(targets.Length, timelineCards.Count);
            double[] starts = new double[timelineCards.Count];
            for (int index = 0; index < timelineCards.Count; index++)
            {
                starts[index] = timelineCards[index].CurrentOffset;
            }

            if (durationMilliseconds <= 0)
            {
                for (int index = 0; index < count; index++)
                {
                    timelineCards[index].CurrentOffset = targets[index];
                    if (index != skipIndex)
                    {
                        timelineCards[index].Transform.Y = targets[index];
                    }
                }

                return;
            }

            AnimationHandle? handle = null;
            handle = UiAnimationScheduler.Start(durationMilliseconds, progress =>
            {
                if (progress >= 1)
                {
                    for (int index = 0; index < count && index < timelineCards.Count; index++)
                    {
                        timelineCards[index].CurrentOffset = targets[index];
                        if (index != skipIndex)
                        {
                            timelineCards[index].Transform.Y = targets[index];
                        }
                    }

                    if (ReferenceEquals(timelineOffsetAnimation, handle))
                    {
                        timelineOffsetAnimation = null;
                    }

                    return;
                }

                // 使用三次缓出曲线插值, 被拖卡片由指针位置直接控制而不参与动画.
                double eased = 1 - Math.Pow(1 - progress, 3);
                for (int index = 0; index < count && index < timelineCards.Count; index++)
                {
                    double value = starts[index] + (targets[index] - starts[index]) * eased;
                    timelineCards[index].CurrentOffset = value;
                    if (index != skipIndex)
                    {
                        timelineCards[index].Transform.Y = value;
                    }
                }
            });
            timelineOffsetAnimation = handle;
        }

        /// <summary>
        ///     结束时间线拖拽: 记录各分段原位置、清理拖拽视觉状态, 顺序变化时更新视图模型并播放落位动画.
        /// </summary>
        /// <param name="from">
        ///     拖拽起始槽位.
        /// </param>
        /// <param name="target">
        ///     拖拽目标槽位.
        /// </param>
        private void FinishTimelineDrag(int from, int target)
        {
            // 记录各分段拖拽前的视觉顶部位置, 供重排后的落位动画计算起始偏移.
            Dictionary<ChartSegmentViewModel, double> oldTopBySegment = new Dictionary<ChartSegmentViewModel, double>();
            for (int index = 0; index < timelineCards.Count; index++)
            {
                TimelineCard card = timelineCards[index];
                double offset = index == from ? timelineDragDeltaY : card.CurrentOffset;
                oldTopBySegment[card.Segment] = card.Top + offset;
            }

            if (timelineDragCard != null)
            {
                RestoreTimelineDragLayer();
                timelineDragCard.Opacity = 1;
            }

            // 停止偏移动画并还原拖拽时的层级、不透明度与临时位移.
            StopTimelineOffsetTimer();
            foreach (TimelineCard card in timelineCards)
            {
                card.Transform.Y = 0;
                card.CurrentOffset = 0;
            }

            timelinePointerPressed = false;
            timelineDragging = false;
            timelineDragCard = null;
            timelineDragTransform = null;

            if (DataContext is not ChartViewModel viewModel || viewModel.Timeline == null)
            {
                return;
            }

            // 槽位变化时更新分段顺序, 待新布局完成后再播放落位动画.
            if (target != from)
            {
                viewModel.Timeline.MoveSegment(from, target);
                Dispatcher.UIThread.Post(() => PlayTimelineLanding(oldTopBySegment), DispatcherPriority.Loaded);
            }
        }

        /// <summary>
        ///     在视图模型完成重排后, 按各分段旧位置与新布局的差值播放卡片归位动画.
        /// </summary>
        /// <param name="oldTopBySegment">
        ///     分段到其拖拽前视觉顶部位置的映射.
        /// </param>
        private void PlayTimelineLanding(Dictionary<ChartSegmentViewModel, double> oldTopBySegment)
        {
            if (DataContext is not ChartViewModel viewModel || viewModel.Timeline == null)
            {
                return;
            }

            CollectTimelineCards(viewModel.Timeline);
            double[] starts = new double[timelineCards.Count];
            bool any = false;
            for (int index = 0; index < timelineCards.Count; index++)
            {
                TimelineCard card = timelineCards[index];
                if (oldTopBySegment.TryGetValue(card.Segment, out double oldTop))
                {
                    starts[index] = oldTop - card.Top;
                    if (Math.Abs(starts[index]) > 0.5)
                    {
                        any = true;
                    }
                }

                card.CurrentOffset = starts[index];
                card.Transform.Y = starts[index];
            }

            // 新旧位置完全一致时直接清零偏移, 无需播放动画.
            if (!any)
            {
                foreach (TimelineCard card in timelineCards)
                {
                    card.Transform.Y = 0;
                }

                return;
            }

            double[] zeros = new double[timelineCards.Count];
            AnimateTimelineOffsets(zeros, -1, 180);
        }

        /// <summary>
        ///     重置时间线拖拽标记, 恢复被抬升控件的层级与被拖卡片的不透明度.
        /// </summary>
        private void ResetTimelineDragState()
        {
            timelinePointerPressed = false;
            timelineDragging = false;
            RestoreTimelineDragLayer();
            if (timelineDragCard != null)
            {
                timelineDragCard.Opacity = 1;
            }

            timelineDragCard = null;
            timelineDragTransform = null;
        }

        /// <summary>
        ///     停止正在运行的时间线卡片偏移动画并清空句柄.
        /// </summary>
        private void StopTimelineOffsetTimer()
        {
            timelineOffsetAnimation?.Stop();
            timelineOffsetAnimation = null;
        }

        /// <summary>
        ///     沿视觉树向上查找自身或最近的指定类型祖先控件.
        /// </summary>
        /// <param name="visual">
        ///     起始视觉元素.
        /// </param>
        /// <returns>
        ///     找到的祖先控件, 不存在时返回 null.
        /// </returns>
        private static T? FindSelfOrAncestor<T>(Visual visual) where T : Visual
        {
            Visual? current = visual;
            while (current != null)
            {
                if (current is T match)
                {
                    return match;
                }

                current = current.GetVisualParent();
            }

            return null;
        }

        /// <summary>
        ///     沿视觉树向上查找带有 segmentCard 样式的卡片外框.
        /// </summary>
        /// <param name="visual">
        ///     起始视觉元素.
        /// </param>
        /// <returns>
        ///     找到的卡片外框, 不存在时返回 null.
        /// </returns>
        private static Border? FindCard(Visual visual)
        {
            Visual? current = visual;
            while (current != null)
            {
                if (current is Border border && border.Classes.Contains("segmentCard"))
                {
                    return border;
                }

                current = current.GetVisualParent();
            }

            return null;
        }
    }
}
