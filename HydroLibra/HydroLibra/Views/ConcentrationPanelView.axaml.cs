using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using HydroLibra.Controls;
using HydroLibra.Models;
using HydroLibra.Services;
using HydroLibra.ViewModels;

namespace HydroLibra.Views
{
    /// <summary>
    ///     浓度面板视图: 自适应岛高、比例列宽填满岛宽、列分隔线、拖动调宽、双击自适应、带拖拽动画的列换位、排序与右键菜单.
    /// </summary>
    public partial class ConcentrationPanelView : UserControl
    {
        /// <summary>
        ///     表格行高、表头高度与单元格水平留白的固定尺寸 (DIP).
        /// </summary>
        private const double RowHeight = 36;
        private const double HeaderHeight = 32;
        private const double RowCellPadding = 22;

        /// <summary>
        ///     预先构造的鼠标光标, 供列标题点击与拖拽时切换.
        /// </summary>
        private static readonly Cursor HandCursor = new Cursor(StandardCursorType.Hand);
        private static readonly Cursor SizeAllCursor = new Cursor(StandardCursorType.SizeAll);
        private static readonly Cursor SizeWestEastCursor = new Cursor(StandardCursorType.SizeWestEast);

        /// <summary>
        ///     当前附加的浓度面板视图模型, 提供列定义、行数据与宽度计算.
        /// </summary>
        private ConcentrationPanelViewModel? attachedViewModel;

        /// <summary>
        ///     当前可见列的顺序列表, 与表头及数据行单元格一一对应.
        /// </summary>
        private List<ConcentrationColumnKind> currentColumns = new List<ConcentrationColumnKind>();

        /// <summary>
        ///     各可见列的像素宽度, 下标与 currentColumns 保持对应.
        /// </summary>
        private double[] currentWidths = Array.Empty<double>();

        /// <summary>
        ///     最近一次同步时表格可用的视口宽度 (DIP).
        /// </summary>
        private double availableWidth;

        /// <summary>
        ///     所有可见列宽度之和, 即表格容器与表头的总宽度.
        /// </summary>
        private double tableWidth;

        /// <summary>
        ///     表头网格, 承载列标题单元格并按当前列宽布局.
        /// </summary>
        private Grid? headerGrid;

        /// <summary>
        ///     表头外框容器, 附带列显示控制右键菜单.
        /// </summary>
        private Border? headerBorder;

        /// <summary>
        ///     覆盖在表头上的画布, 承载列边界拖拽手柄与高亮线.
        /// </summary>
        private Canvas? headerOverlay;

        /// <summary>
        ///     所有数据行对应的网格, 调宽时用于原地刷新列定义.
        /// </summary>
        private readonly List<Grid> dataGrids = new List<Grid>();

        /// <summary>
        ///     表头单元格集合, 顺序与可见列一致.
        /// </summary>
        private readonly List<Control> headerCells = new List<Control>();

        /// <summary>
        ///     每行数据单元格集合, 外层按行、内层按列索引.
        /// </summary>
        private readonly List<List<Control>> rowCells = new List<List<Control>>();

        /// <summary>
        ///     列边界拖拽手柄与其对应高亮线的配对集合.
        /// </summary>
        private readonly List<(Border Handle, Border Highlight)> handleItems = new List<(Border, Border)>();

        /// <summary>
        ///     主题画刷缓存, 在附加到视觉树时由 LoadBrushes 从资源加载.
        /// </summary>
        private IBrush surfaceBrush = Brushes.White;
        private IBrush lineBrush = Brushes.LightGray;
        private IBrush line2Brush = Brushes.Gray;
        private IBrush surface2Brush = Brushes.AliceBlue;
        private IBrush inkMutedBrush = Brushes.DimGray;
        private IBrush inkFaintBrush = Brushes.Gray;
        private IBrush accentBrush = Brushes.DeepSkyBlue;
        private IBrush accentSoftBrush = Brushes.LightSkyBlue;
        private IBrush accentInkBrush = Brushes.SteelBlue;
        private IBrush accentLineBrush = Brushes.DeepSkyBlue;
        private IBrush c300Brush = Brushes.LightSkyBlue;
        private IBrush c400Brush = Brushes.DeepSkyBlue;
        private IBrush onAccentBrush = Brushes.Black;
        /// <summary>
        ///     延迟创建的列显示控制右键菜单.
        /// </summary>
        private ContextMenu? columnMenu;

        /// <summary>
        ///     每列当前的水平偏移量, 用于列换位时其他列的让位动画.
        /// </summary>
        private double[] columnOffsets = Array.Empty<double>();

        /// <summary>
        ///     正在运行的列偏移缓动动画句柄.
        /// </summary>
        private AnimationHandle? columnOffsetAnimation;

        /// <summary>
        ///     列头拖拽换位的交互状态: 是否拖拽中、起始列索引与目标列索引.
        /// </summary>
        private bool columnDragging;
        private int columnDragFrom = -1;
        private int columnDragTarget;

        /// <summary>
        ///     被拖拽的列头单元格及其对应的跟手浮层列.
        /// </summary>
        private Control? columnDragCell;
        private Border? columnGhost;

        /// <summary>
        ///     拖拽起始点相对列左边缘的偏移、被拖列宽度与浮层当前的左位置.
        /// </summary>
        private double columnDragPressOffset;
        private double columnDragWidth;
        private double columnGhostLeft;

        /// <summary>
        ///     是否已向 UI 线程投递过表宽同步请求, 用于合并重复刷新.
        /// </summary>
        private bool tableSyncPosted;

        /// <summary>
        ///     构造浓度面板视图.
        /// </summary>
        public ConcentrationPanelView()
        {
            InitializeComponent();
            DataContextChanged += (_, _) => Attach(DataContext as ConcentrationPanelViewModel);
            AttachedToVisualTree += (_, _) =>
            {
                LoadBrushes();
                Attach(DataContext as ConcentrationPanelViewModel);
                ViewAnimations.PlayEntrance(RootContent, 0, 1, 8, 180);
                Dispatcher.UIThread.Post(() =>
                {
                    UpdateTableMaxHeight();
                    RequestTableWidthSyncIfNeeded();
                }, DispatcherPriority.Loaded);
            };
            DetachedFromVisualTree += (_, _) =>
            {
                CancelColumnDrag();
                StopOffsetTimer();
                Detach();
            };
            TableScroll.SizeChanged += OnTableScrollSizeChanged;
            TableScroll.LayoutUpdated += (_, _) => RequestTableWidthSyncIfNeeded();
            TableScroll.ScrollChanged += (_, _) => RequestTableWidthSyncIfNeeded();
            RootContent.SizeChanged += (_, _) => UpdateTableMaxHeight();
            HeaderView.SizeChanged += (_, _) => UpdateTableMaxHeight();
            InfoIsland.SizeChanged += (_, _) => UpdateTableMaxHeight();
            TableHeaderRow.SizeChanged += (_, _) => UpdateTableMaxHeight();
        }

        /// <summary>
        ///     从当前主题资源加载界面画刷, 资源缺失时使用默认颜色回退.
        /// </summary>
        private void LoadBrushes()
        {
            surfaceBrush = UiThemeResources.FindBrush(this, "SurfaceBrush", Color.Parse("#F4FBFF"));
            lineBrush = UiThemeResources.FindBrush(this, "LineBrush", Color.Parse("#7DB5D6"));
            line2Brush = UiThemeResources.FindBrush(this, "Line2Brush", Color.Parse("#5A9BC2"));
            surface2Brush = UiThemeResources.FindBrush(this, "Surface2Brush", Color.Parse("#A9D8F2"));
            inkMutedBrush = UiThemeResources.FindBrush(this, "InkMutedBrush", Color.Parse("#244B63"));
            inkFaintBrush = UiThemeResources.FindBrush(this, "InkFaintBrush", Color.Parse("#3C6882"));
            accentBrush = UiThemeResources.FindBrush(this, "AccentBrush", Color.Parse("#66CCFF"));
            accentSoftBrush = UiThemeResources.FindBrush(this, "AccentSoftBrush", Color.Parse("#8FD7FF"));
            accentInkBrush = UiThemeResources.FindBrush(this, "AccentInkBrush", Color.Parse("#00476B"));
            accentLineBrush = UiThemeResources.FindBrush(this, "AccentLineBrush", Color.Parse("#0076B0"));
            c300Brush = UiThemeResources.FindBrush(this, "C300Brush", Color.Parse("#66CCFF"));
            c400Brush = UiThemeResources.FindBrush(this, "C400Brush", Color.Parse("#2FB8FA"));
            onAccentBrush = UiThemeResources.FindBrush(this, "OnAccentBrush", Color.Parse("#031420"));
        }

        /// <summary>
        ///     将视图模型绑定到当前视图并订阅表格变更事件, 绑定后立即重建表格.
        /// </summary>
        /// <param name="viewModel">
        ///     待附加的浓度面板视图模型, 为 null 时仅解除旧绑定.
        /// </param>
        private void Attach(ConcentrationPanelViewModel? viewModel)
        {
            if (ReferenceEquals(attachedViewModel, viewModel))
            {
                RebuildTable();
                return;
            }

            Detach();
            attachedViewModel = viewModel;
            if (attachedViewModel != null)
            {
                attachedViewModel.TableChanged += RebuildTable;
                RebuildTable();
            }
        }

        /// <summary>
        ///     解除当前视图模型的事件订阅并清空引用.
        /// </summary>
        private void Detach()
        {
            if (attachedViewModel != null)
            {
                attachedViewModel.TableChanged -= RebuildTable;
                attachedViewModel = null;
            }
        }

        /// <summary>
        ///     表格滚动区域尺寸变化时请求同步表宽.
        /// </summary>
        private void OnTableScrollSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            RequestTableWidthSyncIfNeeded();
        }

        /// <summary>
        ///     在需要时合并并向 UI 线程投递一次表宽同步请求, 优先原地更新, 失败时重建表格.
        /// </summary>
        private void RequestTableWidthSyncIfNeeded()
        {
            if (tableSyncPosted || !NeedsTableWidthSync())
            {
                return;
            }

            // 合并同一轮布局中的多次同步请求, 延迟到布局阶段统一处理.
            tableSyncPosted = true;
            Dispatcher.UIThread.Post(() =>
            {
                tableSyncPosted = false;
                if (!NeedsTableWidthSync())
                {
                    return;
                }

                double width = GetAvailableTableWidth();
                if (!TryUpdateTableWidthInPlace(width))
                {
                    RebuildTable();
                }
            }, DispatcherPriority.Loaded);
        }

        /// <summary>
        ///     尝试在不重建表格的前提下按新可用宽度重新计算列宽并刷新布局.
        /// </summary>
        /// <param name="available">
        ///     新的表格可用宽度 (DIP).
        /// </param>
        /// <returns>
        ///     是否成功完成原地更新.
        /// </returns>
        private bool TryUpdateTableWidthInPlace(double available)
        {
            if (attachedViewModel == null || columnDragging || columnOffsetAnimation != null || available <= 20)
            {
                return false;
            }

            List<ConcentrationColumnKind> visible = attachedViewModel.VisibleColumns;
            if (visible.Count == 0 || visible.Count != currentColumns.Count || currentWidths.Length != currentColumns.Count)
            {
                return false;
            }

            // 仅当可见列顺序与数量完全一致时才允许原地刷新列宽.
            for (int index = 0; index < visible.Count; index++)
            {
                if (visible[index] != currentColumns[index])
                {
                    return false;
                }
            }

            currentWidths = attachedViewModel.ComputeColumnWidths(available);
            if (currentWidths.Length != currentColumns.Count)
            {
                return false;
            }

            availableWidth = available;
            ApplyLiveWidths();
            ApplyColumnOffsets();
            return true;
        }

        /// <summary>
        ///     判断当前表格列布局是否与可用宽度不一致, 需要同步表宽.
        /// </summary>
        /// <returns>
        ///     是否需要同步表宽.
        /// </returns>
        private bool NeedsTableWidthSync()
        {
            if (attachedViewModel == null)
            {
                return false;
            }

            double width = GetAvailableTableWidth();
            return width > 20 && (currentColumns.Count == 0 || Math.Abs(width - availableWidth) > 0.5);
        }

        /// <summary>
        ///     按视口、滚动区、岛容器与根容器的顺序逐级回退获取表格可用宽度.
        /// </summary>
        /// <returns>
        ///     表格可用宽度 (DIP), 无法确定时返回 0.
        /// </returns>
        private double GetAvailableTableWidth()
        {
            double viewport = TableScroll.Viewport.Width;
            if (viewport > 20)
            {
                return viewport;
            }

            double bounds = TableScroll.Bounds.Width;
            if (bounds > 20)
            {
                return bounds;
            }

            double island = TableIsland.Bounds.Width;
            if (island > 26)
            {
                return island - 26;
            }

            double root = RootContent.Bounds.Width;
            return root > 58 ? root - 58 : 0;
        }

        /// <summary>
        ///     根据根容器剩余高度计算滚动表格的最大高度, 使表格在内部滚动而不撑开面板.
        /// </summary>
        private void UpdateTableMaxHeight()
        {
            if (RootContent == null || HeaderView == null || TableScroll == null)
            {
                return;
            }

            double total = RootContent.Bounds.Height;
            if (!(total > 0))
            {
                return;
            }

            // 扣除表头、信息岛与边距后的剩余高度分配给滚动区域.
            double area = total - HeaderView.Bounds.Height - InfoIsland.Bounds.Height - 12 - 16;
            double fixedHeight = TableHeaderRow.Bounds.Height + 8 + 24 + 2;
            double maxScroll = Math.Max(72, area - fixedHeight);
            if (double.IsFinite(maxScroll) && Math.Abs(TableScroll.MaxHeight - maxScroll) > 0.5)
            {
                TableScroll.MaxHeight = maxScroll;
            }
        }

        /// <summary>
        ///     按视图模型的可见列与行数据完整重建表头与全部数据行.
        /// </summary>
        private void RebuildTable()
        {
            if (TableContainer == null || attachedViewModel == null)
            {
                return;
            }

            // 清理拖拽浮层与偏移动画, 准备按最新列定义重新构建.
            CleanupDragVisuals();
            StopOffsetTimer();
            double available = GetAvailableTableWidth();
            if (available <= 20)
            {
                return;
            }

            availableWidth = available;
            currentColumns = attachedViewModel.VisibleColumns;
            currentWidths = attachedViewModel.ComputeColumnWidths(availableWidth);
            tableWidth = SumWidths(currentColumns.Count);
            TableContainer.Children.Clear();
            TableContainer.Width = tableWidth;
            TableSurface.Width = tableWidth;
            ColumnDragCanvas.Children.Clear();
            ColumnDragCanvas.Width = tableWidth;
            dataGrids.Clear();
            headerCells.Clear();
            rowCells.Clear();
            handleItems.Clear();
            headerGrid = null;
            headerBorder = null;
            headerOverlay = null;
            columnOffsets = new double[currentColumns.Count];
            if (currentColumns.Count == 0)
            {
                FeedLayoutHeight();
                return;
            }

            BuildHeader();
            if (attachedViewModel.Rows.Count == 0)
            {
                Border empty = new Border
                {
                    Width = tableWidth,
                    Height = 96,
                    Child = new TextBlock
                    {
                        Text = "暂无粒子",
                        FontSize = 12,
                        Foreground = inkFaintBrush,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                TableContainer.Children.Add(empty);
                FeedLayoutHeight();
                return;
            }

            foreach (ConcentrationRowViewModel row in attachedViewModel.Rows)
            {
                // 分组标题行独立于列网格, 横向铺满整个表格宽度.
                if (row.IsGroupHeader)
                {
                    Border groupHeader = new Border
                    {
                        Width = tableWidth,
                        Background = surface2Brush,
                        BorderBrush = lineBrush,
                        BorderThickness = new Thickness(0, 1, 0, 0),
                        Padding = new Thickness(12, 5, 12, 5),
                        Child = new TextBlock
                        {
                            Text = row.GroupTitle,
                            FontSize = 12,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = inkMutedBrush
                        }
                    };
                    TableContainer.Children.Add(groupHeader);
                    continue;
                }

                BuildRow(row);
            }

            ApplyColumnOffsets();
            FeedLayoutHeight();
        }

        /// <summary>
        ///     在布局阶段投递一次表格最大高度刷新.
        /// </summary>
        private void FeedLayoutHeight()
        {
            Dispatcher.UIThread.Post(UpdateTableMaxHeight, DispatcherPriority.Loaded);
        }

        /// <summary>
        ///     汇总前若干列的像素宽度.
        /// </summary>
        /// <param name="count">
        ///     参与求和的列数量, 超出范围时自动截断.
        /// </param>
        /// <returns>
        ///     宽度总和 (DIP).
        /// </returns>
        private double SumWidths(int count)
        {
            double total = 0;
            for (int index = 0; index < count && index < currentWidths.Length; index++)
            {
                total += currentWidths[index];
            }

            return total;
        }

        /// <summary>
        ///     计算指定列索引之前的累计像素宽度, 即该列左边缘的位置.
        /// </summary>
        /// <param name="count">
        ///     参与累计的列数量.
        /// </param>
        /// <returns>
        ///     前缀宽度 (DIP).
        /// </returns>
        private double PrefixWidth(int count)
        {
            double total = 0;
            for (int index = 0; index < count && index < currentWidths.Length; index++)
            {
                total += currentWidths[index];
            }

            return total;
        }

        /// <summary>
        ///     构建表头网格、列标题单元格以及列边界拖拽手柄及其交互事件.
        /// </summary>
        private void BuildHeader()
        {
            Grid outer = new Grid
            {
                Width = tableWidth,
                Height = HeaderHeight
            };
            headerGrid = new Grid
            {
                Width = tableWidth,
                Height = HeaderHeight
            };
            for (int index = 0; index < currentColumns.Count; index++)
            {
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(currentWidths[index], GridUnitType.Pixel)));
            }

            for (int index = 0; index < currentColumns.Count; index++)
            {
                Control cell = BuildHeaderCell(currentColumns[index], index);
                Grid.SetColumn(cell, index);
                headerGrid.Children.Add(cell);
                headerCells.Add(cell);
            }

            headerOverlay = new Canvas
            {
                Width = tableWidth,
                Height = HeaderHeight
            };
            for (int boundary = 0; boundary < currentColumns.Count - 1; boundary++)
            {
                Border highlight = new Border
                {
                    Width = 2,
                    Height = HeaderHeight,
                    Background = accentLineBrush,
                    IsHitTestVisible = false,
                    IsVisible = false
                };
                Border handle = new Border
                {
                    Width = 9,
                    Height = HeaderHeight,
                    Background = Brushes.Transparent,
                    Cursor = SizeWestEastCursor
                };
                headerOverlay.Children.Add(highlight);
                headerOverlay.Children.Add(handle);
                handleItems.Add((handle, highlight));
                int boundaryIndex = boundary;
                ConcentrationColumnKind leftKind = currentColumns[boundary];
                ConcentrationColumnKind rightKind = currentColumns[boundary + 1];
                double startX = 0;
                double startLeft = 0;
                double startRight = 0;
                double pairTotal = 0;
                bool resizing = false;
                handle.PointerEntered += (_, _) => highlight.IsVisible = true;
                handle.PointerExited += (_, _) =>
                {
                    if (!resizing)
                    {
                        highlight.IsVisible = false;
                    }
                };
                handle.PointerPressed += (_, e) =>
                {
                    if (!e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed)
                    {
                        return;
                    }

                    if (e.ClickCount == 2)
                    {
                        AutoFitColumn(leftKind);
                        e.Handled = true;
                        return;
                    }

                    // 记录起始指针位置与相邻两列宽度, 拖拽期间保持两列总宽不变.
                    resizing = true;
                    startX = e.GetPosition(headerGrid!).X;
                    startLeft = currentWidths[boundaryIndex];
                    startRight = currentWidths[boundaryIndex + 1];
                    pairTotal = startLeft + startRight;
                    e.Pointer.Capture(handle);
                    highlight.IsVisible = true;
                    e.Handled = true;
                };
                handle.PointerMoved += (_, e) =>
                {
                    if (!resizing || headerGrid == null)
                    {
                        return;
                    }

                    // 按指针位移调整左右列宽, 并限制两列都不低于各自的最小宽度.
                    double delta = e.GetPosition(headerGrid).X - startX;
                    double minimumLeft = ConcentrationTableLayout.GetMinimumWidth(leftKind);
                    double minimumRight = ConcentrationTableLayout.GetMinimumWidth(rightKind);
                    double maxLeft = Math.Max(minimumLeft, pairTotal - minimumRight);
                    double newLeft = Math.Clamp(startLeft + delta, minimumLeft, maxLeft);
                    double newRight = pairTotal - newLeft;
                    currentWidths[boundaryIndex] = newLeft;
                    currentWidths[boundaryIndex + 1] = newRight;
                    ApplyLiveWidths();
                    e.Handled = true;
                };
                handle.PointerReleased += (_, e) =>
                {
                    if (!resizing)
                    {
                        return;
                    }

                    resizing = false;
                    highlight.IsVisible = false;
                    e.Pointer.Capture(null);
                    attachedViewModel?.SetBoundaryWidths(leftKind, rightKind, currentWidths[boundaryIndex], currentWidths[boundaryIndex + 1], availableWidth);
                    e.Handled = true;
                };
                handle.PointerCaptureLost += (_, _) =>
                {
                    if (resizing)
                    {
                        resizing = false;
                        highlight.IsVisible = false;
                    }
                };
            }

            outer.Children.Add(headerGrid);
            outer.Children.Add(headerOverlay);
            headerBorder = new Border
            {
                Width = tableWidth,
                Child = outer,
                ContextMenu = EnsureColumnMenu()
            };
            headerBorder.Classes.Add("tableHeader");
            UpdateHandlePositions();
            TableContainer.Children.Add(headerBorder);
        }

        /// <summary>
        ///     按当前列宽计算各列边界的横坐标并同步手柄与高亮线位置.
        /// </summary>
        private void UpdateHandlePositions()
        {
            double boundaryX = 0;
            for (int index = 0; index < currentWidths.Length; index++)
            {
                boundaryX += currentWidths[index];
                if (index < handleItems.Count)
                {
                    Canvas.SetLeft(handleItems[index].Highlight, boundaryX - 1);
                    Canvas.SetLeft(handleItems[index].Handle, boundaryX - 4.5);
                }
            }
        }

        /// <summary>
        ///     将 currentWidths 原地应用到表头、数据行网格及拖拽画布, 避免拖动列宽时重建视觉树.
        /// </summary>
        private void ApplyLiveWidths()
        {
            tableWidth = SumWidths(currentWidths.Length);
            TableContainer.Width = tableWidth;
            TableSurface.Width = tableWidth;
            ColumnDragCanvas.Width = tableWidth;
            if (headerBorder != null)
            {
                headerBorder.Width = tableWidth;
                if (headerBorder.Child is Control headerChild)
                {
                    headerChild.Width = tableWidth;
                }
            }

            if (headerGrid != null)
            {
                headerGrid.Width = tableWidth;
                for (int index = 0; index < headerGrid.ColumnDefinitions.Count && index < currentWidths.Length; index++)
                {
                    headerGrid.ColumnDefinitions[index].Width = new GridLength(currentWidths[index], GridUnitType.Pixel);
                }
            }

            if (headerOverlay != null)
            {
                headerOverlay.Width = tableWidth;
            }

            foreach (Grid grid in dataGrids)
            {
                grid.Width = tableWidth;
                for (int index = 0; index < grid.ColumnDefinitions.Count && index < currentWidths.Length; index++)
                {
                    grid.ColumnDefinitions[index].Width = new GridLength(currentWidths[index], GridUnitType.Pixel);
                }
            }

            for (int index = 0; index < TableContainer.Children.Count; index++)
            {
                if (TableContainer.Children[index] is Border border)
                {
                    border.Width = tableWidth;
                }
            }

            UpdateHandlePositions();
        }

        /// <summary>
        ///     构建列标题内容, 包含列名、单位与排序方向指示符.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <param name="sorted">
        ///     该列是否为当前排序列.
        /// </param>
        /// <returns>
        ///     表头单元格的内容面板.
        /// </returns>
        private StackPanel BuildHeaderContent(ConcentrationColumnKind kind, bool sorted)
        {
            StackPanel content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 3,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(9, 0, 5, 0)
            };
            TextBlock name = new TextBlock
            {
                Text = ConcentrationTableLayout.GetHeaderName(kind),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            name.Classes.Add("headerName");
            if (sorted)
            {
                name.Classes.Add("sorted");
            }

            content.Children.Add(name);
            string unit = ConcentrationTableLayout.GetHeaderUnit(kind);
            if (unit.Length > 0)
            {
                TextBlock unitBlock = new TextBlock
                {
                    FontSize = 11,
                    Foreground = sorted ? accentInkBrush : inkFaintBrush,
                    VerticalAlignment = VerticalAlignment.Center
                };
                RichTextHelper.SetRichText(unitBlock, unit);
                content.Children.Add(unitBlock);
            }

            if (sorted)
            {
                content.Children.Add(new TextBlock
                {
                    Text = attachedViewModel != null && attachedViewModel.SortAscending ? "▲" : "▼",
                    FontSize = 9,
                    Foreground = accentInkBrush,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            return content;
        }

        /// <summary>
        ///     构建单个表头单元格, 处理点击排序与拖动列头换位.
        /// </summary>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <param name="index">
        ///     列在当前可见列中的索引.
        /// </param>
        /// <returns>
        ///     表头单元格控件.
        /// </returns>
        private Control BuildHeaderCell(ConcentrationColumnKind kind, int index)
        {
            Border cell = new Border
            {
                BorderBrush = line2Brush,
                BorderThickness = index > 0 ? new Thickness(1, 0, 0, 0) : new Thickness(0),
                Background = Brushes.Transparent,
                ClipToBounds = true,
                Cursor = HandCursor,
                RenderTransform = new TranslateTransform()
            };
            bool sorted = attachedViewModel != null && attachedViewModel.SortColumn == kind;
            cell.Child = BuildHeaderContent(kind, sorted);

            bool pressed = false;
            bool moved = false;
            Point pressPoint = default;
            cell.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(cell).Properties.IsLeftButtonPressed || headerGrid == null)
                {
                    return;
                }

                pressed = true;
                moved = false;
                pressPoint = e.GetPosition(headerGrid);
                e.Pointer.Capture(cell);
                e.Handled = true;
            };
            cell.PointerMoved += (_, e) =>
            {
                if (!pressed || headerGrid == null)
                {
                    return;
                }

                Point position = e.GetPosition(headerGrid);
                // 横向位移超过阈值才进入列拖拽, 否则松开时视为点击排序.
                if (!moved && Math.Abs(position.X - pressPoint.X) > 4)
                {
                    moved = true;
                    BeginColumnDrag(index, kind, cell, pressPoint);
                }

                if (moved && columnDragging)
                {
                    UpdateColumnDrag(position.X);
                }

                e.Handled = true;
            };
            cell.PointerReleased += (_, e) =>
            {
                if (!pressed)
                {
                    return;
                }

                pressed = false;
                e.Pointer.Capture(null);
                if (moved && columnDragging && headerGrid != null)
                {
                    UpdateColumnDrag(e.GetPosition(headerGrid).X);
                    int target = columnDragTarget;
                    FinishColumnDrag(target);
                }
                else if (!moved)
                {
                    attachedViewModel?.ToggleSort(kind);
                }

                e.Handled = true;
            };
            cell.PointerCaptureLost += (_, _) =>
            {
                if (pressed)
                {
                    pressed = false;
                    CancelColumnDrag();
                }
            };
            return cell;
        }

        /// <summary>
        ///     开始拖动列头换位, 隐藏原列内容并创建跟随指针的浮层列.
        /// </summary>
        /// <param name="index">
        ///     被拖动列的索引.
        /// </param>
        /// <param name="kind">
        ///     被拖动列的类型.
        /// </param>
        /// <param name="cell">
        ///     被按下的列头单元格.
        /// </param>
        /// <param name="pressPoint">
        ///     按下时指针相对表头网格的坐标.
        /// </param>
        private void BeginColumnDrag(int index, ConcentrationColumnKind kind, Control cell, Point pressPoint)
        {
            columnDragging = true;
            columnDragFrom = index;
            columnDragTarget = index;
            columnDragCell = cell;
            StopOffsetTimer();
            columnOffsets = new double[currentColumns.Count];
            ApplyColumnOffsets();
            columnDragWidth = currentWidths[index];
            columnDragPressOffset = pressPoint.X - PrefixWidth(index);
            columnGhostLeft = PrefixWidth(index);
            cell.Cursor = SizeAllCursor;
            SetDraggedColumnContentHidden(index, true);
            columnGhost = BuildFloatingColumn(kind);
            ColumnDragCanvas.Children.Add(columnGhost);
            Canvas.SetLeft(columnGhost, columnGhostLeft);
            Canvas.SetTop(columnGhost, 0);
        }

        /// <summary>
        ///     构建拖拽时跟随指针的浮层列快照, 包含表头与全部数据单元格.
        /// </summary>
        /// <param name="kind">
        ///     被拖动列的类型.
        /// </param>
        /// <returns>
        ///     浮层列的外框控件.
        /// </returns>
        private Border BuildFloatingColumn(ConcentrationColumnKind kind)
        {
            StackPanel stack = new StackPanel
            {
                Width = columnDragWidth
            };
            Border header = new Border
            {
                Width = columnDragWidth,
                Height = HeaderHeight,
                BorderBrush = lineBrush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = BuildHeaderContent(kind, attachedViewModel != null && attachedViewModel.SortColumn == kind)
            };
            stack.Children.Add(header);
            if (attachedViewModel != null)
            {
                foreach (ConcentrationRowViewModel row in attachedViewModel.Rows)
                {
                    if (row.IsGroupHeader)
                    {
                        stack.Children.Add(new Border
                        {
                            Width = columnDragWidth,
                            Height = 28,
                            BorderBrush = lineBrush,
                            BorderThickness = new Thickness(0, 1, 0, 0),
                            Child = new TextBlock
                            {
                                Text = row.GroupTitle,
                                FontSize = 12,
                                FontWeight = FontWeight.SemiBold,
                                Foreground = inkMutedBrush,
                                VerticalAlignment = VerticalAlignment.Center,
                                Margin = new Thickness(12, 0, 0, 0)
                            }
                        });
                        continue;
                    }

                    Control cell = BuildDataCell(row, kind, 0);
                    cell.Width = columnDragWidth;
                    stack.Children.Add(new Border
                    {
                        Width = columnDragWidth,
                        Height = RowHeight,
                        BorderBrush = lineBrush,
                        BorderThickness = new Thickness(0, 1, 0, 0),
                        Child = cell
                    });
                }
            }

            return new Border
            {
                Width = columnDragWidth,
                Background = surfaceBrush,
                BorderBrush = accentBrush,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(6),
                ClipToBounds = true,
                IsHitTestVisible = false,
                Child = stack
            };
        }

        /// <summary>
        ///     更新拖拽中的浮层列位置, 根据浮层中心计算目标槽位并驱动其他列让位动画.
        /// </summary>
        /// <param name="pointerX">
        ///     指针相对表头网格的横坐标.
        /// </param>
        private void UpdateColumnDrag(double pointerX)
        {
            if (!columnDragging || headerGrid == null)
            {
                return;
            }

            double maxLeft = Math.Max(0, tableWidth - columnDragWidth);
            columnGhostLeft = Math.Clamp(pointerX - columnDragPressOffset, 0, maxLeft);
            if (columnGhost != null)
            {
                Canvas.SetLeft(columnGhost, columnGhostLeft);
            }

            // 浮层中心决定目标槽位, 拖至左右两端时直接吸附到首列或末列.
            int target;
            if (maxLeft <= 0)
            {
                target = 0;
            }
            else if (columnGhostLeft <= 0.01)
            {
                target = 0;
            }
            else if (columnGhostLeft >= maxLeft - 0.01)
            {
                target = currentColumns.Count - 1;
            }
            else
            {
                double center = columnGhostLeft + columnDragWidth * 0.5;
                target = ComputeSlotIndex(center);
            }

            target = Math.Clamp(target, 0, currentColumns.Count - 1);
            if (target == columnDragTarget)
            {
                return;
            }

            // 被跨越的列向拖拽反方向让出一列宽度, 形成实时换位预览.
            columnDragTarget = target;
            double[] targets = new double[currentColumns.Count];
            if (columnDragFrom < target)
            {
                for (int index = columnDragFrom + 1; index <= target; index++)
                {
                    targets[index] = -columnDragWidth;
                }
            }
            else if (target < columnDragFrom)
            {
                for (int index = target; index < columnDragFrom; index++)
                {
                    targets[index] = columnDragWidth;
                }
            }

            AnimateColumnOffsets(targets, 180);
        }

        /// <summary>
        ///     以三次缓出曲线将各列水平偏移量过渡到目标值, 结束或取消时更新动画句柄状态.
        /// </summary>
        /// <param name="targets">
        ///     各列的目标水平偏移量数组.
        /// </param>
        /// <param name="durationMilliseconds">
        ///     动画时长 (毫秒), 小于等于 0 时立即生效.
        /// </param>
        private void AnimateColumnOffsets(double[] targets, int durationMilliseconds)
        {
            int count = Math.Min(targets.Length, currentColumns.Count);
            if (columnOffsets.Length != currentColumns.Count)
            {
                columnOffsets = new double[currentColumns.Count];
            }

            StopOffsetTimer();
            if (durationMilliseconds <= 0 || count == 0)
            {
                for (int index = 0; index < count; index++)
                {
                    columnOffsets[index] = targets[index];
                }

                ApplyColumnOffsets();
                return;
            }

            double[] starts = (double[])columnOffsets.Clone();
            double[] localTargets = new double[columnOffsets.Length];
            Array.Copy(targets, localTargets, count);
            AnimationHandle? handle = null;
            handle = UiAnimationScheduler.Start(durationMilliseconds, progress =>
            {
                if (progress >= 1)
                {
                    for (int index = 0; index < columnOffsets.Length; index++)
                    {
                        columnOffsets[index] = localTargets[index];
                    }

                    ApplyColumnOffsets();
                    if (ReferenceEquals(columnOffsetAnimation, handle))
                    {
                        columnOffsetAnimation = null;
                    }

                    return;
                }

                double eased = 1 - Math.Pow(1 - progress, 3);
                for (int index = 0; index < columnOffsets.Length; index++)
                {
                    double from = index < starts.Length ? starts[index] : 0;
                    columnOffsets[index] = from + (localTargets[index] - from) * eased;
                }

                ApplyColumnOffsets();
            });
            columnOffsetAnimation = handle;
        }

        /// <summary>
        ///     停止正在运行的列偏移缓动动画并清空句柄.
        /// </summary>
        private void StopOffsetTimer()
        {
            columnOffsetAnimation?.Stop();
            columnOffsetAnimation = null;
        }

        /// <summary>
        ///     将 columnOffsets 中的水平偏移量应用到表头与所有数据行单元格.
        /// </summary>
        private void ApplyColumnOffsets()
        {
            for (int index = 0; index < headerCells.Count && index < columnOffsets.Length; index++)
            {
                SetCellOffset(headerCells[index], columnOffsets[index]);
            }

            for (int row = 0; row < rowCells.Count; row++)
            {
                List<Control> cells = rowCells[row];
                for (int index = 0; index < cells.Count && index < columnOffsets.Length; index++)
                {
                    SetCellOffset(cells[index], columnOffsets[index]);
                }
            }
        }

        /// <summary>
        ///     设置单元格平移变换的水平偏移量.
        /// </summary>
        /// <param name="cell">
        ///     目标单元格控件.
        /// </param>
        /// <param name="offset">
        ///     水平偏移量 (DIP).
        /// </param>
        private static void SetCellOffset(Control cell, double offset)
        {
            if (cell.RenderTransform is TranslateTransform transform)
            {
                transform.X = offset;
            }
        }

        /// <summary>
        ///     结束列头拖拽: 记录各列原视觉位置, 通知视图模型调整列顺序, 并从旧位置过渡到新布局.
        /// </summary>
        /// <param name="target">
        ///     落位的目标列索引.
        /// </param>
        private void FinishColumnDrag(int target)
        {
            if (!columnDragging)
            {
                return;
            }

            // 记录每列拖拽前的视觉左位置, 用于换位后从旧位置平滑落位.
            int from = columnDragFrom;
            double ghostLeft = columnGhostLeft;
            Dictionary<ConcentrationColumnKind, double> oldLeft = new Dictionary<ConcentrationColumnKind, double>();
            double left = 0;
            for (int index = 0; index < currentColumns.Count; index++)
            {
                double visualLeft = index == from ? ghostLeft : left + (index < columnOffsets.Length ? columnOffsets[index] : 0);
                oldLeft[currentColumns[index]] = visualLeft;
                left += currentWidths[index];
            }

            CleanupDragVisuals();
            // 顺序变化时先由视图模型移动列, 再在新布局上计算落地偏移.
            if (target != from)
            {
                StopOffsetTimer();
                attachedViewModel?.MoveVisibleColumn(from, target);
                if (currentColumns.Count == oldLeft.Count && currentColumns.Count > 0)
                {
                    double[] landing = new double[currentColumns.Count];
                    double prefix = 0;
                    bool any = false;
                    for (int index = 0; index < currentColumns.Count; index++)
                    {
                        double oldX = oldLeft.TryGetValue(currentColumns[index], out double value) ? value : prefix;
                        landing[index] = oldX - prefix;
                        if (Math.Abs(landing[index]) > 0.5)
                        {
                            any = true;
                        }

                        prefix += currentWidths[index];
                    }

                    columnOffsets = new double[landing.Length];
                    Array.Copy(landing, columnOffsets, landing.Length);
                    ApplyColumnOffsets();
                    if (any)
                    {
                        AnimateColumnOffsets(new double[landing.Length], 160);
                    }
                    else
                    {
                        ApplyColumnOffsets();
                    }
                }
            }
            else if (currentColumns.Count > 0)
            {
                double[] zeros = new double[currentColumns.Count];
                bool any = false;
                for (int index = 0; index < columnOffsets.Length; index++)
                {
                    if (Math.Abs(columnOffsets[index]) > 0.5)
                    {
                        any = true;
                    }
                }

                AnimateColumnOffsets(zeros, any ? 180 : 0);
            }
        }

        /// <summary>
        ///     取消列头拖拽并恢复拖拽前的视觉与数据状态.
        /// </summary>
        private void CancelColumnDrag()
        {
            bool hadDrag = columnDragging;
            CleanupDragVisuals();
            if (hadDrag)
            {
                StopOffsetTimer();
                RebuildTable();
            }
        }

        /// <summary>
        ///     移除拖拽浮层列, 恢复被隐藏列的内容显示与光标, 并重置拖拽状态.
        /// </summary>
        private void CleanupDragVisuals()
        {
            if (columnGhost != null)
            {
                ColumnDragCanvas?.Children.Remove(columnGhost);
            }

            columnGhost = null;
            int from = columnDragFrom;
            if (from >= 0 && from < currentColumns.Count)
            {
                SetDraggedColumnContentHidden(from, false);
            }

            if (columnDragCell != null)
            {
                columnDragCell.Cursor = HandCursor;
            }

            columnDragging = false;
            columnDragCell = null;
            columnDragFrom = -1;
        }

        /// <summary>
        ///     隐藏或恢复被拖拽列在表头与所有数据行中的单元格内容.
        /// </summary>
        /// <param name="index">
        ///     列索引.
        /// </param>
        /// <param name="hidden">
        ///     是否隐藏内容.
        /// </param>
        private void SetDraggedColumnContentHidden(int index, bool hidden)
        {
            if (index < 0 || index >= currentColumns.Count)
            {
                return;
            }

            if (index < headerCells.Count && headerCells[index] is Border header && header.Child != null)
            {
                header.Child.IsVisible = !hidden;
            }

            foreach (List<Control> row in rowCells)
            {
                if (index < row.Count && row[index] is Border cell && cell.Child != null)
                {
                    cell.Child.IsVisible = !hidden;
                }
            }
        }

        /// <summary>
        ///     根据横坐标查找其所属的列槽位索引.
        /// </summary>
        /// <param name="x">
        ///     相对表格左边缘的横坐标 (DIP).
        /// </param>
        /// <returns>
        ///     列索引, 超出最右侧时返回最后一列.
        /// </returns>
        private int ComputeSlotIndex(double x)
        {
            double left = 0;
            for (int index = 0; index < currentWidths.Length; index++)
            {
                double right = left + currentWidths[index];
                if (x < right)
                {
                    return index;
                }

                left = right;
            }

            return Math.Max(0, currentWidths.Length - 1);
        }

        /// <summary>
        ///     构建单行数据网格并登记到行单元格集合中, 供列宽与偏移量刷新使用.
        /// </summary>
        /// <param name="row">
        ///     数据行视图模型.
        /// </param>
        private void BuildRow(ConcentrationRowViewModel row)
        {
            Grid grid = new Grid
            {
                Width = tableWidth,
                Height = RowHeight
            };
            for (int index = 0; index < currentColumns.Count; index++)
            {
                grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(currentWidths[index], GridUnitType.Pixel)));
            }

            List<Control> cells = new List<Control>(currentColumns.Count);
            for (int index = 0; index < currentColumns.Count; index++)
            {
                Control cell = BuildDataCell(row, currentColumns[index], index);
                Grid.SetColumn(cell, index);
                grid.Children.Add(cell);
                cells.Add(cell);
            }

            rowCells.Add(cells);
            Border rowBorder = new Border
            {
                Width = tableWidth,
                Child = grid
            };
            rowBorder.Classes.Add("tableRow");
            if (row.IsSolid)
            {
                rowBorder.Classes.Add("precipitate");
            }

            dataGrids.Add(grid);
            TableContainer.Children.Add(rowBorder);
        }

        /// <summary>
        ///     根据列类型构建数据单元格, 公式列带物种色条与固体标记, 摩尔浓度列附带比例条.
        /// </summary>
        /// <param name="row">
        ///     数据行视图模型.
        /// </param>
        /// <param name="kind">
        ///     列类型.
        /// </param>
        /// <param name="index">
        ///     列索引, 决定是否绘制左侧分隔线.
        /// </param>
        /// <returns>
        ///     数据单元格控件.
        /// </returns>
        private Control BuildDataCell(ConcentrationRowViewModel row, ConcentrationColumnKind kind, int index)
        {
            Border cell = new Border
            {
                BorderBrush = lineBrush,
                BorderThickness = index > 0 ? new Thickness(1, 0, 0, 0) : new Thickness(0),
                Padding = new Thickness(8, 0, 8, 0),
                Background = Brushes.Transparent,
                ClipToBounds = true,
                RenderTransform = new TranslateTransform()
            };
            if (kind == ConcentrationColumnKind.Formula)
            {
                StackPanel stack = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Border colorBar = new Border
                {
                    Width = 3,
                    Height = 16,
                    CornerRadius = new CornerRadius(1.5),
                    Background = row.SpeciesBrush,
                    VerticalAlignment = VerticalAlignment.Center
                };
                stack.Children.Add(colorBar);
                TextBlock formula = new TextBlock
                {
                    FontWeight = FontWeight.SemiBold
                };
                formula.Classes.Add("cellText");
                formula.Classes.Add("mono");
                RichTextHelper.SetRichText(formula, row.FormulaText);
                stack.Children.Add(formula);
                if (row.IsSolid)
                {
                    Border badge = new Border
                    {
                        Background = accentBrush,
                        CornerRadius = new CornerRadius(4),
                        Padding = new Thickness(4, 0, 4, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        Child = new TextBlock
                        {
                            Text = "s",
                            FontSize = 10,
                            FontWeight = FontWeight.Bold,
                            Foreground = onAccentBrush
                        }
                    };
                    stack.Children.Add(badge);
                }

                cell.Child = stack;
                return cell;
            }

            if (kind == ConcentrationColumnKind.MolarConcentration)
            {
                StackPanel stack = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Spacing = 3
                };
                TextBlock value = new TextBlock
                {
                    TextAlignment = TextAlignment.Right
                };
                value.Classes.Add("cellValue");
                value.HorizontalAlignment = HorizontalAlignment.Stretch;
                RichTextHelper.SetRichText(value, row.GetCellText(kind));
                stack.Children.Add(value);
                double ratio = Math.Clamp(row.BarRatio, 0, 1);
                Grid track = new Grid
                {
                    Background = lineBrush
                };
                track.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(ratio, GridUnitType.Star)));
                track.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(Math.Max(1e-6, 1 - ratio), GridUnitType.Star)));
                Border bar = new Border
                {
                    Background = row.IsSolid ? c400Brush : c300Brush,
                    CornerRadius = new CornerRadius(2)
                };
                Grid.SetColumn(bar, 0);
                track.Children.Add(bar);
                Border trackBorder = new Border
                {
                    Height = 3,
                    CornerRadius = new CornerRadius(2),
                    ClipToBounds = true,
                    Background = lineBrush,
                    Child = track
                };
                stack.Children.Add(trackBorder);
                cell.Child = stack;
                return cell;
            }

            TextBlock text = new TextBlock
            {
                TextAlignment = kind == ConcentrationColumnKind.Name ? TextAlignment.Left : TextAlignment.Right
            };
            RichTextHelper.SetRichText(text, row.GetCellText(kind));
            if (kind == ConcentrationColumnKind.Name)
            {
                text.Classes.Add("cellText");
            }
            else
            {
                text.Classes.Add("cellValue");
                text.HorizontalAlignment = HorizontalAlignment.Stretch;
            }

            cell.Child = text;
            return cell;
        }

        /// <summary>
        ///     测量列内容所需宽度并请求视图模型按内容自适应该列宽度.
        /// </summary>
        /// <param name="kind">
        ///     待自适应的列类型.
        /// </param>
        private void AutoFitColumn(ConcentrationColumnKind kind)
        {
            if (attachedViewModel == null)
            {
                return;
            }

            double desired = MeasureColumnWidth(kind);
            attachedViewModel.AutoFitColumn(kind, desired, availableWidth);
        }

        /// <summary>
        ///     以表头和所有数据单元格文本为样本测量列宽, 预留单元格内边距.
        /// </summary>
        /// <param name="kind">
        ///     待测量的列类型.
        /// </param>
        /// <returns>
        ///     列所需的像素宽度 (DIP).
        /// </returns>
        private double MeasureColumnWidth(ConcentrationColumnKind kind)
        {
            double width = Math.Max
            (
                MeasureText(ConcentrationTableLayout.GetHeaderName(kind), UiThemeResources.UiTypeface, 12, FontWeight.SemiBold),
                MeasureText(ConcentrationTableLayout.GetHeader(kind), UiThemeResources.UiTypeface, 11, FontWeight.Normal)
            );
            if (kind == ConcentrationColumnKind.MolarConcentration)
            {
                width = Math.Max(width, 96);
            }

            if (attachedViewModel != null)
            {
                foreach (ConcentrationRowViewModel row in attachedViewModel.Rows)
                {
                    if (row.IsGroupHeader)
                    {
                        continue;
                    }

                    string text = row.GetCellText(kind);
                    double cellWidth;
                    if (kind == ConcentrationColumnKind.Formula)
                    {
                        cellWidth = MeasureText(text + (row.IsSolid ? "  s" : string.Empty), UiThemeResources.MonoTypeface, 12.5, FontWeight.SemiBold) + 14;
                    }
                    else if (kind == ConcentrationColumnKind.Name)
                    {
                        cellWidth = MeasureText(text, UiThemeResources.UiTypeface, 12.5, FontWeight.Normal);
                    }
                    else
                    {
                        cellWidth = MeasureText(text, UiThemeResources.MonoTypeface, 12.5, FontWeight.Normal);
                    }

                    width = Math.Max(width, cellWidth);
                }
            }

            return width + RowCellPadding;
        }

        /// <summary>
        ///     测量单段文本在指定字体与字号下的渲染宽度.
        /// </summary>
        /// <param name="text">
        ///     待测量文本.
        /// </param>
        /// <param name="typeface">
        ///     字体.
        /// </param>
        /// <param name="fontSize">
        ///     字号.
        /// </param>
        /// <param name="weight">
        ///     字重.
        /// </param>
        /// <returns>
        ///     包含尾随空白的文本宽度 (DIP), 空文本返回 0.
        /// </returns>
        private static double MeasureText(string text, Typeface typeface, double fontSize, FontWeight weight)
        {
            if (string.IsNullOrEmpty(text))
            {
                return 0;
            }

            FormattedText formatted = new FormattedText
            (
                text,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                typeface,
                fontSize,
                Brushes.Black
            );
            return formatted.WidthIncludingTrailingWhitespace;
        }

        /// <summary>
        ///     延迟创建并复用表头列显示控制右键菜单, 打开时按当前可见状态刷新勾选标记.
        /// </summary>
        /// <returns>
        ///     列显示控制菜单.
        /// </returns>
        private ContextMenu EnsureColumnMenu()
        {
            if (columnMenu != null)
            {
                return columnMenu;
            }

            ContextMenu menu = new ContextMenu();
            List<(ConcentrationColumnKind Kind, MenuItem Item)> items = new List<(ConcentrationColumnKind, MenuItem)>();
            foreach (ConcentrationColumnKind kind in ConcentrationTableLayout.AllColumns)
            {
                ConcentrationColumnKind capturedKind = kind;
                MenuItem item = new MenuItem();
                if (kind == ConcentrationColumnKind.Formula)
                {
                    item.IsEnabled = false;
                }
                else
                {
                    item.Click += (_, _) => attachedViewModel?.SetColumnVisibility(capturedKind, attachedViewModel != null && !attachedViewModel.IsColumnVisible(capturedKind));
                }

                items.Add((kind, item));
                menu.Items.Add(item);
            }

            menu.Items.Add(new Separator());
            MenuItem reset = new MenuItem { Header = "恢复默认列布局" };
            reset.Click += (_, _) => attachedViewModel?.ResetColumns();
            menu.Items.Add(reset);
            menu.Opening += (_, _) =>
            {
                foreach ((ConcentrationColumnKind kind, MenuItem item) in items)
                {
                    bool visible = attachedViewModel != null && attachedViewModel.IsColumnVisible(kind);
                    item.Header = (visible ? "✓ " : "　 ") + ConcentrationTableLayout.GetHeader(kind);
                }
            };
            columnMenu = menu;
            return menu;
        }
    }
}
