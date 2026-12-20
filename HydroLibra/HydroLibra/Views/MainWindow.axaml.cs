using System;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using HydroLibra.Controls;
using HydroLibra.ViewModels;

namespace HydroLibra.Views
{
    /// <summary>
    ///     主窗口: 左侧主面板、可拖拽分隔条与右侧停靠宿主, 维护停靠与折叠布局下的宽度不变量.
    /// </summary>
    public partial class MainWindow : Window
    {
        /// <summary>
        ///     分隔条宽度与左右面板的最小宽度 (DIP).
        /// </summary>
        private const double SplitterWidth = 4;
        private const double MinimumLeftWidth = 340;
        private const double MinimumRightWidth = 440;

        /// <summary>
        ///     当前附加的主窗口视图模型.
        /// </summary>
        private MainWindowViewModel? viewModel;

        /// <summary>
        ///     布局应用与分隔条拖拽状态: 用于阻断布局回写引起的重入.
        /// </summary>
        private bool isApplyingLayout;
        private bool isDraggingSplitter;

        /// <summary>
        ///     窗口是否已完成首次打开, 以及上一次布局是否处于停靠状态.
        /// </summary>
        private bool isOpened;
        private bool wasDocked;

        /// <summary>
        ///     经校准的窗口非客户区边框厚度 (DIP), 用于换算内容区与屏幕坐标.
        /// </summary>
        private double frameWidth;
        private double frameHeight;

        /// <summary>
        ///     分隔条拖拽起始时的指针横坐标与左右面板宽度 (DIP).
        /// </summary>
        private double dragStartX;
        private double dragStartLeft;
        private double dragStartRight;

        /// <summary>
        ///     初始化主窗口.
        /// </summary>
        public MainWindow()
        {
            InitializeComponent();
            FocusDismiss.Attach(this);
            Opened += OnWindowOpened;
            DataContextChanged += OnWindowDataContextChanged;
            SizeChanged += OnWindowSizeChanged;
            Closing += OnWindowClosing;
            Closed += OnWindowClosed;
        }

        /// <inheritdoc />
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == WindowStateProperty)
            {
                OnWindowStateChanged();
            }
        }

        /// <inheritdoc />
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || viewModel == null)
            {
                return;
            }

            // 文本框获得焦点或方案正在重命名时视为编辑中, 避免快捷键误触发.
            bool isEditing = FocusManager?.GetFocusedElement() is TextBox || viewModel.ActiveSolution?.IsEditingName == true;
            if (e.Key == Key.Escape)
            {
                if (isEditing)
                {
                    viewModel.ActiveSolution?.CancelRename();
                    e.Handled = true;
                }

                return;
            }

            if (isEditing)
            {
                return;
            }

            if (e.Key == Key.F2)
            {
                ExecuteCommand(viewModel.RenameSolutionCommand);
                e.Handled = true;
                return;
            }

            if ((e.KeyModifiers & KeyModifiers.Control) == 0)
            {
                return;
            }

            // 处理 Ctrl 组合快捷键: 新建、复制、撤销、重做与四个面板切换.
            switch (e.Key)
            {
                case Key.N:
                    ExecuteCommand(viewModel.NewSolutionCommand);
                    e.Handled = true;
                    break;
                case Key.D:
                    ExecuteCommand(viewModel.CopySolutionCommand);
                    e.Handled = true;
                    break;
                case Key.Z:
                    ExecuteCommand(viewModel.UndoCommand);
                    e.Handled = true;
                    break;
                case Key.Y:
                    ExecuteCommand(viewModel.RedoCommand);
                    e.Handled = true;
                    break;
                case Key.D1:
                case Key.NumPad1:
                    ExecuteCommand(viewModel.OpenOperationCommand);
                    e.Handled = true;
                    break;
                case Key.D2:
                case Key.NumPad2:
                    ExecuteCommand(viewModel.OpenConcentrationCommand);
                    e.Handled = true;
                    break;
                case Key.D3:
                case Key.NumPad3:
                    ExecuteCommand(viewModel.OpenChartCommand);
                    e.Handled = true;
                    break;
                case Key.D4:
                case Key.NumPad4:
                    ExecuteCommand(viewModel.OpenSettingsCommand);
                    e.Handled = true;
                    break;
            }
        }

        /// <summary>
        ///     窗口首次打开时校准边框尺寸, 约束初始位置与大小, 附加视图模型并应用布局.
        /// </summary>
        private void OnWindowOpened(object? sender, EventArgs e)
        {
            CalibrateFrameWidth();
            ClampInitialBoundsToWorkArea();
            HookViewModel(DataContext as MainWindowViewModel);
            // 未停靠时以实际客户区宽度作为左侧面板宽度, 保持折叠布局的初始宽度一致.
            if (viewModel != null && !viewModel.HasDockedPanel)
            {
                double width = ClientSize.Width;
                if (width >= MinimumLeftWidth && Math.Abs(width - viewModel.LeftPanelWidth) > 0.5)
                {
                    viewModel.LeftPanelWidth = width;
                }
            }

            isOpened = true;
            ApplyLayout();
        }

        /// <summary>
        ///     获取停靠面板在屏幕上的位置与尺寸, 用于弹出窗口保持位置与大小基本不变.
        /// </summary>
        /// <param name="origin">
        ///     屏幕像素坐标.
        /// </param>
        /// <param name="widthDip">
        ///     客户区宽度 (DIP).
        /// </param>
        /// <param name="heightDip">
        ///     客户区高度 (DIP).
        /// </param>
        /// <param name="scale">
        ///     屏幕缩放.
        /// </param>
        /// <returns>
        ///     是否获取成功.
        /// </returns>
        public bool TryGetDockedPanelScreenRect(out PixelPoint origin, out double widthDip, out double heightDip, out double scale)
        {
            origin = default;
            widthDip = 0;
            heightDip = 0;
            scale = 1;
            GetDisplayInfo(out Rect workingAreaPixels, out scale);
            // 宿主尚未布局或尺寸过小时, 按视图模型中的面板宽度与窗口位置估算屏幕矩形.
            if (!HostView.IsVisible || HostView.Bounds.Width < 80 || HostView.Bounds.Height < 80)
            {
                double left = viewModel?.LeftPanelWidth ?? 400;
                double right = viewModel?.RightPanelWidth ?? 780;
                double height = ClientSize.Height > 120 ? ClientSize.Height : Height;
                if (height < 120)
                {
                    return false;
                }

                double availableWidth = Math.Max(320, (workingAreaPixels.Right - Position.X) / scale - frameWidth - (left + 4) - 8);
                right = Math.Min(right, availableWidth);
                origin = new PixelPoint
                (
                    (int)Math.Round(Position.X + (frameWidth + left + 4) * scale),
                    (int)Math.Round(Position.Y + frameHeight * scale)
                );
                widthDip = Math.Max(320, right);
                heightDip = height;
                return true;
            }

            // 宿主已显示时, 以相对窗口的偏移加上边框厚度并按缩放换算为屏幕像素坐标.
            Point? local = HostView.TranslatePoint(new Point(0, 0), this);
            if (local == null)
            {
                return false;
            }

            PixelPoint windowPosition = Position;
            origin = new PixelPoint
            (
                (int)Math.Round(windowPosition.X + (frameWidth + local.Value.X) * scale),
                (int)Math.Round(windowPosition.Y + (frameHeight + local.Value.Y) * scale)
            );
            widthDip = HostView.Bounds.Width;
            heightDip = HostView.Bounds.Height;
            return true;
        }

        /// <summary>
        ///     按当前屏幕工作区限制窗口初始高度、宽度与位置, 避免窗口超出可见区域.
        /// </summary>
        private void ClampInitialBoundsToWorkArea()
        {
            GetDisplayInfo(out Rect workingAreaPixels, out double scale);
            double workHeight = workingAreaPixels.Height / scale;
            double workWidth = workingAreaPixels.Width / scale;
            double maxHeight = Math.Max(620, workHeight - frameHeight - 8);
            if (Height > maxHeight)
            {
                Height = maxHeight;
            }

            double maxWidth = Math.Max(MinimumLeftWidth, workWidth - frameWidth - 8);
            if (Width > maxWidth)
            {
                Width = maxWidth;
            }

            ClampPositionToWorkArea(workingAreaPixels, scale);
        }

        /// <summary>
        ///     窗口数据上下文变化时重新附加视图模型并应用布局.
        /// </summary>
        private void OnWindowDataContextChanged(object? sender, EventArgs e)
        {
            HookViewModel(DataContext as MainWindowViewModel);
            ApplyLayout();
        }

        /// <summary>
        ///     窗口关闭前通知视图模型处理关闭流程.
        /// </summary>
        private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
        {
            viewModel?.HandleMainWindowClosing();
        }

        /// <summary>
        ///     窗口关闭后解除事件订阅, 清空引用并释放视图模型.
        /// </summary>
        private void OnWindowClosed(object? sender, EventArgs e)
        {
            MainWindowViewModel? current = viewModel;
            if (current != null)
            {
                current.LayoutChanged -= OnViewModelLayoutChanged;
            }

            viewModel = null;
            current?.Dispose();
        }

        /// <summary>
        ///     切换主窗口视图模型绑定, 维护布局变化事件订阅并向视图模型注册窗口实例.
        /// </summary>
        /// <param name="next">
        ///     待附加的主窗口视图模型, 为 null 时解除旧订阅.
        /// </param>
        private void HookViewModel(MainWindowViewModel? next)
        {
            if (ReferenceEquals(viewModel, next))
            {
                return;
            }

            if (viewModel != null)
            {
                viewModel.LayoutChanged -= OnViewModelLayoutChanged;
            }

            viewModel = next;
            if (viewModel != null)
            {
                viewModel.LayoutChanged += OnViewModelLayoutChanged;
                viewModel.AttachWindow(this);
            }
        }

        /// <summary>
        ///     视图模型布局属性变化时重新应用布局.
        /// </summary>
        private void OnViewModelLayoutChanged()
        {
            ApplyLayout();
        }

        /// <summary>
        ///     窗口状态变化后延迟到布局阶段重新应用布局, 避免在状态切换过程中改写尺寸.
        /// </summary>
        private void OnWindowStateChanged()
        {
            if (viewModel == null || isApplyingLayout)
            {
                return;
            }

            Dispatcher.UIThread.Post(ApplyLayout, DispatcherPriority.Loaded);
        }

        /// <summary>
        ///     校准窗口非客户区边框厚度: 优先通过 Win32 窗口矩形与客户区尺寸求差, 失败时回退到布局边界估算.
        /// </summary>
        private void CalibrateFrameWidth()
        {
            // 通过 Win32 GetWindowRect 获取真实外框像素尺寸, 与客户区求差后按屏幕缩放换算为 DIP.
            IntPtr handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle != IntPtr.Zero && WindowInterop.GetWindowRect(handle, out WindowInterop.NativeRect rect))
            {
                GetDisplayInfo(out _, out double scale);
                double outerWidth = (rect.Right - rect.Left) / scale;
                double outerHeight = (rect.Bottom - rect.Top) / scale;
                double measuredWidth = outerWidth - ClientSize.Width;
                double measuredHeight = outerHeight - ClientSize.Height;
                if (measuredWidth >= 0 && measuredWidth < 80 && measuredHeight >= 0 && measuredHeight < 120)
                {
                    frameWidth = measuredWidth;
                    frameHeight = measuredHeight;
                    return;
                }
            }

            // 窗口句柄不可用或测量结果异常时, 回退到 Avalonia 布局边界估算边框厚度.
            double fallbackWidth = Bounds.Width - ClientSize.Width;
            if (fallbackWidth >= 0 && fallbackWidth < 64)
            {
                frameWidth = fallbackWidth;
            }

            double fallbackHeight = Bounds.Height - ClientSize.Height;
            if (fallbackHeight >= 0 && fallbackHeight < 96)
            {
                frameHeight = fallbackHeight;
            }
        }

        /// <summary>
        ///     按是否停靠统一应用布局: 维护左右列宽、窗口内容宽度、最小尺寸及停靠状态切换.
        /// </summary>
        private void ApplyLayout()
        {
            MainWindowViewModel? vm = viewModel;
            if (vm == null || isApplyingLayout || isDraggingSplitter || !IsLoaded)
            {
                return;
            }

            isApplyingLayout = true;
            try
            {
                // 停靠与折叠两种状态分别处理首次切换与持续同步, 避免重复改写窗口尺寸.
                bool hasDocked = vm.HasDockedPanel;
                bool isNormal = WindowState == WindowState.Normal;
                if (hasDocked)
                {
                    if (!wasDocked)
                    {
                        // 首次进入停靠状态: 普通窗口下先适配工作区再展开右侧宿主.
                        if (isNormal)
                        {
                            FitDockedWindowToWorkArea(vm);
                            ApplyDockedColumns(vm);
                            SetWindowContentWidth(vm.LeftPanelWidth + SplitterWidth + vm.RightPanelWidth);
                        }
                        else
                        {
                            ApplyDockedColumns(vm);
                        }
                    }
                    else
                    {
                        // 持续停靠: 同步列定义, 并在客户区宽度与目标宽度不一致时调整窗口宽度.
                        ApplyDockedColumns(vm);
                        if (isNormal)
                        {
                            double target = vm.LeftPanelWidth + SplitterWidth + vm.RightPanelWidth;
                            if (Math.Abs(ClientSize.Width - target) > 1.5)
                            {
                                SetWindowContentWidth(target);
                            }
                        }
                    }

                    MinWidth = MinimumLeftWidth + SplitterWidth + MinimumRightWidth;
                }
                else
                {
                    // 从停靠退回折叠状态: 退出最大化, 隐藏右侧宿主并收缩为仅左侧面板宽度.
                    if (wasDocked)
                    {
                        if (WindowState == WindowState.Maximized)
                        {
                            WindowState = WindowState.Normal;
                        }

                        ApplyCollapsedColumns();
                        SetWindowContentWidth(vm.LeftPanelWidth);
                    }
                    else
                    {
                        // 持续折叠: 左侧占满窗口, 普通状态下保持客户区宽度与左侧面板宽度一致.
                        ApplyCollapsedColumns();
                        if (WindowState == WindowState.Normal && Math.Abs(ClientSize.Width - vm.LeftPanelWidth) > 1.5)
                        {
                            SetWindowContentWidth(vm.LeftPanelWidth);
                        }
                    }

                    MinWidth = MinimumLeftWidth;
                }

                // 统一放开窗口缩放能力并记录本次停靠状态, 供下次布局判断状态切换.
                CanResize = true;
                CanMinimize = true;
                CanMaximize = true;
                MinHeight = 620;
                wasDocked = hasDocked;
            }
            finally
            {
                isApplyingLayout = false;
            }
        }

        /// <summary>
        ///     应用停靠布局列定义: 左侧固定宽度、分隔条固定宽度、右侧宿主占满剩余空间.
        /// </summary>
        /// <param name="vm">
        ///     主窗口视图模型.
        /// </param>
        private void ApplyDockedColumns(MainWindowViewModel vm)
        {
            RootGrid.ColumnDefinitions[0].Width = new GridLength(vm.LeftPanelWidth, GridUnitType.Pixel);
            RootGrid.ColumnDefinitions[1].Width = new GridLength(SplitterWidth, GridUnitType.Pixel);
            RootGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
            Splitter.IsVisible = true;
            HostView.IsVisible = true;
        }

        /// <summary>
        ///     应用折叠布局列定义: 左侧占满整窗并隐藏分隔条与右侧宿主.
        /// </summary>
        private void ApplyCollapsedColumns()
        {
            RootGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            RootGrid.ColumnDefinitions[1].Width = new GridLength(0, GridUnitType.Pixel);
            RootGrid.ColumnDefinitions[2].Width = new GridLength(0, GridUnitType.Pixel);
            Splitter.IsVisible = false;
            HostView.IsVisible = false;
        }

        /// <summary>
        ///     在停靠展开前将窗口位置与左右面板宽度约束到当前工作区的可用范围内.
        /// </summary>
        /// <param name="vm">
        ///     主窗口视图模型.
        /// </param>
        private void FitDockedWindowToWorkArea(MainWindowViewModel vm)
        {
            GetDisplayInfo(out Rect workingAreaPixels, out double scale);
            double minimumContent = MinimumLeftWidth + SplitterWidth + MinimumRightWidth;
            // 若窗口右侧剩余宽度不足以容纳最小内容宽度, 将窗口向左平移.
            double availableFromLeft = (workingAreaPixels.Right - Position.X) / scale - frameWidth - 8;
            if (availableFromLeft < minimumContent)
            {
                int shiftedX = (int)Math.Round(workingAreaPixels.Right - (minimumContent + frameWidth + 8) * scale);
                Position = new PixelPoint(Math.Max((int)Math.Round(workingAreaPixels.Left), shiftedX), Position.Y);
                availableFromLeft = minimumContent;
            }

            double availableContent = Math.Min(workingAreaPixels.Width / scale - frameWidth - 8, availableFromLeft);
            double needed = vm.LeftPanelWidth + SplitterWidth + vm.RightPanelWidth;
            if (needed <= availableContent)
            {
                return;
            }

            // 按可用内容宽度压缩左右面板, 同时保证两者都不低于各自的最小宽度.
            double right = Math.Max(MinimumRightWidth, availableContent - SplitterWidth - vm.LeftPanelWidth);
            double left = vm.LeftPanelWidth;
            if (left + SplitterWidth + right > availableContent)
            {
                right = Math.Max(MinimumRightWidth, Math.Min(right, availableContent - SplitterWidth - MinimumLeftWidth));
                left = Math.Max(MinimumLeftWidth, availableContent - SplitterWidth - right);
            }

            if (Math.Abs(right - vm.RightPanelWidth) > 0.01)
            {
                vm.RightPanelWidth = right;
            }

            if (Math.Abs(left - vm.LeftPanelWidth) > 0.01)
            {
                vm.LeftPanelWidth = left;
            }
        }

        /// <summary>
        ///     按目标内容宽度设置窗口宽度, 同时受工作区宽度与窗口右侧剩余空间限制并校正窗口位置.
        /// </summary>
        /// <param name="contentWidth">
        ///     目标客户区宽度 (DIP).
        /// </param>
        private void SetWindowContentWidth(double contentWidth)
        {
            GetDisplayInfo(out Rect workingAreaPixels, out double scale);
            // 普通窗口状态下同时受窗口当前位置右侧剩余空间限制.
            double maxWindowWidth = workingAreaPixels.Width / scale - frameWidth - 8;
            if (WindowState == WindowState.Normal)
            {
                double availableFromLeft = (workingAreaPixels.Right - Position.X) / scale - frameWidth - 8;
                if (availableFromLeft >= MinimumLeftWidth)
                {
                    maxWindowWidth = Math.Min(maxWindowWidth, availableFromLeft);
                }
            }

            // 超出可用宽度时收缩到最大可用宽度, 但不小于左侧面板最小宽度.
            double targetWindowWidth = contentWidth;
            if (targetWindowWidth > maxWindowWidth)
            {
                targetWindowWidth = Math.Max(MinimumLeftWidth, maxWindowWidth);
            }

            Width = targetWindowWidth;
            ClampPositionToWorkArea(workingAreaPixels, scale);
        }

        /// <summary>
        ///     将普通窗口的左、上位置限制在工作区范围内, 使其整体保持在屏幕可见区域内.
        /// </summary>
        /// <param name="workingAreaPixels">
        ///     当前屏幕工作区 (像素).
        /// </param>
        /// <param name="scale">
        ///     屏幕缩放.
        /// </param>
        private void ClampPositionToWorkArea(Rect workingAreaPixels, double scale)
        {
            if (WindowState != WindowState.Normal)
            {
                return;
            }

            double windowWidthPixels = ((Width > 0 ? Width : Bounds.Width) + frameWidth) * scale;
            double windowHeightPixels = ((Height > 0 ? Height : Bounds.Height) + frameHeight) * scale;
            PixelPoint position = Position;
            int maxX = (int)Math.Round(workingAreaPixels.Right - windowWidthPixels);
            int minX = (int)Math.Round(workingAreaPixels.Left);
            int maxY = (int)Math.Round(workingAreaPixels.Bottom - windowHeightPixels);
            int minY = (int)Math.Round(workingAreaPixels.Top);
            int x = position.X;
            int y = position.Y;
            if (maxX >= minX)
            {
                x = Math.Clamp(x, minX, maxX);
            }

            if (maxY >= minY)
            {
                y = Math.Clamp(y, minY, maxY);
            }

            if (x != position.X || y != position.Y)
            {
                Position = new PixelPoint(x, y);
            }
        }

        /// <summary>
        ///     获取当前窗口所在屏幕的工作区像素矩形与缩放比例, 无屏幕信息时回退为 1920x1080 与缩放 1.
        /// </summary>
        /// <param name="workingAreaPixels">
        ///     屏幕工作区 (像素).
        /// </param>
        /// <param name="scale">
        ///     屏幕缩放.
        /// </param>
        private void GetDisplayInfo(out Rect workingAreaPixels, out double scale)
        {
            Screen? screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (screen == null)
            {
                workingAreaPixels = new Rect(0, 0, 1920, 1080);
                scale = 1;
                return;
            }

            PixelRect area = screen.WorkingArea;
            workingAreaPixels = new Rect(area.X, area.Y, area.Width, area.Height);
            scale = screen.Scaling > 0 ? screen.Scaling : 1;
        }

        /// <summary>
        ///     窗口尺寸变化时按当前布局反推面板宽度, 保持用户拖动窗口边界后的宽度一致.
        /// </summary>
        private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            MainWindowViewModel? vm = viewModel;
            if (vm == null || isApplyingLayout || isDraggingSplitter || !isOpened)
            {
                return;
            }

            if (!vm.HasDockedPanel)
            {
                // 未停靠时由窗口客户区宽度反向同步左侧面板宽度.
                if (WindowState == WindowState.Normal)
                {
                    double contentWidth = ClientSize.Width;
                    if (contentWidth >= MinimumLeftWidth && Math.Abs(contentWidth - vm.LeftPanelWidth) > 0.5)
                    {
                        isApplyingLayout = true;
                        try
                        {
                            vm.LeftPanelWidth = contentWidth;
                        }
                        finally
                        {
                            isApplyingLayout = false;
                        }
                    }
                }

                return;
            }

            if (WindowState != WindowState.Normal)
            {
                return;
            }

            // 停靠且为普通窗口时, 将客户区剩余宽度同步为右侧面板宽度.
            double right = ClientSize.Width - vm.LeftPanelWidth - SplitterWidth;
            if (right >= MinimumRightWidth && Math.Abs(right - vm.RightPanelWidth) > 0.5)
            {
                isApplyingLayout = true;
                try
                {
                    vm.RightPanelWidth = right;
                }
                finally
                {
                    isApplyingLayout = false;
                }
            }
        }

        /// <summary>
        ///     分隔条按下事件: 记录拖拽起点与左右面板宽度, 捕获指针并高亮分隔线.
        /// </summary>
        private void OnSplitterPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            MainWindowViewModel? vm = viewModel;
            if (vm == null || !vm.HasDockedPanel)
            {
                return;
            }

            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            // 记录起始指针位置与左右面板宽度, 拖拽期间保持两侧总宽度不变.
            isDraggingSplitter = true;
            dragStartX = e.GetPosition(this).X;
            dragStartLeft = vm.LeftPanelWidth;
            dragStartRight = vm.RightPanelWidth;
            e.Pointer.Capture(Splitter);
            SplitterLine.Background = UiThemeResources.FindBrush(this, "AccentLineBrush", Colors.DeepSkyBlue);
            e.Handled = true;
        }

        /// <summary>
        ///     分隔条拖动事件: 按指针横向位移重新分配左右面板宽度并同步列定义.
        /// </summary>
        private void OnSplitterPointerMoved(object? sender, PointerEventArgs e)
        {
            MainWindowViewModel? vm = viewModel;
            if (!isDraggingSplitter || vm == null)
            {
                return;
            }

            // 仅调整左右面板宽度变量与列定义, 临时屏蔽布局回调避免窗口尺寸循环改写.
            double delta = e.GetPosition(this).X - dragStartX;
            double total = dragStartLeft + dragStartRight;
            double maxLeft = Math.Max(MinimumLeftWidth, total - MinimumRightWidth);
            double newLeft = Math.Clamp(dragStartLeft + delta, MinimumLeftWidth, maxLeft);
            double newRight = total - newLeft;

            isApplyingLayout = true;
            try
            {
                vm.LeftPanelWidth = newLeft;
                vm.RightPanelWidth = newRight;
                RootGrid.ColumnDefinitions[0].Width = new GridLength(newLeft, GridUnitType.Pixel);
                RootGrid.ColumnDefinitions[1].Width = new GridLength(SplitterWidth, GridUnitType.Pixel);
                RootGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
            }
            finally
            {
                isApplyingLayout = false;
            }

            e.Handled = true;
        }

        /// <summary>
        ///     分隔条松开事件: 结束拖拽, 释放指针捕获并恢复分隔线默认颜色.
        /// </summary>
        private void OnSplitterPointerReleased(object? sender, PointerReleasedEventArgs e)
        {
            if (!isDraggingSplitter)
            {
                return;
            }

            isDraggingSplitter = false;
            e.Pointer.Capture(null);
            SplitterLine.Background = UiThemeResources.FindBrush(this, "LineBrush", Colors.LightGray);
            e.Handled = true;
        }

        /// <summary>
        ///     分隔条指针捕获丢失事件: 结束拖拽并恢复分隔线默认颜色.
        /// </summary>
        private void OnSplitterPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            if (!isDraggingSplitter)
            {
                return;
            }

            isDraggingSplitter = false;
            SplitterLine.Background = UiThemeResources.FindBrush(this, "LineBrush", Colors.LightGray);
        }

        /// <summary>
        ///     指针移入分隔条且未拖拽时高亮分隔线.
        /// </summary>
        private void OnSplitterPointerEntered(object? sender, PointerEventArgs e)
        {
            if (!isDraggingSplitter)
            {
                SplitterLine.Background = UiThemeResources.FindBrush(this, "AccentLineBrush", Colors.DeepSkyBlue);
            }
        }

        /// <summary>
        ///     指针移出分隔条且未拖拽时恢复分隔线默认颜色.
        /// </summary>
        private void OnSplitterPointerExited(object? sender, PointerEventArgs e)
        {
            if (!isDraggingSplitter)
            {
                SplitterLine.Background = UiThemeResources.FindBrush(this, "LineBrush", Colors.LightGray);
            }
        }

        /// <summary>
        ///     在命令可执行时执行该命令.
        /// </summary>
        /// <param name="command">
        ///     待执行的命令.
        /// </param>
        private static void ExecuteCommand(ICommand command)
        {
            if (command.CanExecute(null))
            {
                command.Execute(null);
            }
        }
    }
}
