using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using HydroLibra.Controls;
using HydroLibra.Equilibrium;
using HydroLibra.Models;
using HydroLibra.Services;
using HydroLibra.Simulation;
using HydroLibra.ViewModels;

namespace HydroLibra.Views
{
    /// <summary>
    ///     自绘曲线画布: 网格坐标轴、PCHIP 平滑曲线、缩放平移、悬浮游标与固定读数点.
    /// </summary>
    public sealed class ChartCanvas : Control
    {
        // 绘图区相对控件四边的留白, 单位 px.
        private const double PlotLeft = 72;
        private const double PlotRight = 16;
        private const double PlotTop = 22;
        private const double PlotBottom = 44;

        // 当前绑定的视图模型与主题画刷 / 画笔实例, 画刷在挂载到视觉树时从主题资源加载.
        private ChartViewModel? viewModel;
        private IBrush surfaceBrush = Brushes.White;
        private IBrush gridBrush = Brushes.AliceBlue;
        private IBrush axisBrush = Brushes.Gray;
        private IBrush tickBrush = Brushes.DimGray;
        private IBrush accentBrush = Brushes.DeepSkyBlue;
        private IBrush mutedBrush = Brushes.DimGray;
        private Pen gridPen = new Pen(Brushes.AliceBlue, 1);
        private Pen axisPen = new Pen(Brushes.Gray, 1);
        private Pen cursorPen = new Pen(Brushes.DeepSkyBlue, 1.2);
        private Pen pinnedCursorPen = new Pen(Brushes.DeepSkyBlue, 1.6);
        private Pen markerPen = new Pen(Brushes.White, 1.5);
        // 拖拽平移与拖拽固定读数点状态, 以及上一次指针位置.
        private bool draggingPan;
        private bool draggingPin;
        private Point lastPoint;

        // 已渲染的结果版本与曲线淡入动画进度, fadeProgress 为 1 表示完全显示.
        private int renderedResultVersion = -1;
        private double fadeProgress = 1;
        private AnimationHandle? fadeAnimation;

        // PCHIP 采样序列缓存, 按物种编号缓存; 结果 / 纵轴刻度 / 对数横轴变化时整体失效.
        private readonly Dictionary<int, List<PchipSeries>> seriesCache = new Dictionary<int, List<PchipSeries>>();
        private SimulationResult? seriesCacheResult;
        private ChartAxisScale seriesCacheScale;
        private bool seriesCacheXLog;

        // 曲线几何与画笔缓存, 记录绘图区与坐标范围用于精确失效判断.
        private readonly Dictionary<int, StreamGeometry?> geometryCache = new Dictionary<int, StreamGeometry?>();
        private readonly Dictionary<(int Slot, bool Nearest), Pen> curvePenCache = new Dictionary<(int, bool), Pen>();
        private SimulationResult? geometryCacheResult;
        private ChartAxisScale geometryCacheScale;
        private bool geometryCacheXLog;
        private Rect geometryCachePlot;
        private double geometryCacheXMin;
        private double geometryCacheXMax;
        private double geometryCacheYMin;
        private double geometryCacheYMax;
        private bool geometryCacheValid;

        // 网格与坐标轴图层缓存, 以及空数据提示文本排版缓存.
        private AxisLayerCache? axisLayerCache;
        private List<PositionedText>? emptyOverlayTextPieces;
        private string emptyOverlayCachedText = string.Empty;
        private Rect emptyOverlayCachedPlot;

        /// <summary>
        ///     构造曲线画布.
        /// </summary>
        public ChartCanvas()
        {
            Focusable = true;
            ClipToBounds = true;
            Cursor = new Cursor(StandardCursorType.Cross);
            DataContextChanged += (_, _) => AttachViewModel(DataContext as ChartViewModel);
            AttachedToVisualTree += (_, _) =>
            {
                LoadBrushes();
                AttachViewModel(DataContext as ChartViewModel);
                InvalidateVisual();
            };
            DetachedFromVisualTree += (_, _) => AttachViewModel(null);
        }

        /// <summary>
        ///     从主题资源加载画刷并重建画笔, 同时失效坐标轴与空提示排版缓存.
        /// </summary>
        private void LoadBrushes()
        {
            surfaceBrush = UiThemeResources.FindBrush(this, "SurfaceBrush", Color.Parse("#F4FBFF"));
            gridBrush = UiThemeResources.FindBrush(this, "ChartGridBrush", Color.Parse("#BBDDF1"));
            axisBrush = UiThemeResources.FindBrush(this, "ChartAxisBrush", Color.Parse("#5A9BC2"));
            tickBrush = UiThemeResources.FindBrush(this, "ChartTickBrush", Color.Parse("#3C6882"));
            accentBrush = UiThemeResources.FindBrush(this, "AccentBrush", Color.Parse("#66CCFF"));
            mutedBrush = UiThemeResources.FindBrush(this, "InkMutedBrush", Color.Parse("#244B63"));
            gridPen = new Pen(gridBrush, 1);
            axisPen = new Pen(axisBrush, 1);
            cursorPen = new Pen(accentBrush, 1.2);
            pinnedCursorPen = new Pen(accentBrush, 1.6);
            markerPen = new Pen(surfaceBrush, 1.5);
            axisLayerCache = null;
            emptyOverlayTextPieces = null;
        }

        /// <summary>
        ///     切换绑定的视图模型, 解除旧事件订阅并清理渲染缓存与淡入动画.
        /// </summary>
        /// <param name="vm">
        ///     新的图表视图模型, 可为 null 表示解绑.
        /// </param>
        private void AttachViewModel(ChartViewModel? vm)
        {
            if (ReferenceEquals(viewModel, vm))
            {
                return;
            }

            if (viewModel != null)
            {
                viewModel.RenderInvalidated -= OnRenderInvalidated;
            }

            ClearRenderCaches();
            fadeAnimation?.Stop();
            fadeAnimation = null;
            viewModel = vm;
            if (viewModel != null)
            {
                viewModel.RenderInvalidated += OnRenderInvalidated;
                renderedResultVersion = viewModel.ResultVersion;
                fadeProgress = 1;
            }

            InvalidateVisual();
        }

        /// <summary>
        ///     响应视图模型渲染失效事件: 结果版本变化时清缓存并播放淡入, 结果清空时重置为静态状态.
        /// </summary>
        private void OnRenderInvalidated()
        {
            ChartViewModel? vm = viewModel;
            if (vm != null && vm.Result != null && vm.ResultVersion != renderedResultVersion)
            {
                renderedResultVersion = vm.ResultVersion;
                ClearRenderCaches();
                StartFade();
            }
            else if (vm != null && vm.Result == null)
            {
                renderedResultVersion = vm.ResultVersion;
                ClearRenderCaches();
                fadeAnimation?.Stop();
                fadeAnimation = null;
                fadeProgress = 1;
            }

            InvalidateVisual();
        }

        /// <summary>
        ///     启动约 160 ms 的曲线淡入动画, 采用三次缓出曲线刷新透明度.
        /// </summary>
        private void StartFade()
        {
            fadeAnimation?.Stop();
            fadeProgress = 0;
            AnimationHandle? handle = null;
            handle = UiAnimationScheduler.Start(160.0, progress =>
            {
                if (progress >= 1)
                {
                    fadeProgress = 1;
                    if (ReferenceEquals(fadeAnimation, handle))
                    {
                        fadeAnimation = null;
                    }

                    InvalidateVisual();
                    return;
                }

                fadeProgress = 1 - Math.Pow(1 - progress, 3);
                InvalidateVisual();
            });
            fadeAnimation = handle;
        }

        /// <inheritdoc />
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            ChartViewModel? vm = viewModel;
            Rect plot = GetPlotRect();
            if (vm == null || plot.Width <= 4 || plot.Height <= 4)
            {
                return;
            }

            vm.GetViewRange(out double xMin, out double xMax, out double yMin, out double yMax);
            if (!(xMax > xMin) || !(yMax > yMin))
            {
                return;
            }

            context.DrawRectangle(surfaceBrush, null, plot);
            DrawGridAndAxes(context, vm, plot, xMin, xMax, yMin, yMax);
            if (vm.ShowEmptyOverlay)
            {
                DrawEmptyOverlay(context, vm, plot);
            }

            DrawCurves(context, vm, plot, xMin, xMax, yMin, yMax);
            DrawCursor(context, vm, plot, xMin, xMax, yMin, yMax);
        }

        /// <summary>
        ///     在绘图区中央绘制空数据提示文本, 文本与绘图区不变时复用已排版的文本片段.
        /// </summary>
        /// <param name="context">
        ///     绘图上下文.
        /// </param>
        /// <param name="vm">
        ///     图表视图模型.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        private void DrawEmptyOverlay(DrawingContext context, ChartViewModel vm, Rect plot)
        {
            string text = vm.EmptyOverlayText ?? string.Empty;
            if (emptyOverlayTextPieces == null || !string.Equals(emptyOverlayCachedText, text, StringComparison.Ordinal) || emptyOverlayCachedPlot != plot)
            {
                List<PositionedText> pieces = new List<PositionedText>();
                AppendTextPieces
                (
                    pieces,
                    text,
                    new Point(plot.Left + plot.Width * 0.5, plot.Top + plot.Height * 0.5),
                    UiThemeResources.UiTypeface,
                    13,
                    mutedBrush,
                    HorizontalTextAlign.Center,
                    VerticalTextAlign.Middle
                );
                emptyOverlayTextPieces = pieces;
                emptyOverlayCachedText = text;
                emptyOverlayCachedPlot = plot;
            }

            using (context.PushClip(plot))
            {
                for (int index = 0; index < emptyOverlayTextPieces.Count; index++)
                {
                    PositionedText piece = emptyOverlayTextPieces[index];
                    context.DrawText(piece.Formatted, piece.Position);
                }
            }
        }

        /// <summary>
        ///     根据控件边界与四边留白计算绘图区矩形.
        /// </summary>
        /// <returns>
        ///     绘图区矩形, 宽高不会小于 0.
        /// </returns>
        private Rect GetPlotRect()
        {
            double width = Math.Max(0, Bounds.Width - PlotLeft - PlotRight);
            double height = Math.Max(0, Bounds.Height - PlotTop - PlotBottom);
            return new Rect(PlotLeft, PlotTop, width, height);
        }

        /// <summary>
        ///     绘制网格线、坐标轴边框与刻度标签, 复用匹配当前视口的坐标轴图层缓存.
        /// </summary>
        /// <param name="context">
        ///     绘图上下文.
        /// </param>
        /// <param name="vm">
        ///     图表视图模型.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <param name="yMin">
        ///     纵轴显示下限.
        /// </param>
        /// <param name="yMax">
        ///     纵轴显示上限.
        /// </param>
        private void DrawGridAndAxes(DrawingContext context, ChartViewModel vm, Rect plot, double xMin, double xMax, double yMin, double yMax)
        {
            if (axisLayerCache == null || !axisLayerCache.Matches(plot, xMin, xMax, yMin, yMax, vm.YScale, vm.XLog))
            {
                axisLayerCache = BuildAxisLayer(vm, plot, xMin, xMax, yMin, yMax);
            }

            AxisLayerCache layer = axisLayerCache;
            for (int index = 0; index < layer.Lines.Count; index++)
            {
                LineSegment line = layer.Lines[index];
                context.DrawLine(gridPen, line.Start, line.End);
            }

            context.DrawRectangle(null, axisPen, plot);
            for (int index = 0; index < layer.Texts.Count; index++)
            {
                PositionedText text = layer.Texts[index];
                context.DrawText(text.Formatted, text.Position);
            }
        }

        /// <summary>
        ///     构建坐标轴图层: 生成网格线段与刻度标签文本, 支持线性横轴与对数横轴两种刻度布局.
        /// </summary>
        /// <param name="vm">
        ///     图表视图模型.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <param name="yMin">
        ///     纵轴显示下限.
        /// </param>
        /// <param name="yMax">
        ///     纵轴显示上限.
        /// </param>
        /// <returns>
        ///     包含网格线段与已排版文本的坐标轴图层缓存.
        /// </returns>
        private AxisLayerCache BuildAxisLayer(ChartViewModel vm, Rect plot, double xMin, double xMax, double yMin, double yMax)
        {
            AxisLayerCache layer = new AxisLayerCache(plot, xMin, xMax, yMin, yMax, vm.YScale, vm.XLog);
            List<double> yTicks = BuildLinearTicks(yMin, yMax, 5);
            for (int index = 0; index < yTicks.Count; index++)
            {
                double tick = yTicks[index];
                if (tick < yMin - 1e-12 || tick > yMax + 1e-12)
                {
                    continue;
                }

                double y = MapY(tick, plot, yMin, yMax);
                layer.Lines.Add(new LineSegment(new Point(plot.Left, y), new Point(plot.Right, y)));
                AppendTextPieces
                (
                    layer.Texts,
                    FormatYAxisLabel(vm.YScale, tick),
                    new Point(plot.Left - 8, y),
                    UiThemeResources.MonoTypeface,
                    11,
                    tickBrush,
                    HorizontalTextAlign.Right,
                    VerticalTextAlign.Middle
                );
            }

            if (UseLogX(vm, xMin, xMax))
            {
                double logMin = Math.Log10(GetLogFloor(xMin, xMax));
                double logMax = Math.Log10(xMax);
                int startExponent = (int)Math.Ceiling(logMin);
                int endExponent = (int)Math.Floor(logMax);
                int step = Math.Max(1, (int)Math.Ceiling((endExponent - startExponent + 1) / 6.0));
                for (int exponent = startExponent; exponent <= endExponent; exponent += step)
                {
                    double time = Math.Pow(10, exponent);
                    double x = MapX(time, plot, xMin, xMax);
                    layer.Lines.Add(new LineSegment(new Point(x, plot.Top), new Point(x, plot.Bottom)));
                    string label = "10" + ChemicalTextFormatter.ToSuperscript(exponent.ToString(CultureInfo.InvariantCulture));
                    AppendTextPieces
                    (
                        layer.Texts,
                        label,
                        new Point(x, plot.Bottom + 8),
                        UiThemeResources.MonoTypeface,
                        11,
                        tickBrush,
                        HorizontalTextAlign.Center,
                        VerticalTextAlign.Top
                    );
                }
            }
            else
            {
                List<double> xTicks = BuildLinearTicks(xMin, xMax, 6);
                for (int index = 0; index < xTicks.Count; index++)
                {
                    double tick = xTicks[index];
                    if (tick < xMin - 1e-12 || tick > xMax + 1e-12)
                    {
                        continue;
                    }

                    double x = MapX(tick, plot, xMin, xMax);
                    layer.Lines.Add(new LineSegment(new Point(x, plot.Top), new Point(x, plot.Bottom)));
                    AppendTextPieces
                    (
                        layer.Texts,
                        NumberFormatter.Format(tick),
                        new Point(x, plot.Bottom + 8),
                        UiThemeResources.MonoTypeface,
                        11,
                        tickBrush,
                        HorizontalTextAlign.Center,
                        VerticalTextAlign.Top
                    );
                }
            }

            string yCaption = vm.YScale switch
            {
                ChartAxisScale.Linear => "c / mol·L⁻¹",
                ChartAxisScale.Log => "lg c",
                ChartAxisScale.NegativeLog => "−lg c",
                _ => string.Empty
            };
            AppendTextPieces(layer.Texts, yCaption, new Point(plot.Left, plot.Top - 17), UiThemeResources.MonoTypeface, 11, tickBrush, HorizontalTextAlign.Left, VerticalTextAlign.Top);
            AppendTextPieces(layer.Texts, "t / s", new Point(plot.Right, plot.Bottom + 24), UiThemeResources.MonoTypeface, 11, tickBrush, HorizontalTextAlign.Right, VerticalTextAlign.Top);
            return layer;
        }

        /// <summary>
        ///     在指定范围内生成 1 / 2 / 5 阶梯的规整线性刻度值.
        /// </summary>
        /// <param name="minimum">
        ///     范围下限.
        /// </param>
        /// <param name="maximum">
        ///     范围上限.
        /// </param>
        /// <param name="targetCount">
        ///     期望的刻度数量.
        /// </param>
        /// <returns>
        ///     升序排列的刻度值列表, 范围非法时仅包含下限.
        /// </returns>
        private static List<double> BuildLinearTicks(double minimum, double maximum, int targetCount)
        {
            List<double> ticks = new List<double>();
            double range = maximum - minimum;
            if (!(range > 0) || !double.IsFinite(range))
            {
                ticks.Add(minimum);
                return ticks;
            }

            double rawStep = range / Math.Max(1, targetCount);
            double magnitude = Math.Pow(10, Math.Floor(Math.Log10(rawStep)));
            if (!double.IsFinite(magnitude) || magnitude <= 0)
            {
                ticks.Add(minimum);
                return ticks;
            }

            double normalized = rawStep / magnitude;
            double nice = normalized <= 1 ? 1 :
                normalized <= 2 ? 2 :
                normalized <= 5 ? 5 : 10;
            double step = nice * magnitude;
            double first = Math.Ceiling(minimum / step - 1e-12) * step;
            for (double value = first; value <= maximum + step * 1e-9; value += step)
            {
                ticks.Add(Math.Abs(value) < step * 1e-12 ? 0 : value);
                if (ticks.Count > 200)
                {
                    break;
                }
            }

            return ticks;
        }

        /// <summary>
        ///     按纵轴刻度类型格式化刻度标签, 对数类刻度输出 10 的幂次上标文本.
        /// </summary>
        /// <param name="scale">
        ///     纵轴刻度类型.
        /// </param>
        /// <param name="value">
        ///     刻度值.
        /// </param>
        /// <returns>
        ///     格式化后的刻度标签.
        /// </returns>
        private static string FormatYAxisLabel(ChartAxisScale scale, double value)
        {
            if (scale == ChartAxisScale.Linear)
            {
                return NumberFormatter.Format(value);
            }

            double logarithm = scale == ChartAxisScale.Log ? value : -value;
            string exponentText = Math.Abs(logarithm - Math.Round(logarithm)) < 1e-6
                ? ((long)Math.Round(logarithm)).ToString(CultureInfo.InvariantCulture)
                : logarithm.ToString("G3", CultureInfo.InvariantCulture);
            return "10" + ChemicalTextFormatter.ToSuperscript(exponentText);
        }

        /// <summary>
        ///     绘制全部曲线: 先绘制普通曲线, 再在悬浮高亮时将最接近指针的曲线置顶绘制.
        /// </summary>
        /// <param name="context">
        ///     绘图上下文.
        /// </param>
        /// <param name="vm">
        ///     图表视图模型.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <param name="yMin">
        ///     纵轴显示下限.
        /// </param>
        /// <param name="yMax">
        ///     纵轴显示上限.
        /// </param>
        private void DrawCurves(DrawingContext context, ChartViewModel vm, Rect plot, double xMin, double xMax, double yMin, double yMax)
        {
            SimulationResult? result = vm.Result;
            if (result == null || result.SampleCount == 0)
            {
                return;
            }

            bool highlightNearest = vm.CursorActive && !vm.IsPinned && vm.NearestCurveSlot.HasValue;
            int nearestSlot = vm.NearestCurveSlot ?? -1;
            PrepareGeometryCache(vm, result, plot, xMin, xMax, yMin, yMax);
            using (context.PushClip(plot))
            {
                IDisposable? opacityState = fadeProgress < 0.999 ? context.PushOpacity(Math.Clamp(fadeProgress, 0, 1)) : null;
                try
                {
                    for (int index = 0; index < vm.Curves.Count; index++)
                    {
                        ChartCurveViewModel curve = vm.Curves[index];
                        if (highlightNearest && nearestSlot == curve.Slot)
                        {
                            continue;
                        }

                        DrawCurveGeometry(context, vm, result, curve, false, plot, xMin, xMax, yMin, yMax);
                    }

                    if (highlightNearest)
                    {
                        for (int index = 0; index < vm.Curves.Count; index++)
                        {
                            ChartCurveViewModel curve = vm.Curves[index];
                            if (nearestSlot == curve.Slot)
                            {
                                DrawCurveGeometry(context, vm, result, curve, true, plot, xMin, xMax, yMin, yMax);
                                break;
                            }
                        }
                    }
                }
                finally
                {
                    opacityState?.Dispose();
                }
            }
        }

        /// <summary>
        ///     绘制单条物种曲线的几何图形, 使用缓存几何与对应高亮状态的画笔.
        /// </summary>
        /// <param name="context">
        ///     绘图上下文.
        /// </param>
        /// <param name="vm">
        ///     图表视图模型.
        /// </param>
        /// <param name="result">
        ///     模拟结果.
        /// </param>
        /// <param name="curve">
        ///     曲线视图模型.
        /// </param>
        /// <param name="isNearest">
        ///     是否为悬浮高亮曲线.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <param name="yMin">
        ///     纵轴显示下限.
        /// </param>
        /// <param name="yMax">
        ///     纵轴显示上限.
        /// </param>
        private void DrawCurveGeometry
        (
            DrawingContext context,
            ChartViewModel vm,
            SimulationResult result,
            ChartCurveViewModel curve,
            bool isNearest,
            Rect plot,
            double xMin,
            double xMax,
            double yMin,
            double yMax
        )
        {
            StreamGeometry? geometry = GetCurveGeometry(vm, result, curve.SpeciesId, plot, xMin, xMax, yMin, yMax);
            if (geometry == null)
            {
                return;
            }

            context.DrawGeometry(null, GetCurvePen(curve, isNearest), geometry);
        }

        /// <summary>
        ///     在绘制曲线前校验几何缓存条件, 结果、刻度、对数轴、绘图区或视口范围变化时清空几何缓存.
        /// </summary>
        /// <param name="vm">
        ///     图表视图模型.
        /// </param>
        /// <param name="result">
        ///     模拟结果.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <param name="yMin">
        ///     纵轴显示下限.
        /// </param>
        /// <param name="yMax">
        ///     纵轴显示上限.
        /// </param>
        private void PrepareGeometryCache(ChartViewModel vm, SimulationResult result, Rect plot, double xMin, double xMax, double yMin, double yMax)
        {
            if (geometryCacheValid &&
                ReferenceEquals(geometryCacheResult, result) &&
                geometryCacheScale == vm.YScale &&
                geometryCacheXLog == vm.XLog &&
                geometryCachePlot == plot &&
                geometryCacheXMin == xMin &&
                geometryCacheXMax == xMax &&
                geometryCacheYMin == yMin &&
                geometryCacheYMax == yMax)
            {
                return;
            }

            geometryCache.Clear();
            geometryCacheValid = true;
            geometryCacheResult = result;
            geometryCacheScale = vm.YScale;
            geometryCacheXLog = vm.XLog;
            geometryCachePlot = plot;
            geometryCacheXMin = xMin;
            geometryCacheXMax = xMax;
            geometryCacheYMin = yMin;
            geometryCacheYMax = yMax;
        }

        /// <summary>
        ///     获取指定物种曲线的缓存几何, 未命中时构建并写回缓存.
        /// </summary>
        /// <param name="vm">
        ///     图表视图模型.
        /// </param>
        /// <param name="result">
        ///     模拟结果.
        /// </param>
        /// <param name="speciesId">
        ///     物种编号.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <param name="yMin">
        ///     纵轴显示下限.
        /// </param>
        /// <param name="yMax">
        ///     纵轴显示上限.
        /// </param>
        /// <returns>
        ///     曲线几何, 无有效采样点时返回 null.
        /// </returns>
        private StreamGeometry? GetCurveGeometry
        (
            ChartViewModel vm,
            SimulationResult result,
            int speciesId,
            Rect plot,
            double xMin,
            double xMax,
            double yMin,
            double yMax
        )
        {
            if (geometryCache.TryGetValue(speciesId, out StreamGeometry? cached))
            {
                return cached;
            }

            StreamGeometry? geometry = BuildCurveGeometry(vm, result, speciesId, plot, xMin, xMax, yMin, yMax);
            geometryCache[speciesId] = geometry;
            return geometry;
        }

        /// <summary>
        ///     获取指定曲线在普通或高亮状态下的画笔, 按槽位与高亮标记缓存并设置圆角端点.
        /// </summary>
        /// <param name="curve">
        ///     曲线视图模型.
        /// </param>
        /// <param name="isNearest">
        ///     是否为悬浮高亮状态.
        /// </param>
        /// <returns>
        ///     对应的曲线画笔.
        /// </returns>
        private Pen GetCurvePen(ChartCurveViewModel curve, bool isNearest)
        {
            (int Slot, bool Nearest) key = (curve.Slot, isNearest);
            if (curvePenCache.TryGetValue(key, out Pen? pen))
            {
                return pen;
            }

            pen = new Pen(curve.Brush, isNearest ? 2.8 : 2)
            {
                LineJoin = PenLineJoin.Round,
                LineCap = PenLineCap.Round
            };
            curvePenCache[key] = pen;
            return pen;
        }

        /// <summary>
        ///     清空全部渲染缓存, 包括 PCHIP 序列、几何、画笔、坐标轴图层与空提示排版缓存.
        /// </summary>
        private void ClearRenderCaches()
        {
            seriesCache.Clear();
            seriesCacheResult = null;
            geometryCache.Clear();
            geometryCacheResult = null;
            geometryCacheValid = false;
            curvePenCache.Clear();
            axisLayerCache = null;
            emptyOverlayTextPieces = null;
        }

        /// <summary>
        ///     按像素列对 PCHIP 分段曲线进行重采样并生成可绘制几何, 对数横轴下在首个正时间点前按初始值线性衔接.
        /// </summary>
        /// <param name="vm">
        ///     图表视图模型.
        /// </param>
        /// <param name="result">
        ///     模拟结果.
        /// </param>
        /// <param name="speciesId">
        ///     物种编号.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <param name="yMin">
        ///     纵轴显示下限.
        /// </param>
        /// <param name="yMax">
        ///     纵轴显示上限.
        /// </param>
        /// <returns>
        ///     曲线几何, 没有可绘制线段时返回 null.
        /// </returns>
        private StreamGeometry? BuildCurveGeometry
        (
            ChartViewModel vm,
            SimulationResult result,
            int speciesId,
            Rect plot,
            double xMin,
            double xMax,
            double yMin,
            double yMax
        )
        {
            List<PchipSeries> seriesList = GetPchipSeries(result, speciesId, vm.YScale, vm.XLog);
            if (seriesList.Count == 0)
            {
                return null;
            }

            StreamGeometry geometry = new StreamGeometry();
            bool hasFigure = false;
            using (StreamGeometryContext geometryContext = geometry.Open())
            {
                foreach (PchipSeries series in seriesList)
                {
                    double startTime = vm.XLog && series.InitialValue.HasValue ? 0 : series.FirstTime;
                    double pixelStart = MapX(startTime, plot, xMin, xMax);
                    double pixelEnd = MapX(series.LastTime, plot, xMin, xMax);
                    if (!double.IsFinite(pixelStart) || !double.IsFinite(pixelEnd))
                    {
                        continue;
                    }

                    if (pixelEnd < plot.Left - 1 || pixelStart > plot.Right + 1)
                    {
                        continue;
                    }

                    double clampedStart = Math.Max(plot.Left, pixelStart);
                    double clampedEnd = Math.Min(plot.Right, pixelEnd);
                    if (clampedEnd < clampedStart)
                    {
                        continue;
                    }

                    int steps = Math.Max(1, (int)Math.Ceiling(clampedEnd - clampedStart));
                    List<Point> points = new List<Point>(steps + 1);
                    for (int step = 0; step <= steps; step++)
                    {
                        double pixelX = clampedStart + (clampedEnd - clampedStart) * step / steps;
                        double time = InverseX(pixelX, plot, xMin, xMax);
                        double axisValue;
                        if (vm.XLog && series.InitialValue.HasValue && series.FirstTime > 0 && time < series.FirstTime)
                        {
                            double fraction = Math.Clamp(time / series.FirstTime, 0, 1);
                            axisValue = series.InitialValue.Value + (series.Y[0] - series.InitialValue.Value) * fraction;
                        }
                        else
                        {
                            double xValue = vm.XLog ? (time > 0 ? Math.Log10(time) : double.NaN) : time;
                            if (!double.IsFinite(xValue))
                            {
                                continue;
                            }

                            xValue = Math.Clamp(xValue, series.X[0], series.X[series.X.Length - 1]);
                            axisValue = series.Evaluate(xValue);
                        }

                        if (!double.IsFinite(axisValue))
                        {
                            continue;
                        }

                        double y = MapY(axisValue, plot, yMin, yMax);
                        if (!double.IsFinite(y))
                        {
                            continue;
                        }

                        points.Add(new Point(pixelX, y));
                    }

                    if (points.Count < 2)
                    {
                        continue;
                    }

                    geometryContext.BeginFigure(points[0], false);
                    for (int index = 1; index < points.Count; index++)
                    {
                        geometryContext.LineTo(points[index]);
                    }

                    geometryContext.EndFigure(false);
                    hasFigure = true;
                }
            }

            return hasFigure ? geometry : null;
        }

        /// <summary>
        ///     绘制悬浮或固定游标竖线及各曲线在游标时刻的浓度标记点.
        /// </summary>
        /// <param name="context">
        ///     绘图上下文.
        /// </param>
        /// <param name="vm">
        ///     图表视图模型.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <param name="yMin">
        ///     纵轴显示下限.
        /// </param>
        /// <param name="yMax">
        ///     纵轴显示上限.
        /// </param>
        private void DrawCursor(DrawingContext context, ChartViewModel vm, Rect plot, double xMin, double xMax, double yMin, double yMax)
        {
            if (!vm.CursorActive)
            {
                return;
            }

            double time = vm.CursorTime;
            if (time < xMin - 1e-12 || time > xMax + 1e-12)
            {
                return;
            }

            double x = MapX(time, plot, xMin, xMax);
            context.DrawLine(vm.IsPinned ? pinnedCursorPen : cursorPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            if (vm.IsPinned)
            {
                context.DrawEllipse(accentBrush, markerPen, new Point(x, plot.Top + 6), 4, 4);
            }

            EquilibriumSnapshot? snapshot = vm.CursorSnapshot;
            if (snapshot == null)
            {
                return;
            }

            using (context.PushClip(plot))
            {
                foreach (ChartCurveViewModel curve in vm.Curves)
                {
                    double concentration = snapshot.GetConcentration(curve.SpeciesId);
                    double axisValue = ChartViewModel.ToAxisValue(vm.YScale, concentration);
                    if (!double.IsFinite(axisValue))
                    {
                        continue;
                    }

                    double y = MapY(axisValue, plot, yMin, yMax);
                    if (!double.IsFinite(y))
                    {
                        continue;
                    }

                    bool isNearest = !vm.IsPinned && vm.NearestCurveSlot.HasValue && vm.NearestCurveSlot.Value == curve.Slot;
                    double radius = isNearest ? 5.0 : 3.2;
                    context.DrawEllipse(curve.Brush, markerPen, new Point(x, y), radius, radius);
                }
            }
        }

        /// <summary>
        ///     获取指定物种的 PCHIP 分段序列, 结果或坐标设置变化时先清空并按需构建缓存.
        /// </summary>
        /// <param name="result">
        ///     模拟结果.
        /// </param>
        /// <param name="speciesId">
        ///     物种编号.
        /// </param>
        /// <param name="scale">
        ///     纵轴刻度类型.
        /// </param>
        /// <param name="xLog">
        ///     横轴是否使用对数刻度.
        /// </param>
        /// <returns>
        ///     该物种的 PCHIP 分段序列列表.
        /// </returns>
        private List<PchipSeries> GetPchipSeries(SimulationResult result, int speciesId, ChartAxisScale scale, bool xLog)
        {
            if (!ReferenceEquals(seriesCacheResult, result) || seriesCacheScale != scale || seriesCacheXLog != xLog)
            {
                seriesCache.Clear();
                seriesCacheResult = result;
                seriesCacheScale = scale;
                seriesCacheXLog = xLog;
            }

            if (!seriesCache.TryGetValue(speciesId, out List<PchipSeries>? runs))
            {
                runs = BuildPchipSeries(result, speciesId, scale, xLog);
                seriesCache[speciesId] = runs;
            }

            return runs;
        }

        /// <summary>
        ///     从原始采样点构建按连续有效段落分割的 PCHIP 序列, 并记录对数横轴下零时刻初始值.
        /// </summary>
        /// <param name="result">
        ///     模拟结果.
        /// </param>
        /// <param name="speciesId">
        ///     物种编号.
        /// </param>
        /// <param name="scale">
        ///     纵轴刻度类型.
        /// </param>
        /// <param name="xLog">
        ///     横轴是否使用对数刻度.
        /// </param>
        /// <returns>
        ///     分段序列列表.
        /// </returns>
        private List<PchipSeries> BuildPchipSeries(SimulationResult result, int speciesId, ChartAxisScale scale, bool xLog)
        {
            List<PchipSeries> runs = new List<PchipSeries>();
            int speciesCount = result.SpeciesCount;
            ReadOnlySpan<double> times = result.Times.Span;
            ReadOnlySpan<double> concentrations = result.Concentrations.Span;
            List<double> xs = new List<double>();
            List<double> ys = new List<double>();
            double firstTime = 0;
            double lastTime = 0;
            bool initialCaptured = false;
            bool initialAttached = false;
            double? initialValue = null;
            double? runInitial = null;
            for (int sample = 0; sample < result.SampleCount; sample++)
            {
                double time = times[sample];
                double concentration = concentrations[sample * speciesCount + speciesId];
                double axisValue = ChartViewModel.ToAxisValue(scale, concentration);
                if (xLog && !(time > 0))
                {
                    if (!initialCaptured)
                    {
                        initialCaptured = true;
                        if (double.IsFinite(axisValue))
                        {
                            initialValue = axisValue;
                        }
                    }

                    FinishRun(runs, xs, ys, firstTime, lastTime, runInitial);
                    runInitial = null;
                    continue;
                }

                double xValue = xLog ? Math.Log10(time) : time;
                bool valid = double.IsFinite(xValue) && double.IsFinite(axisValue);
                if (!valid)
                {
                    FinishRun(runs, xs, ys, firstTime, lastTime, runInitial);
                    runInitial = null;
                    continue;
                }

                if (xs.Count == 0)
                {
                    firstTime = time;
                    if (initialValue.HasValue && !initialAttached)
                    {
                        runInitial = initialValue.Value;
                        initialAttached = true;
                    }
                }

                xs.Add(xValue);
                ys.Add(axisValue);
                lastTime = time;
            }

            FinishRun(runs, xs, ys, firstTime, lastTime, runInitial);
            return runs;
        }

        /// <summary>
        ///     结束当前连续采样段: 点数足够时尝试创建 PCHIP 序列并加入结果, 随后清空临时列表.
        /// </summary>
        /// <param name="runs">
        ///     输出序列列表.
        /// </param>
        /// <param name="xs">
        ///     当前段横坐标采样列表.
        /// </param>
        /// <param name="ys">
        ///     当前段纵坐标采样列表.
        /// </param>
        /// <param name="firstTime">
        ///     当前段首个时间值.
        /// </param>
        /// <param name="lastTime">
        ///     当前段最后时间值.
        /// </param>
        /// <param name="initialValue">
        ///     对数横轴下用于零点衔接的初始纵坐标, 可为 null.
        /// </param>
        private static void FinishRun(List<PchipSeries> runs, List<double> xs, List<double> ys, double firstTime, double lastTime, double? initialValue)
        {
            if (xs.Count >= 2)
            {
                PchipSeries? series = PchipSeries.Create(xs, ys, firstTime, lastTime, initialValue);
                if (series != null)
                {
                    runs.Add(series);
                }
            }

            xs.Clear();
            ys.Clear();
        }

        /// <summary>
        ///     把含 Unicode 上下标的文本拆分为排版片段, 缩小上下标字号并按基线偏移定位后追加到输出列表.
        /// </summary>
        /// <param name="output">
        ///     接收定位文本片段的列表.
        /// </param>
        /// <param name="text">
        ///     原始文本.
        /// </param>
        /// <param name="anchor">
        ///     对齐锚点坐标.
        /// </param>
        /// <param name="typeface">
        ///     字体.
        /// </param>
        /// <param name="fontSize">
        ///     基准字号.
        /// </param>
        /// <param name="brush">
        ///     文本画刷.
        /// </param>
        /// <param name="horizontal">
        ///     水平对齐方式.
        /// </param>
        /// <param name="vertical">
        ///     垂直对齐方式.
        /// </param>
        private static void AppendTextPieces
        (
            List<PositionedText> output,
            string? text,
            Point anchor,
            Typeface typeface,
            double fontSize,
            IBrush brush,
            HorizontalTextAlign horizontal,
            VerticalTextAlign vertical
        )
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            List<(string Text, int Kind)> segments = SplitRichSegments(text!);
            double normalHeight = fontSize * 1.35;
            double totalWidth = 0;
            List<(FormattedText Formatted, int Kind, double Width)> pieces = new List<(FormattedText, int, double)>(segments.Count);
            for (int index = 0; index < segments.Count; index++)
            {
                (string segmentText, int kind) = segments[index];
                double segmentSize = kind == 0 ? fontSize : Math.Max(6.5, fontSize * 0.68);
                FormattedText formatted = new FormattedText(segmentText, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, segmentSize, brush);
                double width = formatted.WidthIncludingTrailingWhitespace;
                totalWidth += width;
                pieces.Add((formatted, kind, width));
            }

            double x = anchor.X;
            double y = anchor.Y;
            if (horizontal == HorizontalTextAlign.Right)
            {
                x -= totalWidth;
            }
            else if (horizontal == HorizontalTextAlign.Center)
            {
                x -= totalWidth * 0.5;
            }

            if (vertical == VerticalTextAlign.Middle)
            {
                y -= normalHeight * 0.5;
            }
            else if (vertical == VerticalTextAlign.Bottom)
            {
                y -= normalHeight;
            }

            double cursor = x;
            for (int index = 0; index < pieces.Count; index++)
            {
                (FormattedText formatted, int kind, double width) = pieces[index];
                double offsetY = kind < 0 ? fontSize * 0.32 : kind > 0 ? -fontSize * 0.1 : 0;
                output.Add(new PositionedText(formatted, new Point(cursor, y + offsetY)));
                cursor += width;
            }
        }

        /// <summary>
        ///     把文本按普通字符、下标字符、上标字符切分为连续片段, 上下标数字与符号转换为对应 ASCII 字符.
        /// </summary>
        /// <param name="text">
        ///     原始文本.
        /// </param>
        /// <returns>
        ///     片段列表, 每项包含片段文本与类型 0 普通 / -1 下标 / 1 上标.
        /// </returns>
        private static List<(string Text, int Kind)> SplitRichSegments(string text)
        {
            List<(string Text, int Kind)> segments = new List<(string, int)>();
            int index = 0;
            while (index < text.Length)
            {
                int kind = ClassifyRichChar(text[index]);
                if (kind == 0)
                {
                    int start = index;
                    while (index < text.Length && ClassifyRichChar(text[index]) == 0)
                    {
                        index++;
                    }

                    segments.Add((text.Substring(start, index - start), 0));
                }
                else
                {
                    StringBuilder builder = new StringBuilder();
                    while (index < text.Length && ClassifyRichChar(text[index]) == kind)
                    {
                        builder.Append(ConvertRichChar(text[index]));
                        index++;
                    }

                    segments.Add((builder.ToString(), kind));
                }
            }

            return segments;
        }

        /// <summary>
        ///     判断字符属于普通字符、Unicode 下标还是 Unicode 上标.
        /// </summary>
        /// <param name="character">
        ///     待判断字符.
        /// </param>
        /// <returns>
        ///     0 普通字符, -1 下标字符, 1 上标字符.
        /// </returns>
        private static int ClassifyRichChar(char character)
        {
            if ((character >= '₀' && character <= '₉') || character == '₊' || character == '₋')
            {
                return -1;
            }

            if ((character >= '⁰' && character <= '⁹') || character == '⁺' || character == '⁻' ||
                character == '²' || character == '³' || character == '¹')
            {
                return 1;
            }

            return 0;
        }

        /// <summary>
        ///     把 Unicode 上下标字符转换为对应的 ASCII 数字或正负号.
        /// </summary>
        /// <param name="character">
        ///     待转换字符.
        /// </param>
        /// <returns>
        ///     对应的 ASCII 字符, 非上下标字符原样返回.
        /// </returns>
        private static char ConvertRichChar(char character)
        {
            return character switch
            {
                '₀' or '⁰' => '0',
                '₁' or '¹' => '1',
                '₂' or '²' => '2',
                '₃' or '³' => '3',
                '₄' or '⁴' => '4',
                '₅' or '⁵' => '5',
                '₆' or '⁶' => '6',
                '₇' or '⁷' => '7',
                '₈' or '⁸' => '8',
                '₉' or '⁹' => '9',
                '₊' or '⁺' => '+',
                '₋' or '⁻' => '-',
                _ => character
            };
        }

        /// <summary>
        ///     把时间值映射为绘图区内的横像素坐标, 对数横轴下先取对数并按有效下限钳制.
        /// </summary>
        /// <param name="time">
        ///     时间值.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <returns>
        ///     横像素坐标.
        /// </returns>
        private double MapX(double time, Rect plot, double xMin, double xMax)
        {
            ChartViewModel? vm = viewModel;
            if (!UseLogX(vm, xMin, xMax))
            {
                return plot.Left + (time - xMin) / (xMax - xMin) * plot.Width;
            }

            double floor = GetLogFloor(xMin, xMax);
            double logMin = Math.Log10(floor);
            double logMax = Math.Log10(xMax);
            double clamped = Math.Max(time, floor);
            double fraction = logMax > logMin ? (Math.Log10(clamped) - logMin) / (logMax - logMin) : 0;
            return plot.Left + fraction * plot.Width;
        }

        /// <summary>
        ///     把纵轴数值映射为绘图区内的纵像素坐标, 数值越大越靠上.
        /// </summary>
        /// <param name="axisValue">
        ///     纵轴数值.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="yMin">
        ///     纵轴显示下限.
        /// </param>
        /// <param name="yMax">
        ///     纵轴显示上限.
        /// </param>
        /// <returns>
        ///     纵像素坐标.
        /// </returns>
        private double MapY(double axisValue, Rect plot, double yMin, double yMax)
        {
            return plot.Bottom - (axisValue - yMin) / (yMax - yMin) * plot.Height;
        }

        /// <summary>
        ///     把横像素坐标反算为时间值, 对数横轴下执行以 10 为底的指数还原.
        /// </summary>
        /// <param name="pixelX">
        ///     横像素坐标.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <returns>
        ///     时间值.
        /// </returns>
        private double InverseX(double pixelX, Rect plot, double xMin, double xMax)
        {
            double ratio = Math.Clamp((pixelX - plot.Left) / plot.Width, 0, 1);
            ChartViewModel? vm = viewModel;
            if (!UseLogX(vm, xMin, xMax))
            {
                return xMin + ratio * (xMax - xMin);
            }

            double floor = GetLogFloor(xMin, xMax);
            double logMin = Math.Log10(floor);
            double logMax = Math.Log10(xMax);
            return Math.Pow(10, logMin + ratio * (logMax - logMin));
        }

        /// <summary>
        ///     把纵像素坐标反算为纵轴数值.
        /// </summary>
        /// <param name="pixelY">
        ///     纵像素坐标.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="yMin">
        ///     纵轴显示下限.
        /// </param>
        /// <param name="yMax">
        ///     纵轴显示上限.
        /// </param>
        /// <returns>
        ///     纵轴数值.
        /// </returns>
        private double InverseY(double pixelY, Rect plot, double yMin, double yMax)
        {
            double ratio = (plot.Bottom - pixelY) / plot.Height;
            return yMin + ratio * (yMax - yMin);
        }

        /// <summary>
        ///     判断当前视口是否应按对数横轴绘制: 已启用对数轴且正数有效区间非空.
        /// </summary>
        /// <param name="vm">
        ///     图表视图模型, 可为 null.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <returns>
        ///     是否使用对数横轴.
        /// </returns>
        private static bool UseLogX(ChartViewModel? vm, double xMin, double xMax)
        {
            if (vm == null || !vm.XLog || !(xMax > 1e-3))
            {
                return false;
            }

            double floor = GetLogFloor(xMin, xMax);
            return floor > 0 && floor < xMax;
        }

        /// <summary>
        ///     计算对数横轴允许的最小正时间下限, 用于避免对 0 或负数取对数.
        /// </summary>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <returns>
        ///     对数横轴下限.
        /// </returns>
        private static double GetLogFloor(double xMin, double xMax)
        {
            return xMin > 0 ? Math.Max(xMin, 1e-300) : 1e-3;
        }

        /// <summary>
        ///     在悬浮时间处求各曲线纵坐标, 返回与指针纵坐标距离最近且存在有效值的曲线槽位.
        /// </summary>
        /// <param name="vm">
        ///     图表视图模型.
        /// </param>
        /// <param name="time">
        ///     悬浮时间值.
        /// </param>
        /// <param name="pointerY">
        ///     指针纵像素坐标.
        /// </param>
        /// <param name="plot">
        ///     绘图区矩形.
        /// </param>
        /// <param name="xMin">
        ///     横轴显示下限.
        /// </param>
        /// <param name="xMax">
        ///     横轴显示上限.
        /// </param>
        /// <param name="yMin">
        ///     纵轴显示下限.
        /// </param>
        /// <param name="yMax">
        ///     纵轴显示上限.
        /// </param>
        /// <returns>
        ///     最近曲线的槽位, 无有效曲线时返回 null.
        /// </returns>
        private int? FindNearestCurve(ChartViewModel vm, double time, double pointerY, Rect plot, double xMin, double xMax, double yMin, double yMax)
        {
            SimulationResult? result = vm.Result;
            if (result == null || result.SampleCount == 0)
            {
                return null;
            }

            int? nearest = null;
            double bestDistance = double.PositiveInfinity;
            foreach (ChartCurveViewModel curve in vm.Curves)
            {
                List<PchipSeries> seriesList = GetPchipSeries(result, curve.SpeciesId, vm.YScale, vm.XLog);
                if (seriesList.Count == 0)
                {
                    continue;
                }

                double xValue = vm.XLog ? (time > 0 ? Math.Log10(time) : double.NaN) : time;
                if (!double.IsFinite(xValue))
                {
                    continue;
                }

                double? axisValue = null;
                foreach (PchipSeries series in seriesList)
                {
                    if (xValue >= series.X[0] - 1e-12 && xValue <= series.X[series.X.Length - 1] + 1e-12)
                    {
                        axisValue = series.Evaluate(xValue);
                        break;
                    }
                }

                if (!axisValue.HasValue || !double.IsFinite(axisValue.Value))
                {
                    continue;
                }

                double y = MapY(axisValue.Value, plot, yMin, yMax);
                double distance = Math.Abs(y - pointerY);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    nearest = curve.Slot;
                }
            }

            return nearest;
        }

        /// <inheritdoc />
        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            ChartViewModel? vm = viewModel;
            if (vm == null)
            {
                return;
            }

            Focus();
            Rect plot = GetPlotRect();
            Point position = e.GetPosition(this);
            PointerPoint point = e.GetCurrentPoint(this);
            if (!plot.Contains(position))
            {
                return;
            }

            vm.GetViewRange(out double xMin, out double xMax, out double yMin, out double yMax);
            if (point.Properties.IsRightButtonPressed)
            {
                draggingPan = true;
                lastPoint = position;
                e.Pointer.Capture(this);
                e.Handled = true;
                return;
            }

            if (!point.Properties.IsLeftButtonPressed)
            {
                return;
            }

            if (e.ClickCount == 2)
            {
                vm.Unpin();
                vm.ResetViewport();
                e.Handled = true;
                return;
            }

            double time = InverseX(position.X, plot, xMin, xMax);
            draggingPin = true;
            lastPoint = position;
            e.Pointer.Capture(this);
            if (vm.IsPinned)
            {
                vm.UpdatePinnedTime(time);
            }
            else
            {
                vm.PinAt(time);
            }

            e.Handled = true;
        }

        /// <inheritdoc />
        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            ChartViewModel? vm = viewModel;
            if (vm == null)
            {
                return;
            }

            Rect plot = GetPlotRect();
            Point position = e.GetPosition(this);
            vm.GetViewRange(out double xMin, out double xMax, out double yMin, out double yMax);
            if (draggingPan)
            {
                double deltaX = position.X - lastPoint.X;
                double deltaY = position.Y - lastPoint.Y;
                lastPoint = position;
                double xSpan = xMax - xMin;
                double ySpan = yMax - yMin;
                vm.PanXBy(-deltaX / plot.Width * xSpan);
                vm.PanYBy(deltaY / plot.Height * ySpan);
                e.Handled = true;
                return;
            }

            bool inside = plot.Contains(position);
            if (draggingPin)
            {
                if (inside)
                {
                    double time = InverseX(position.X, plot, xMin, xMax);
                    vm.UpdatePinnedTime(time);
                }

                e.Handled = true;
                return;
            }

            if (!inside)
            {
                vm.ClearHover();
                return;
            }

            double hoverTime = InverseX(position.X, plot, xMin, xMax);
            int? nearest = FindNearestCurve(vm, hoverTime, position.Y, plot, xMin, xMax, yMin, yMax);
            vm.UpdateHover(hoverTime, nearest);
        }

        /// <inheritdoc />
        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (draggingPan || draggingPin)
            {
                draggingPan = false;
                draggingPin = false;
                e.Pointer.Capture(null);
                e.Handled = true;
            }
        }

        /// <inheritdoc />
        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            if (!draggingPan && !draggingPin)
            {
                viewModel?.ClearHover();
            }
        }

        /// <inheritdoc />
        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            ChartViewModel? vm = viewModel;
            if (vm == null || e.Delta.Y == 0)
            {
                return;
            }

            Rect plot = GetPlotRect();
            Point position = e.GetPosition(this);
            if (!plot.Contains(position))
            {
                return;
            }

            vm.GetViewRange(out double xMin, out double xMax, out double yMin, out double yMax);
            double factor = e.Delta.Y > 0 ? 0.85 : 1.0 / 0.85;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                double anchorValue = InverseY(position.Y, plot, yMin, yMax);
                vm.ZoomYAt(anchorValue, factor);
            }
            else
            {
                double anchorTime = InverseX(position.X, plot, xMin, xMax);
                vm.ZoomXAt(anchorTime, factor);
            }

            e.Handled = true;
        }

        /// <inheritdoc />
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Escape)
            {
                viewModel?.Unpin();
                e.Handled = true;
            }
        }

        /// <summary>
        ///     文本片段的水平对齐方式.
        /// </summary>
        private enum HorizontalTextAlign
        {
            /// <summary>
            ///     左对齐.
            /// </summary>
            Left,

            /// <summary>
            ///     居中对齐.
            /// </summary>
            Center,

            /// <summary>
            ///     右对齐.
            /// </summary>
            Right
        }

        /// <summary>
        ///     文本片段的垂直对齐方式.
        /// </summary>
        private enum VerticalTextAlign
        {
            /// <summary>
            ///     顶部对齐.
            /// </summary>
            Top,

            /// <summary>
            ///     垂直居中.
            /// </summary>
            Middle,

            /// <summary>
            ///     底部对齐.
            /// </summary>
            Bottom
        }

        /// <summary>
        ///     已排版并定位的单段文本.
        /// </summary>
        private readonly struct PositionedText
        {
            /// <summary>
            ///     构造定位文本片段.
            /// </summary>
            /// <param name="formatted">
            ///     已格式化的文本.
            /// </param>
            /// <param name="position">
            ///     绘制左上角坐标.
            /// </param>
            internal PositionedText(FormattedText formatted, Point position)
            {
                Formatted = formatted;
                Position = position;
            }

            /// <summary>
            ///     已格式化的文本.
            /// </summary>
            internal FormattedText Formatted { get; }

            /// <summary>
            ///     绘制左上角坐标.
            /// </summary>
            internal Point Position { get; }
        }

        /// <summary>
        ///     网格线段.
        /// </summary>
        private readonly struct LineSegment
        {
            /// <summary>
            ///     构造线段.
            /// </summary>
            /// <param name="start">
            ///     起点.
            /// </param>
            /// <param name="end">
            ///     终点.
            /// </param>
            internal LineSegment(Point start, Point end)
            {
                Start = start;
                End = end;
            }

            /// <summary>
            ///     线段起点.
            /// </summary>
            internal Point Start { get; }

            /// <summary>
            ///     线段终点.
            /// </summary>
            internal Point End { get; }
        }

        /// <summary>
        ///     坐标轴图层缓存: 记录生成时的视口与刻度条件, 以及网格线段与刻度文本.
        /// </summary>
        private sealed class AxisLayerCache
        {
            /// <summary>
            ///     构造坐标轴图层缓存.
            /// </summary>
            /// <param name="plot">
            ///     绘图区矩形.
            /// </param>
            /// <param name="xMin">
            ///     横轴显示下限.
            /// </param>
            /// <param name="xMax">
            ///     横轴显示上限.
            /// </param>
            /// <param name="yMin">
            ///     纵轴显示下限.
            /// </param>
            /// <param name="yMax">
            ///     纵轴显示上限.
            /// </param>
            /// <param name="scale">
            ///     纵轴刻度类型.
            /// </param>
            /// <param name="xLog">
            ///     横轴是否使用对数刻度.
            /// </param>
            internal AxisLayerCache(Rect plot, double xMin, double xMax, double yMin, double yMax, ChartAxisScale scale, bool xLog)
            {
                Plot = plot;
                XMin = xMin;
                XMax = xMax;
                YMin = yMin;
                YMax = yMax;
                Scale = scale;
                XLog = xLog;
            }

            /// <summary>
            ///     生成缓存时的绘图区矩形.
            /// </summary>
            internal Rect Plot { get; }

            /// <summary>
            ///     生成缓存时的横轴显示下限.
            /// </summary>
            internal double XMin { get; }

            /// <summary>
            ///     生成缓存时的横轴显示上限.
            /// </summary>
            internal double XMax { get; }

            /// <summary>
            ///     生成缓存时的纵轴显示下限.
            /// </summary>
            internal double YMin { get; }

            /// <summary>
            ///     生成缓存时的纵轴显示上限.
            /// </summary>
            internal double YMax { get; }

            /// <summary>
            ///     生成缓存时的纵轴刻度类型.
            /// </summary>
            internal ChartAxisScale Scale { get; }

            /// <summary>
            ///     生成缓存时是否使用对数横轴.
            /// </summary>
            internal bool XLog { get; }

            /// <summary>
            ///     网格线段列表.
            /// </summary>
            internal List<LineSegment> Lines { get; } = new List<LineSegment>();

            /// <summary>
            ///     刻度与轴标题文本片段列表.
            /// </summary>
            internal List<PositionedText> Texts { get; } = new List<PositionedText>();

            /// <summary>
            ///     判断缓存是否与给定绘图区、视口范围及坐标设置匹配.
            /// </summary>
            /// <param name="plot">
            ///     当前绘图区矩形.
            /// </param>
            /// <param name="xMin">
            ///     当前横轴显示下限.
            /// </param>
            /// <param name="xMax">
            ///     当前横轴显示上限.
            /// </param>
            /// <param name="yMin">
            ///     当前纵轴显示下限.
            /// </param>
            /// <param name="yMax">
            ///     当前纵轴显示上限.
            /// </param>
            /// <param name="scale">
            ///     当前纵轴刻度类型.
            /// </param>
            /// <param name="xLog">
            ///     当前是否使用对数横轴.
            /// </param>
            /// <returns>
            ///     是否匹配.
            /// </returns>
            internal bool Matches(Rect plot, double xMin, double xMax, double yMin, double yMax, ChartAxisScale scale, bool xLog)
            {
                return Plot == plot &&
                    XMin == xMin &&
                    XMax == xMax &&
                    YMin == yMin &&
                    YMax == yMax &&
                    Scale == scale &&
                    XLog == xLog;
            }
        }

        /// <summary>
        ///     一段连续采样点的 PCHIP 保形分段三次插值数据.
        /// </summary>
        private sealed class PchipSeries
        {
            /// <summary>
            ///     构造 PCHIP 序列.
            /// </summary>
            /// <param name="x">
            ///     横坐标数组.
            /// </param>
            /// <param name="y">
            ///     纵坐标数组.
            /// </param>
            /// <param name="slopes">
            ///     各节点处的导数数组.
            /// </param>
            /// <param name="firstTime">
            ///     首个采样时间.
            /// </param>
            /// <param name="lastTime">
            ///     最后采样时间.
            /// </param>
            /// <param name="initialValue">
            ///     对数横轴下的初始纵坐标, 可为 null.
            /// </param>
            private PchipSeries(double[] x, double[] y, double[] slopes, double firstTime, double lastTime, double? initialValue)
            {
                X = x;
                Y = y;
                Slopes = slopes;
                FirstTime = firstTime;
                LastTime = lastTime;
                InitialValue = initialValue;
            }

            /// <summary>
            ///     横坐标采样数组.
            /// </summary>
            internal double[] X { get; }

            /// <summary>
            ///     纵坐标采样数组.
            /// </summary>
            internal double[] Y { get; }

            /// <summary>
            ///     各节点处的导数数组.
            /// </summary>
            internal double[] Slopes { get; }

            /// <summary>
            ///     首个采样时间.
            /// </summary>
            internal double FirstTime { get; }

            /// <summary>
            ///     最后采样时间.
            /// </summary>
            internal double LastTime { get; }

            /// <summary>
            ///     对数横轴下的初始纵坐标, 可为 null.
            /// </summary>
            internal double? InitialValue { get; }

            /// <summary>
            ///     根据采样点计算 PCHIP 导数并创建序列, 采样点不足、横坐标非递增或点数不足时返回 null.
            /// </summary>
            /// <param name="xs">
            ///     横坐标采样列表.
            /// </param>
            /// <param name="ys">
            ///     纵坐标采样列表.
            /// </param>
            /// <param name="firstTime">
            ///     首个采样时间.
            /// </param>
            /// <param name="lastTime">
            ///     最后采样时间.
            /// </param>
            /// <param name="initialValue">
            ///     对数横轴下的初始纵坐标, 可为 null.
            /// </param>
            /// <returns>
            ///     创建成功的序列, 失败时返回 null.
            /// </returns>
            internal static PchipSeries? Create(List<double> xs, List<double> ys, double firstTime, double lastTime, double? initialValue)
            {
                int count = xs.Count;
                double[] x = xs.ToArray();
                double[] y = ys.ToArray();
                double[] slopes = new double[count];
                double[] h = new double[count - 1];
                double[] d = new double[count - 1];
                for (int index = 0; index < count - 1; index++)
                {
                    h[index] = x[index + 1] - x[index];
                    if (!(h[index] > 0))
                    {
                        return null;
                    }

                    d[index] = (y[index + 1] - y[index]) / h[index];
                }

                if (count == 2)
                {
                    slopes[0] = d[0];
                    slopes[1] = d[0];
                    return new PchipSeries(x, y, slopes, firstTime, lastTime, initialValue);
                }

                for (int index = 1; index < count - 1; index++)
                {
                    if (d[index - 1] * d[index] <= 0)
                    {
                        slopes[index] = 0;
                    }
                    else
                    {
                        double w1 = 2 * h[index] + h[index - 1];
                        double w2 = h[index] + 2 * h[index - 1];
                        slopes[index] = (w1 + w2) / (w1 / d[index - 1] + w2 / d[index]);
                    }
                }

                slopes[0] = EndpointSlope(h[0], h[1], d[0], d[1]);
                slopes[count - 1] = EndpointSlope(h[count - 2], h[count - 3], d[count - 2], d[count - 3]);
                return new PchipSeries(x, y, slopes, firstTime, lastTime, initialValue);
            }

            /// <summary>
            ///     在给定横坐标处求值, 超出范围时返回端点值, 区间内使用三次 Hermite 基函数插值.
            /// </summary>
            /// <param name="xValue">
            ///     横坐标值.
            /// </param>
            /// <returns>
            ///     插值结果, 无采样点时返回 NaN.
            /// </returns>
            internal double Evaluate(double xValue)
            {
                int count = X.Length;
                if (count == 0)
                {
                    return double.NaN;
                }

                if (xValue <= X[0])
                {
                    return Y[0];
                }

                if (xValue >= X[count - 1])
                {
                    return Y[count - 1];
                }

                int low = 0;
                int high = count - 1;
                while (high - low > 1)
                {
                    int middle = (low + high) / 2;
                    if (X[middle] <= xValue)
                    {
                        low = middle;
                    }
                    else
                    {
                        high = middle;
                    }
                }

                double h = X[high] - X[low];
                if (!(h > 0))
                {
                    return Y[low];
                }

                double t = (xValue - X[low]) / h;
                double t2 = t * t;
                double t3 = t2 * t;
                double h00 = 2 * t3 - 3 * t2 + 1;
                double h10 = t3 - 2 * t2 + t;
                double h01 = -2 * t3 + 3 * t2;
                double h11 = t3 - t2;
                return h00 * Y[low] + h10 * h * Slopes[low] + h01 * Y[high] + h11 * h * Slopes[high];
            }

            /// <summary>
            ///     计算 PCHIP 单侧端点导数并施加保形钳制, 避免端点附近过冲.
            /// </summary>
            /// <param name="h0">
            ///     端点相邻区间步长.
            /// </param>
            /// <param name="h1">
            ///     端点次相邻区间步长.
            /// </param>
            /// <param name="d0">
            ///     端点相邻区间差商.
            /// </param>
            /// <param name="d1">
            ///     端点次相邻区间差商.
            /// </param>
            /// <returns>
            ///     端点导数.
            /// </returns>
            private static double EndpointSlope(double h0, double h1, double d0, double d1)
            {
                double slope = ((2 * h0 + h1) * d0 - h0 * d1) / (h0 + h1);
                if (Math.Sign(slope) != Math.Sign(d0))
                {
                    return 0;
                }

                if (Math.Sign(d0) != Math.Sign(d1) && Math.Abs(slope) > 3 * Math.Abs(d0))
                {
                    return 3 * d0;
                }

                return slope;
            }
        }
    }
}
