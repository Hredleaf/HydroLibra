using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HydroLibra.Views;

namespace HydroLibra.Controls
{
    /// <summary>
    ///     分段切换容器: 白色底 + 粗边框激活指示块, 切换时以非线性动画滑动到新位置.
    /// </summary>
    public sealed class SegmentedHost : Decorator
    {
        /// <summary>
        ///     背景画刷.
        /// </summary>
        public static readonly StyledProperty<IBrush?> BackgroundProperty =
            AvaloniaProperty.Register<SegmentedHost, IBrush?>(nameof(Background));

        /// <summary>
        ///     边框画刷.
        /// </summary>
        public static readonly StyledProperty<IBrush?> BorderBrushProperty =
            AvaloniaProperty.Register<SegmentedHost, IBrush?>(nameof(BorderBrush));

        /// <summary>
        ///     边框厚度.
        /// </summary>
        public static readonly StyledProperty<Thickness> BorderThicknessProperty =
            AvaloniaProperty.Register<SegmentedHost, Thickness>(nameof(BorderThickness));

        /// <summary>
        ///     圆角.
        /// </summary>
        public static readonly StyledProperty<CornerRadius> CornerRadiusProperty =
            AvaloniaProperty.Register<SegmentedHost, CornerRadius>(nameof(CornerRadius));

        // 已挂钩的子分段按钮集合与当前激活按钮.
        private readonly List<SegmentButton> buttons = new List<SegmentButton>();
        private SegmentButton? activeButton;

        // 激活指示块当前矩形与目标矩形, hasRect 表示已完成首次定位.
        private Rect currentRect;
        private Rect targetRect;
        private bool hasRect;

        // 滑动动画句柄与版本号, 版本号用于丢弃被新动画取代的旧回调.
        private AnimationHandle? animation;
        private int version;

        // 激活指示块填充画刷与边框画笔缓存.
        private IBrush indicatorFill = Brushes.DeepSkyBlue;
        private Pen? borderPen;
        private IBrush? borderPenBrush;
        private double borderPenThickness;

        /// <summary>
        ///     静态构造函数: 注册影响测量与渲染的样式属性.
        /// </summary>
        static SegmentedHost()
        {
            AffectsMeasure<SegmentedHost>(PaddingProperty, BorderThicknessProperty);
            AffectsRender<SegmentedHost>(BackgroundProperty, BorderBrushProperty, BorderThicknessProperty, CornerRadiusProperty, PaddingProperty);
        }

        /// <summary>
        ///     构造分段切换容器.
        /// </summary>
        public SegmentedHost()
        {
            LayoutUpdated += OnLayoutUpdated;
        }

        /// <summary>
        ///     背景画刷.
        /// </summary>
        public IBrush? Background
        {
            get => GetValue(BackgroundProperty);
            set => SetValue(BackgroundProperty, value);
        }

        /// <summary>
        ///     边框画刷.
        /// </summary>
        public IBrush? BorderBrush
        {
            get => GetValue(BorderBrushProperty);
            set => SetValue(BorderBrushProperty, value);
        }

        /// <summary>
        ///     边框厚度.
        /// </summary>
        public Thickness BorderThickness
        {
            get => GetValue(BorderThicknessProperty);
            set => SetValue(BorderThicknessProperty, value);
        }

        /// <summary>
        ///     圆角.
        /// </summary>
        public CornerRadius CornerRadius
        {
            get => GetValue(CornerRadiusProperty);
            set => SetValue(CornerRadiusProperty, value);
        }

        /// <inheritdoc />
        protected override Size MeasureOverride(Size availableSize)
        {
            Thickness padding = Padding;
            Thickness border = BorderThickness;
            double horizontal = padding.Left + padding.Right + border.Left + border.Right;
            double vertical = padding.Top + padding.Bottom + border.Top + border.Bottom;
            Size childAvailable = new Size(Math.Max(0, availableSize.Width - horizontal), Math.Max(0, availableSize.Height - vertical));
            Size childSize = default;
            if (Child != null)
            {
                Child.Measure(childAvailable);
                childSize = Child.DesiredSize;
            }

            return new Size(childSize.Width + horizontal, childSize.Height + vertical);
        }

        /// <inheritdoc />
        protected override Size ArrangeOverride(Size finalSize)
        {
            if (Child != null)
            {
                Thickness padding = Padding;
                Thickness border = BorderThickness;
                double x = border.Left + padding.Left;
                double y = border.Top + padding.Top;
                double width = Math.Max(0, finalSize.Width - x - border.Right - padding.Right);
                double height = Math.Max(0, finalSize.Height - y - border.Bottom - padding.Bottom);
                Child.Arrange(new Rect(x, y, width, height));
            }

            return finalSize;
        }

        /// <inheritdoc />
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            LoadBrushes();
            HookButtons();
            hasRect = false;
            Dispatcher.UIThread.Post(() => UpdateTarget(false), DispatcherPriority.Loaded);
        }

        /// <inheritdoc />
        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            StopTimer();
            UnhookButtons();
            base.OnDetachedFromVisualTree(e);
        }

        /// <inheritdoc />
        public override void Render(DrawingContext context)
        {
            Rect bounds = new Rect(Bounds.Size);
            double radius = CornerRadius.TopLeft;
            if (Background != null && bounds.Width > 0 && bounds.Height > 0)
            {
                context.DrawRectangle(Background, null, bounds, radius, radius);
            }

            if (BorderBrush != null && bounds.Width > 0 && bounds.Height > 0)
            {
                double thickness = Math.Max(BorderThickness.Left, Math.Max(BorderThickness.Top, Math.Max(BorderThickness.Right, BorderThickness.Bottom)));
                if (thickness > 0)
                {
                    double half = thickness * 0.5;
                    Rect borderRect = new Rect(bounds.X + half, bounds.Y + half, Math.Max(0, bounds.Width - thickness), Math.Max(0, bounds.Height - thickness));
                    double innerRadius = Math.Max(0, radius - half);
                    if (borderPen == null || !ReferenceEquals(borderPenBrush, BorderBrush) || Math.Abs(borderPenThickness - thickness) > 1e-6)
                    {
                        borderPenBrush = BorderBrush;
                        borderPenThickness = thickness;
                        borderPen = new Pen(BorderBrush, thickness);
                    }

                    context.DrawRectangle(null, borderPen, borderRect, innerRadius, innerRadius);
                }
            }

            if (!hasRect || activeButton == null || currentRect.Width <= 0 || currentRect.Height <= 0)
            {
                return;
            }

            Rect indicatorRect = currentRect.Deflate(0.6);
            context.DrawRectangle(indicatorFill, null, indicatorRect, 6, 6);
        }

        /// <summary>
        ///     从主题资源加载激活指示块的填充画刷.
        /// </summary>
        private void LoadBrushes()
        {
            indicatorFill = UiThemeResources.FindBrush(this, "AccentBrush", Color.Parse("#58C9FF"));
        }

        /// <summary>
        ///     查找视觉树中的分段按钮并订阅属性变化, 数量未变化时跳过.
        /// </summary>
        private void HookButtons()
        {
            List<SegmentButton> found = this.GetVisualDescendants().OfType<SegmentButton>().ToList();
            if (found.Count == buttons.Count)
            {
                return;
            }

            UnhookButtons();
            foreach (SegmentButton button in found)
            {
                buttons.Add(button);
                button.PropertyChanged += OnButtonPropertyChanged;
            }
        }

        /// <summary>
        ///     取消按钮属性订阅并清空已记录的按钮列表.
        /// </summary>
        private void UnhookButtons()
        {
            foreach (SegmentButton button in buttons)
            {
                button.PropertyChanged -= OnButtonPropertyChanged;
            }

            buttons.Clear();
        }

        /// <summary>
        ///     监听按钮激活状态变化, 在渲染优先级调度指示块目标更新.
        /// </summary>
        /// <param name="sender">
        ///     事件源按钮.
        /// </param>
        /// <param name="e">
        ///     属性变化参数.
        /// </param>
        private void OnButtonPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == SegmentButton.IsActiveProperty)
            {
                Dispatcher.UIThread.Post(() => UpdateTarget(true), DispatcherPriority.Render);
            }
        }

        /// <summary>
        ///     布局更新回调: 补挂按钮、统一按钮宽度, 并在无动画时同步或动画进行中跟踪激活按钮位置.
        /// </summary>
        /// <param name="sender">
        ///     事件源.
        /// </param>
        /// <param name="e">
        ///     事件参数.
        /// </param>
        private void OnLayoutUpdated(object? sender, EventArgs e)
        {
            if (!IsVisible)
            {
                return;
            }

            if (buttons.Count == 0)
            {
                HookButtons();
            }

            EqualizeButtonWidths();
            if (animation == null)
            {
                UpdateTarget(false);
            }
            else
            {
                SegmentButton? active = FindActiveButton();
                if (active != null && active.Bounds.Width > 0 && active.TranslatePoint(default, this) is Point point)
                {
                    Rect rect = new Rect(point.X, point.Y, active.Bounds.Width, active.Bounds.Height);
                    if (!AreClose(rect, targetRect))
                    {
                        AnimateTo(rect);
                    }
                }
            }
        }

        /// <summary>
        ///     查找并返回当前处于激活状态的第一个分段按钮.
        /// </summary>
        /// <returns>
        ///     激活按钮, 不存在时返回 null.
        /// </returns>
        private SegmentButton? FindActiveButton()
        {
            for (int index = 0; index < buttons.Count; index++)
            {
                if (buttons[index].IsActive)
                {
                    return buttons[index];
                }
            }

            return null;
        }

        /// <summary>
        ///     把全部按钮宽度统一为期望宽度最大值且不小于 54, 有变更时延迟刷新指示块与画面.
        /// </summary>
        private void EqualizeButtonWidths()
        {
            if (buttons.Count == 0)
            {
                return;
            }

            double maxDesired = 0;
            for (int index = 0; index < buttons.Count; index++)
            {
                double desired = buttons[index].DesiredSize.Width;
                if (desired > maxDesired)
                {
                    maxDesired = desired;
                }
            }

            double target = Math.Max(54, maxDesired);
            bool changed = false;
            for (int index = 0; index < buttons.Count; index++)
            {
                SegmentButton button = buttons[index];
                if (double.IsNaN(button.Width) || Math.Abs(button.Width - target) > 0.25)
                {
                    button.Width = target;
                    changed = true;
                }
            }

            if (changed)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (animation == null)
                    {
                        UpdateTarget(false);
                    }
                    InvalidateVisual();
                }, DispatcherPriority.Loaded);
            }
        }

        /// <summary>
        ///     根据激活按钮的当前边界更新指示块目标矩形, 首次定位直接吸附, 切换时按需启动滑动动画.
        /// </summary>
        /// <param name="animate">
        ///     是否允许在非激活切换场景下播放动画.
        /// </param>
        private void UpdateTarget(bool animate)
        {
            SegmentButton? active = FindActiveButton();
            if (active == null || active.Bounds.Width <= 0)
            {
                activeButton = active;
                hasRect = false;
                StopTimer();
                InvalidateVisual();
                return;
            }

            if (active.TranslatePoint(default, this) is not Point origin)
            {
                return;
            }

            Rect rect = new Rect(origin.X, origin.Y, active.Bounds.Width, active.Bounds.Height);
            bool changed = !ReferenceEquals(active, activeButton);
            activeButton = active;
            if (!hasRect)
            {
                StopTimer();
                currentRect = rect;
                targetRect = rect;
                hasRect = true;
                InvalidateVisual();
                return;
            }

            if (changed)
            {
                if (animation != null && AreClose(targetRect, rect))
                {
                    return;
                }

                targetRect = rect;
                AnimateTo(rect);
                return;
            }

            if (!animate)
            {
                if (animation != null)
                {
                    targetRect = rect;
                    return;
                }

                if (!AreClose(currentRect, rect))
                {
                    currentRect = rect;
                    targetRect = rect;
                    InvalidateVisual();
                }

                return;
            }

            if (animation != null && AreClose(targetRect, rect))
            {
                return;
            }

            if (AreClose(currentRect, rect) && animation == null)
            {
                currentRect = rect;
                targetRect = rect;
                InvalidateVisual();
                return;
            }

            targetRect = rect;
            AnimateTo(rect);
        }

        /// <summary>
        ///     启动约 460 ms 的弹性缓动滑动动画, 从当前矩形过渡到目标矩形并钳制在容器范围内.
        /// </summary>
        /// <param name="target">
        ///     目标矩形.
        /// </param>
        private void AnimateTo(Rect target)
        {
            version++;
            int localVersion = version;
            StopTimer();
            Rect start = currentRect;
            AnimationHandle? handle = null;
            handle = UiAnimationScheduler.Start(460.0, progress =>
            {
                if (localVersion != version)
                {
                    handle?.Stop();
                    return;
                }

                if (progress >= 1)
                {
                    currentRect = target;
                    targetRect = target;
                    if (ReferenceEquals(animation, handle))
                    {
                        animation = null;
                    }

                    InvalidateVisual();
                    return;
                }

                double eased = EaseElastic(progress);
                Rect nextRect = new Rect
                (
                    start.X + (target.X - start.X) * eased,
                    start.Y + (target.Y - start.Y) * eased,
                    start.Width + (target.Width - start.Width) * eased,
                    start.Height + (target.Height - start.Height) * eased
                );
                currentRect = ClampToHost(nextRect);
                InvalidateVisual();
            });
            animation = handle;
        }

        /// <summary>
        ///     停止当前滑动动画并清除句柄.
        /// </summary>
        private void StopTimer()
        {
            animation?.Stop();
            animation = null;
        }

        /// <summary>
        ///     把指示块矩形横向钳制在边框与内边距以内, 防止滑动时越界.
        /// </summary>
        /// <param name="rect">
        ///     待钳制的矩形.
        /// </param>
        /// <returns>
        ///     钳制后的矩形.
        /// </returns>
        private Rect ClampToHost(Rect rect)
        {
            double minX = BorderThickness.Left + Padding.Left + 0.6;
            double maxX = Bounds.Width - BorderThickness.Right - Padding.Right - rect.Width - 0.6;
            if (maxX < minX)
            {
                maxX = minX;
            }

            double x = Math.Clamp(rect.X, minX, maxX);
            return new Rect(x, rect.Y, rect.Width, rect.Height);
        }

        /// <summary>
        ///     弹性缓出曲线: 带衰减余弦振荡地逼近终点, 用于指示块落位时的轻微回弹.
        /// </summary>
        /// <param name="progress">
        ///     归一化进度, 范围 0 到 1.
        /// </param>
        /// <returns>
        ///     缓动后的进度值.
        /// </returns>
        private static double EaseElastic(double progress)
        {
            if (progress <= 0)
            {
                return 0;
            }

            if (progress >= 1)
            {
                return 1;
            }

            return 1 - 0.38 * Math.Exp(-5.8 * progress) * Math.Cos(progress * Math.PI * 2.0);
        }

        /// <summary>
        ///     判断两个矩形的位置与尺寸是否在容差范围内近似相等.
        /// </summary>
        /// <param name="left">
        ///     第一个矩形.
        /// </param>
        /// <param name="right">
        ///     第二个矩形.
        /// </param>
        /// <returns>
        ///     是否近似相等.
        /// </returns>
        private static bool AreClose(Rect left, Rect right)
        {
            return Math.Abs(left.X - right.X) < 0.4 &&
                Math.Abs(left.Y - right.Y) < 0.4 &&
                Math.Abs(left.Width - right.Width) < 0.4 &&
                Math.Abs(left.Height - right.Height) < 0.4;
        }
    }
}
