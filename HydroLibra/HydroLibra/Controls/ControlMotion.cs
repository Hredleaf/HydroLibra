using System;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HydroLibra.Views;

namespace HydroLibra.Controls
{
    /// <summary>
    ///     通过附加属性为按钮、下拉框与可交互行启用悬浮 / 按下 / 下拉动画.
    /// </summary>
    public sealed class ControlMotion : AvaloniaObject
    {
        /// <summary>
        ///     是否启用交互动效.
        /// </summary>
        public static readonly AttachedProperty<bool> EnabledProperty =
            AvaloniaProperty.RegisterAttached<ControlMotion, Control, bool>("Enabled");

        /// <summary>
        ///     单个控件交互动效的变换状态: 缩放与位移变换、当前值、悬浮目标及动画版本.
        /// </summary>
        private sealed class MotionState
        {
            /// <summary>
            ///     缩放变换.
            /// </summary>
            internal ScaleTransform Scale { get; } = new ScaleTransform(1, 1);

            /// <summary>
            ///     水平位移动画.
            /// </summary>
            internal TranslateTransform Translate { get; } = new TranslateTransform(0, 0);

            /// <summary>
            ///     组合缩放与位移的变换组, 作为控件的渲染变换.
            /// </summary>
            internal TransformGroup Group { get; }

            /// <summary>
            ///     当前正在运行的动画句柄.
            /// </summary>
            internal AnimationHandle? Animation { get; set; }

            /// <summary>
            ///     当前缩放值.
            /// </summary>
            internal double CurrentScale { get; set; } = 1;

            /// <summary>
            ///     当前水平位移, 单位 px.
            /// </summary>
            internal double CurrentX { get; set; }

            /// <summary>
            ///     悬浮时的目标缩放值.
            /// </summary>
            internal double HoverScale { get; set; } = 1.035;

            /// <summary>
            ///     悬浮时的目标水平位移, 单位 px.
            /// </summary>
            internal double HoverX { get; set; }

            /// <summary>
            ///     动画版本号, 用于丢弃被新动画取代的旧回调.
            /// </summary>
            internal int Version { get; set; }

            /// <summary>
            ///     是否已为控件绑定输入事件.
            /// </summary>
            internal bool Attached { get; set; }

            /// <summary>
            ///     构造变换状态并组合缩放与位移变换.
            /// </summary>
            internal MotionState()
            {
                Group = new TransformGroup();
                Group.Children.Add(Scale);
                Group.Children.Add(Translate);
            }
        }

        // 控件到动效状态的弱引用映射, 避免影响控件生命周期.
        private static readonly ConditionalWeakTable<Control, MotionState> States = new ConditionalWeakTable<Control, MotionState>();

        /// <summary>
        ///     静态构造函数: 注册附加属性变更处理器.
        /// </summary>
        static ControlMotion()
        {
            EnabledProperty.Changed.AddClassHandler<Control>(OnEnabledChanged);
        }

        /// <summary>
        ///     获取是否启用交互动效.
        /// </summary>
        /// <param name="control">
        ///     控件.
        /// </param>
        /// <returns>
        ///     是否启用.
        /// </returns>
        public static bool GetEnabled(Control control)
        {
            return control.GetValue(EnabledProperty);
        }

        /// <summary>
        ///     设置是否启用交互动效.
        /// </summary>
        /// <param name="control">
        ///     控件.
        /// </param>
        /// <param name="value">
        ///     是否启用.
        /// </param>
        public static void SetEnabled(Control control, bool value)
        {
            control.SetValue(EnabledProperty, value);
        }

        /// <summary>
        ///     附加属性启用时按控件类型绑定对应的指针交互动效, 每个控件仅绑定一次.
        /// </summary>
        /// <param name="control">
        ///     目标控件.
        /// </param>
        /// <param name="change">
        ///     属性变化参数.
        /// </param>
        private static void OnEnabledChanged(Control control, AvaloniaPropertyChangedEventArgs change)
        {
            if (change.NewValue is not true)
            {
                return;
            }

            MotionState state = EnsureState(control);
            if (state.Attached)
            {
                return;
            }

            state.Attached = true;
            if (control is Button button)
            {
                AttachButton(button, state);
            }
            else if (control is ComboBox combo)
            {
                AttachComboBox(combo, state);
            }
            else if (control is Border border)
            {
                state.HoverScale = 1.006;
                state.HoverX = 2;
                border.AddHandler(InputElement.PointerEnteredEvent, (_, _) => Animate(border, state, state.HoverScale, state.HoverX, 160), RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
                border.AddHandler(InputElement.PointerExitedEvent, (_, _) => Animate(border, state, 1, 0, 150), RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
            }
        }

        /// <summary>
        ///     为按钮绑定悬浮、按下、释放与捕获丢失动效: 入口按钮使用轻微缩放加横移, 普通按钮使用缩放.
        /// </summary>
        /// <param name="button">
        ///     目标按钮.
        /// </param>
        /// <param name="state">
        ///     按钮的动效状态.
        /// </param>
        private static void AttachButton(Button button, MotionState state)
        {
            bool isEntry = button.Classes.Contains("entry");
            state.HoverScale = isEntry ? 1.006 : 1.02;
            state.HoverX = isEntry ? 2 : 0;
            button.AddHandler(InputElement.PointerEnteredEvent, (_, _) =>
            {
                if (button.IsEffectivelyEnabled)
                {
                    Animate(button, state, state.HoverScale, state.HoverX, 160);
                }
            }, RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
            button.AddHandler(InputElement.PointerExitedEvent, (_, _) => Animate(button, state, 1, 0, 150), RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
            button.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
            {
                if (button.IsEffectivelyEnabled && e is PointerPressedEventArgs pressed && pressed.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
                {
                    Animate(button, state, state.HoverScale * 0.96, state.HoverX, 85);
                }
            }, RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
            button.AddHandler(InputElement.PointerReleasedEvent, (_, _) =>
            {
                bool over = button.IsPointerOver && button.IsEffectivelyEnabled;
                Animate(button, state, over ? state.HoverScale : 1, over ? state.HoverX : 0, 140);
            }, RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
            button.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) =>
            {
                bool over = button.IsPointerOver && button.IsEffectivelyEnabled;
                Animate(button, state, over ? state.HoverScale : 1, over ? state.HoverX : 0, 140);
            }, RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
        }

        /// <summary>
        ///     为下拉框绑定悬浮、按下与释放动效, 并在展开、收起与选中变化时播放下拉或脉冲动画.
        /// </summary>
        /// <param name="combo">
        ///     目标下拉框.
        /// </param>
        /// <param name="state">
        ///     下拉框的动效状态.
        /// </param>
        private static void AttachComboBox(ComboBox combo, MotionState state)
        {
            state.HoverScale = 1.02;
            state.HoverX = 0;
            combo.AddHandler(InputElement.PointerEnteredEvent, (_, _) =>
            {
                if (combo.IsEffectivelyEnabled)
                {
                    Animate(combo, state, state.HoverScale, 0, 160);
                }
            }, RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
            combo.AddHandler(InputElement.PointerExitedEvent, (_, _) => Animate(combo, state, 1, 0, 150), RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
            combo.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
            {
                if (combo.IsEffectivelyEnabled && e is PointerPressedEventArgs pressed && pressed.GetCurrentPoint(combo).Properties.IsLeftButtonPressed)
                {
                    Animate(combo, state, 0.975, 0, 85);
                }
            }, RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
            combo.AddHandler(InputElement.PointerReleasedEvent, (_, _) =>
            {
                bool over = combo.IsPointerOver && combo.IsEffectivelyEnabled;
                Animate(combo, state, over ? state.HoverScale : 1, 0, 140);
            }, RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
            combo.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) =>
            {
                bool over = combo.IsPointerOver && combo.IsEffectivelyEnabled;
                Animate(combo, state, over ? state.HoverScale : 1, 0, 140);
            }, RoutingStrategies.Direct | RoutingStrategies.Bubble, true);
            combo.DropDownOpened += (_, _) => PlayDropdownOpen(combo);
            combo.DropDownClosed += (_, _) => Pulse(combo, state, false);
            combo.SelectionChanged += (_, _) => Pulse(combo, state, true);
        }

        /// <summary>
        ///     在渲染优先级查找下拉框的弹出层, 并为其内容播放轻微缩放与下移的入场动画.
        /// </summary>
        /// <param name="combo">
        ///     已展开的下拉框.
        /// </param>
        private static void PlayDropdownOpen(ComboBox combo)
        {
            Dispatcher.UIThread.Post
            (
                () =>
                {
                    Popup? popup = combo.GetVisualDescendants().OfType<Popup>().FirstOrDefault();
                    if (popup == null)
                    {
                        popup = combo.GetLogicalDescendants().OfType<Popup>().FirstOrDefault();
                    }

                    if (popup?.Child is Control child)
                    {
                        ViewAnimations.PlayEntrance(child, 0, 0.97, 4, 130);
                    }
                },
                DispatcherPriority.Render
            );
        }

        /// <summary>
        ///     播放一次短促缩放脉冲, 结束后根据指针是否仍悬浮回落或保持到悬浮目标.
        /// </summary>
        /// <param name="control">
        ///     目标控件.
        /// </param>
        /// <param name="state">
        ///     控件的动效状态.
        /// </param>
        /// <param name="expand">
        ///     true 表示放大脉冲, false 表示缩小脉冲.
        /// </param>
        private static void Pulse(Control control, MotionState state, bool expand)
        {
            double peakScale = expand ? state.HoverScale + 0.025 : Math.Max(0.95, state.HoverScale - 0.045);
            Animate(control, state, peakScale, state.HoverX, 85);
            int version = state.Version;
            UiAnimationScheduler.Start(95, progress =>
            {
                if (progress < 1 || version != state.Version)
                {
                    return;
                }

                bool over = control.IsPointerOver;
                Animate(control, state, over ? state.HoverScale : 1, over ? state.HoverX : 0, 150);
            });
        }

        /// <summary>
        ///     获取或创建控件动效状态, 首次创建时以控件中心为原点绑定渲染变换组.
        /// </summary>
        /// <param name="control">
        ///     目标控件.
        /// </param>
        /// <returns>
        ///     控件对应的动效状态.
        /// </returns>
        private static MotionState EnsureState(Control control)
        {
            if (States.TryGetValue(control, out MotionState? existing))
            {
                return existing;
            }

            MotionState state = new MotionState();
            States.Add(control, state);
            control.RenderTransformOrigin = RelativePoint.Center;
            control.RenderTransform = state.Group;
            return state;
        }

        /// <summary>
        ///     把控件缩放与位移补间到目标值, 采用三次缓出; 时长为 0 或已接近目标时直接吸附.
        /// </summary>
        /// <param name="control">
        ///     目标控件.
        /// </param>
        /// <param name="state">
        ///     控件的动效状态.
        /// </param>
        /// <param name="targetScale">
        ///     目标缩放值.
        /// </param>
        /// <param name="targetX">
        ///     目标水平位移, 单位 px.
        /// </param>
        /// <param name="durationMilliseconds">
        ///     动画时长, 单位 ms.
        /// </param>
        private static void Animate(Control control, MotionState state, double targetScale, double targetX, int durationMilliseconds)
        {
            state.Version++;
            int version = state.Version;
            state.Animation?.Stop();
            state.Animation = null;
            double fromScale = state.CurrentScale;
            double fromX = state.CurrentX;
            if (durationMilliseconds <= 0 || (Math.Abs(fromScale - targetScale) < 0.0005 && Math.Abs(fromX - targetX) < 0.05))
            {
                state.CurrentScale = targetScale;
                state.CurrentX = targetX;
                state.Scale.ScaleX = targetScale;
                state.Scale.ScaleY = targetScale;
                state.Translate.X = targetX;
                return;
            }

            AnimationHandle? handle = null;
            handle = UiAnimationScheduler.Start(durationMilliseconds, progress =>
            {
                if (version != state.Version)
                {
                    handle?.Stop();
                    return;
                }

                if (progress >= 1)
                {
                    state.CurrentScale = targetScale;
                    state.CurrentX = targetX;
                    state.Scale.ScaleX = targetScale;
                    state.Scale.ScaleY = targetScale;
                    state.Translate.X = targetX;
                    if (ReferenceEquals(state.Animation, handle))
                    {
                        state.Animation = null;
                    }

                    return;
                }

                double eased = 1 - Math.Pow(1 - progress, 3);
                state.CurrentScale = fromScale + (targetScale - fromScale) * eased;
                state.CurrentX = fromX + (targetX - fromX) * eased;
                state.Scale.ScaleX = state.CurrentScale;
                state.Scale.ScaleY = state.CurrentScale;
                state.Translate.X = state.CurrentX;
            });
            state.Animation = handle;
        }
    }
}
