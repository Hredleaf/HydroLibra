using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using HydroLibra.Controls;
using HydroLibra.Models;

namespace HydroLibra.Views
{
    /// <summary>
    ///     几何线条烧杯配图: 液面高度随体积平滑变化, 沉淀颗粒淡入, 滴加时播放短促水滴动画.
    /// </summary>
    public sealed class BeakerView : Control
    {
        /// <summary>
        ///     体积属性, 单位 L.
        /// </summary>
        public static readonly StyledProperty<double> VolumeLitersProperty =
            AvaloniaProperty.Register<BeakerView, double>(nameof(VolumeLiters));

        /// <summary>
        ///     是否存在沉淀.
        /// </summary>
        public static readonly StyledProperty<bool> HasPrecipitateProperty =
            AvaloniaProperty.Register<BeakerView, bool>(nameof(HasPrecipitate));

        /// <summary>
        ///     滴加脉冲计数.
        /// </summary>
        public static readonly StyledProperty<int> DosePulseProperty =
            AvaloniaProperty.Register<BeakerView, int>(nameof(DosePulse));

        /// <summary>
        ///     溶液颜色.
        /// </summary>
        public static readonly StyledProperty<Color> SolutionColorProperty =
            AvaloniaProperty.Register<BeakerView, Color>(nameof(SolutionColor), Color.Parse("#DDF3FF"));

        /// <summary>
        ///     沉淀颜色层.
        /// </summary>
        public static readonly StyledProperty<IReadOnlyList<PrecipitateLayer>?> PrecipitateLayersProperty =
            AvaloniaProperty.Register<BeakerView, IReadOnlyList<PrecipitateLayer>?>(nameof(PrecipitateLayers));

        // 动画驱动定时器与计时器, 用于液面、沉淀与水滴补间.
        private readonly DispatcherTimer animationTimer;
        private readonly Stopwatch animationWatch = new Stopwatch();

        // 液面高度比例及其过渡动画状态.
        private double liquidRatio = 0.1;
        private double levelFrom;
        private double levelTo;
        private double levelElapsed;
        private bool levelAnimating;

        // 沉淀淡入进度及其过渡动画状态.
        private double precipProgress;
        private double precipFrom;
        private double precipTo;
        private double precipElapsed;
        private bool precipAnimating;

        // 水滴下落动画已流逝时间与运行标记.
        private double dropElapsed = 1;
        private bool dropAnimating;

        // 主题画刷 / 画笔与一次加载标记.
        private IBrush cupBrush = Brushes.SteelBlue;
        private IBrush dropBrush = Brushes.DeepSkyBlue;
        private bool brushesLoaded;
        private double lastTickSeconds;
        private static readonly IBrush SeparatorBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255));
        private readonly Dictionary<Color, IBrush> layerBrushes = new Dictionary<Color, IBrush>();

        // 烧杯轮廓与内腔几何缓存, 以及按 96 x 120 基准尺寸缩放后的布局参数.
        private StreamGeometry? interiorGeometry;
        private StreamGeometry? cupGeometry;
        private double cachedWidth = -1;
        private double cachedHeight = -1;
        private double scaleX = 1;
        private double scaleY = 1;
        private double topY = 16;
        private double bottomY = 104;
        private double innerLeft = 21;
        private double innerRight = 75;

        // 溶液填充画刷与液面高光画笔缓存.
        private IBrush liquidFillBrush = Brushes.White;
        private Color liquidFillColor;
        private bool hasLiquidFill;
        private IBrush surfaceBrush = Brushes.White;
        private Color surfaceBrushColor;
        private bool hasSurfaceBrush;
        private Pen surfacePen = new Pen(Brushes.White, 1.6);
        private double surfacePenScale = -1;

        // 杯壁、刻度线与沉淀分层分隔线画笔.
        private Pen cupPen = new Pen(Brushes.SteelBlue, 1.8);
        private Pen tickPen = new Pen(Brushes.SteelBlue, 1.2);
        private Pen separatorPen = new Pen(SeparatorBrush, 0.8);

        /// <summary>
        ///     构造烧杯配图.
        /// </summary>
        public BeakerView()
        {
            Width = 96;
            Height = 120;
            IsHitTestVisible = false;
            ClipToBounds = false;
            animationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            animationTimer.Tick += (_, _) => OnAnimationTick();
        }

        /// <summary>
        ///     静态构造函数: 注册全部样式属性变更对渲染的影响.
        /// </summary>
        static BeakerView()
        {
            AffectsRender<BeakerView>(VolumeLitersProperty, HasPrecipitateProperty, DosePulseProperty, SolutionColorProperty, PrecipitateLayersProperty);
        }

        /// <summary>
        ///     溶液颜色.
        /// </summary>
        public Color SolutionColor
        {
            get => GetValue(SolutionColorProperty);
            set => SetValue(SolutionColorProperty, value);
        }

        /// <summary>
        ///     沉淀颜色层.
        /// </summary>
        public IReadOnlyList<PrecipitateLayer>? PrecipitateLayers
        {
            get => GetValue(PrecipitateLayersProperty);
            set => SetValue(PrecipitateLayersProperty, value);
        }

        /// <summary>
        ///     体积, 单位 L.
        /// </summary>
        public double VolumeLiters
        {
            get => GetValue(VolumeLitersProperty);
            set => SetValue(VolumeLitersProperty, value);
        }

        /// <summary>
        ///     是否存在沉淀.
        /// </summary>
        public bool HasPrecipitate
        {
            get => GetValue(HasPrecipitateProperty);
            set => SetValue(HasPrecipitateProperty, value);
        }

        /// <summary>
        ///     滴加脉冲计数.
        /// </summary>
        public int DosePulse
        {
            get => GetValue(DosePulseProperty);
            set => SetValue(DosePulseProperty, value);
        }

        /// <inheritdoc />
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == VolumeLitersProperty)
            {
                double target = ComputeRatio(VolumeLiters);
                StartLevelAnimation(target);
            }
            else if (change.Property == HasPrecipitateProperty)
            {
                StartPrecipAnimation(HasPrecipitate ? 1 : 0);
            }
            else if (change.Property == PrecipitateLayersProperty)
            {
                bool hasLayers = PrecipitateLayers != null && PrecipitateLayers.Count > 0;
                StartPrecipAnimation(hasLayers ? 1 : 0);
                InvalidateVisual();
            }
            else if (change.Property == SolutionColorProperty)
            {
                InvalidateVisual();
            }
            else if (change.Property == DosePulseProperty)
            {
                dropElapsed = 0;
                dropAnimating = true;
                EnsureTimer();
                InvalidateVisual();
            }
        }

        /// <inheritdoc />
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            LoadBrushes();
            double target = ComputeRatio(VolumeLiters);
            liquidRatio = target;
            levelTo = target;
            bool hasLayers = PrecipitateLayers != null && PrecipitateLayers.Count > 0;
            precipProgress = HasPrecipitate || hasLayers ? 1 : 0;
            precipTo = precipProgress;
            InvalidateVisual();
        }

        /// <inheritdoc />
        public override void Render(DrawingContext context)
        {
            base.Render(context);
            LoadBrushes();
            double width = Bounds.Width > 0 ? Bounds.Width : 96;
            double height = Bounds.Height > 0 ? Bounds.Height : 120;
            if (width <= 4 || height <= 4)
            {
                return;
            }

            EnsureLayout(width, height);
            EnsureColorBrushes();
            double liquidTop = bottomY - liquidRatio * (bottomY - topY);

            // 在烧杯内腔裁剪区域内绘制溶液与按重量占比堆叠的沉淀层.
            using (context.PushGeometryClip(interiorGeometry!))
            {
                Rect liquidRect = new Rect(innerLeft, liquidTop, innerRight - innerLeft, Math.Max(0, bottomY - liquidTop));
                context.DrawRectangle(liquidFillBrush, null, liquidRect);
                context.DrawLine(surfacePen, new Point(innerLeft, liquidTop), new Point(innerRight, liquidTop));

                if (precipProgress > 0.01 && PrecipitateLayers is { Count: > 0 } layers)
                {
                    double totalWeight = 0;
                    for (int index = 0; index < layers.Count; index++)
                    {
                        totalWeight += Math.Max(0, layers[index].Weight);
                    }

                    if (totalWeight > 1e-12)
                    {
                        double layerThickness = Math.Min(24.0, 3.5 + 18.0 * (1.0 - Math.Exp(-totalWeight * 1.8)));
                        double totalHeight = layerThickness * scaleY * Math.Clamp(precipProgress, 0, 1);
                        double cursorY = bottomY;
                        for (int index = 0; index < layers.Count; index++)
                        {
                            PrecipitateLayer layer = layers[index];
                            double share = Math.Max(0, layer.Weight) / totalWeight;
                            double bandHeight = totalHeight * share;
                            if (bandHeight <= 0.05)
                            {
                                continue;
                            }

                            Rect band = new Rect(innerLeft, cursorY - bandHeight, innerRight - innerLeft, bandHeight);
                            context.DrawRectangle(GetLayerBrush(layer.Color), null, band);
                            if (index < layers.Count - 1)
                            {
                                context.DrawLine(separatorPen, new Point(innerLeft, cursorY - bandHeight), new Point(innerRight, cursorY - bandHeight));
                            }

                            cursorY -= bandHeight;
                        }
                    }
                }
            }

            context.DrawGeometry(null, cupPen, cupGeometry!);
            for (int index = 0; index < 4; index++)
            {
                double tickY = (34 + index * 18) * scaleY;
                double tickLength = (index % 2 == 0 ? 7 : 4.5) * scaleX;
                context.DrawLine(tickPen, new Point(24 * scaleX, tickY), new Point((24 * scaleX) + tickLength, tickY));
            }

            // 滴加水滴: 按缓入方式下落并在末段淡出.
            if (dropAnimating)
            {
                double progress = Math.Clamp(dropElapsed / 0.28, 0, 1);
                double fallProgress = Math.Clamp(progress / 0.72, 0, 1);
                double startY = -4 * scaleY;
                double endY = liquidTop - 4 * scaleY;
                double dropY = startY + (endY - startY) * (1 - (1 - fallProgress) * (1 - fallProgress));
                double opacity = progress < 0.8 ? 1 : Math.Clamp(1 - (progress - 0.8) / 0.2, 0, 1);
                double radius = 3.4 * (scaleX + scaleY) * 0.5;
                using (context.PushOpacity(opacity))
                {
                    context.DrawEllipse(dropBrush, null, new Point(48 * scaleX, dropY), radius, radius * 1.25);
                }
            }
        }

        /// <summary>
        ///     按当前尺寸重建烧杯内腔与杯壁几何缓存并刷新缩放后的画笔, 尺寸未变时直接复用.
        /// </summary>
        /// <param name="width">
        ///     控件实际宽度.
        /// </param>
        /// <param name="height">
        ///     控件实际高度.
        /// </param>
        private void EnsureLayout(double width, double height)
        {
            if (interiorGeometry != null && Math.Abs(width - cachedWidth) < 0.01 && Math.Abs(height - cachedHeight) < 0.01)
            {
                return;
            }

            cachedWidth = width;
            cachedHeight = height;
            scaleX = width / 96.0;
            scaleY = height / 120.0;
            topY = 16 * scaleY;
            bottomY = 104 * scaleY;
            innerLeft = 21 * scaleX;
            innerRight = 75 * scaleX;

            StreamGeometry interior = new StreamGeometry();
            using (StreamGeometryContext geometryContext = interior.Open())
            {
                geometryContext.BeginFigure(new Point(innerLeft, 14 * scaleY), true);
                geometryContext.LineTo(new Point(innerLeft, 94 * scaleY));
                geometryContext.QuadraticBezierTo(new Point(innerLeft, bottomY), new Point(31 * scaleX, bottomY));
                geometryContext.LineTo(new Point(65 * scaleX, bottomY));
                geometryContext.QuadraticBezierTo(new Point(innerRight, bottomY), new Point(innerRight, 94 * scaleY));
                geometryContext.LineTo(new Point(innerRight, 14 * scaleY));
                geometryContext.EndFigure(true);
            }

            interiorGeometry = interior;

            StreamGeometry cup = new StreamGeometry();
            using (StreamGeometryContext geometryContext = cup.Open())
            {
                geometryContext.BeginFigure(new Point(15 * scaleX, 12 * scaleY), false);
                geometryContext.LineTo(new Point(19 * scaleX, 12 * scaleY));
                geometryContext.LineTo(new Point(19 * scaleX, 94 * scaleY));
                geometryContext.QuadraticBezierTo(new Point(19 * scaleX, 106 * scaleY), new Point(31 * scaleX, 106 * scaleY));
                geometryContext.LineTo(new Point(65 * scaleX, 106 * scaleY));
                geometryContext.QuadraticBezierTo(new Point(77 * scaleX, 106 * scaleY), new Point(77 * scaleX, 94 * scaleY));
                geometryContext.LineTo(new Point(77 * scaleX, 12 * scaleY));
                geometryContext.LineTo(new Point(81 * scaleX, 12 * scaleY));
                geometryContext.EndFigure(false);
            }

            cupGeometry = cup;
            cupPen = new Pen(cupBrush, 1.8)
            {
                LineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round
            };
            tickPen = new Pen(cupBrush, 1.2)
            {
                LineCap = PenLineCap.Round
            };
            separatorPen = new Pen(SeparatorBrush, 0.8 * scaleY);
            surfacePenScale = -1;
        }

        /// <summary>
        ///     根据当前溶液颜色按需重建填充画刷、提亮后的液面画刷与液面画笔缓存.
        /// </summary>
        private void EnsureColorBrushes()
        {
            Color liquidColor = SolutionColor;
            if (!hasLiquidFill || liquidFillColor != liquidColor)
            {
                hasLiquidFill = true;
                liquidFillColor = liquidColor;
                liquidFillBrush = new SolidColorBrush(liquidColor);
            }

            Color surfaceColor = Lighten(liquidColor, 0.28);
            if (!hasSurfaceBrush || surfaceBrushColor != surfaceColor)
            {
                hasSurfaceBrush = true;
                surfaceBrushColor = surfaceColor;
                surfaceBrush = new SolidColorBrush(surfaceColor);
                surfacePenScale = -1;
            }

            if (Math.Abs(surfacePenScale - scaleY) > 1e-6 || surfacePen.Brush != surfaceBrush)
            {
                surfacePenScale = scaleY;
                surfacePen = new Pen(surfaceBrush, 1.6 * scaleY)
                {
                    LineCap = PenLineCap.Round
                };
            }
        }

        /// <summary>
        ///     获取指定颜色的沉淀层画刷, 按颜色缓存避免重复创建.
        /// </summary>
        /// <param name="color">
        ///     沉淀层颜色.
        /// </param>
        /// <returns>
        ///     对应的纯色画刷.
        /// </returns>
        private IBrush GetLayerBrush(Color color)
        {
            if (!layerBrushes.TryGetValue(color, out IBrush? brush))
            {
                brush = new SolidColorBrush(color);
                layerBrushes[color] = brush;
            }

            return brush;
        }

        /// <summary>
        ///     按给定比例向白色混合以提亮颜色.
        /// </summary>
        /// <param name="color">
        ///     原始颜色.
        /// </param>
        /// <param name="amount">
        ///     提亮比例, 范围 0 到 1.
        /// </param>
        /// <returns>
        ///     提亮后的颜色.
        /// </returns>
        private static Color Lighten(Color color, double amount)
        {
            double t = Math.Clamp(amount, 0, 1);
            return Color.FromRgb
            (
                (byte)Math.Round(color.R + (255 - color.R) * t),
                (byte)Math.Round(color.G + (255 - color.G) * t),
                (byte)Math.Round(color.B + (255 - color.B) * t)
            );
        }

        /// <inheritdoc />
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            animationTimer.Stop();
            levelAnimating = false;
            precipAnimating = false;
            dropAnimating = false;
        }

        /// <summary>
        ///     把体积换算为液面高度比例, 限制在 0.1 到 0.9 之间, 非法值回退为 0.1.
        /// </summary>
        /// <param name="volumeLiters">
        ///     体积, 单位 L.
        /// </param>
        /// <returns>
        ///     液面高度比例.
        /// </returns>
        private static double ComputeRatio(double volumeLiters)
        {
            if (!double.IsFinite(volumeLiters) || volumeLiters <= 0)
            {
                return 0.1;
            }

            return Math.Clamp(volumeLiters / 2.0, 0.1, 0.9);
        }

        /// <summary>
        ///     启动液面高度过渡动画, 目标与当前值接近且未在动画中时跳过.
        /// </summary>
        /// <param name="target">
        ///     目标液面高度比例.
        /// </param>
        private void StartLevelAnimation(double target)
        {
            if (Math.Abs(target - liquidRatio) < 1e-4 && !levelAnimating)
            {
                return;
            }

            levelFrom = liquidRatio;
            levelTo = target;
            levelElapsed = 0;
            levelAnimating = true;
            EnsureTimer();
        }

        /// <summary>
        ///     启动沉淀淡入或淡出过渡动画, 目标与当前进度接近且未在动画中时跳过.
        /// </summary>
        /// <param name="target">
        ///     目标沉淀显示进度.
        /// </param>
        private void StartPrecipAnimation(double target)
        {
            if (Math.Abs(target - precipProgress) < 1e-4 && !precipAnimating)
            {
                return;
            }

            precipFrom = precipProgress;
            precipTo = target;
            precipElapsed = 0;
            precipAnimating = true;
            EnsureTimer();
        }

        /// <summary>
        ///     按需启动动画定时器, 启动时重置计时基准.
        /// </summary>
        private void EnsureTimer()
        {
            if (!animationTimer.IsEnabled)
            {
                animationWatch.Restart();
                lastTickSeconds = 0;
                animationTimer.Start();
            }
        }

        /// <summary>
        ///     定时器每帧回调: 用实际帧间隔推进液面、沉淀与水滴动画, 全部结束后停止定时器并重绘.
        /// </summary>
        private void OnAnimationTick()
        {
            double now = animationWatch.Elapsed.TotalSeconds;
            double delta = now - lastTickSeconds;
            lastTickSeconds = now;
            if (delta <= 0 || delta > 0.25)
            {
                delta = 0.015;
            }

            // 液面过渡: 220 ms 三次缓出.
            if (levelAnimating)
            {
                levelElapsed += delta;
                double progress = Math.Clamp(levelElapsed / 0.22, 0, 1);
                double eased = 1 - Math.Pow(1 - progress, 3);
                liquidRatio = levelFrom + (levelTo - levelFrom) * eased;
                if (progress >= 1)
                {
                    liquidRatio = levelTo;
                    levelAnimating = false;
                }
            }

            // 沉淀淡入 / 淡出: 180 ms 三次缓出.
            if (precipAnimating)
            {
                precipElapsed += delta;
                double progress = Math.Clamp(precipElapsed / 0.18, 0, 1);
                double eased = 1 - Math.Pow(1 - progress, 3);
                precipProgress = precipFrom + (precipTo - precipFrom) * eased;
                if (progress >= 1)
                {
                    precipProgress = precipTo;
                    precipAnimating = false;
                }
            }

            if (dropAnimating)
            {
                dropElapsed += delta;
                if (dropElapsed >= 0.28)
                {
                    dropElapsed = 1;
                    dropAnimating = false;
                }
            }

            InvalidateVisual();
            if (!levelAnimating && !precipAnimating && !dropAnimating)
            {
                animationTimer.Stop();
            }
        }

        /// <summary>
        ///     首次挂载时从主题资源加载杯壁与水滴画刷, 并失效布局缓存; 仅执行一次.
        /// </summary>
        private void LoadBrushes()
        {
            if (brushesLoaded)
            {
                return;
            }

            brushesLoaded = true;
            cupBrush = UiThemeResources.FindBrush(this, "Line2Brush", Color.Parse("#8AC0E8"));
            dropBrush = UiThemeResources.FindBrush(this, "AccentBrush", Color.Parse("#58C9FF"));
            cachedWidth = -1;
            cachedHeight = -1;
        }
    }
}
