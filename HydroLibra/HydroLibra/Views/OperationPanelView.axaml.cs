using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HydroLibra.ViewModels;

namespace HydroLibra.Views
{
    /// <summary>
    ///     操作面板视图: 长按指针捕获、窗口失活与卸载时停止.
    /// </summary>
    public partial class OperationPanelView : UserControl
    {
        /// <summary>
        ///     当前附加的操作面板视图模型.
        /// </summary>
        private OperationPanelViewModel? attachedViewModel;

        /// <summary>
        ///     当前订阅了失活事件的宿主窗口.
        /// </summary>
        private Window? attachedWindow;

        /// <summary>
        ///     构造操作面板视图.
        /// </summary>
        public OperationPanelView()
        {
            InitializeComponent();
            // 为加药与移除按钮注册长按生命周期事件, 包括松开与指针捕获丢失.
            HoldDoseButton.AddHandler(PointerPressedEvent, OnHoldDosePressed, RoutingStrategies.Bubble, true);
            HoldDoseButton.AddHandler(PointerReleasedEvent, OnHoldReleased, RoutingStrategies.Bubble, true);
            HoldDoseButton.AddHandler(PointerCaptureLostEvent, OnHoldReleased, RoutingStrategies.Bubble, true);
            HoldRemoveButton.AddHandler(PointerPressedEvent, OnHoldRemovePressed, RoutingStrategies.Bubble, true);
            HoldRemoveButton.AddHandler(PointerReleasedEvent, OnHoldReleased, RoutingStrategies.Bubble, true);
            HoldRemoveButton.AddHandler(PointerCaptureLostEvent, OnHoldReleased, RoutingStrategies.Bubble, true);
            DataContextChanged += (_, _) => AttachViewModel(DataContext as OperationPanelViewModel);
            AttachedToVisualTree += (_, _) =>
            {
                AttachViewModel(DataContext as OperationPanelViewModel);
                AttachWindow();
                ViewAnimations.PlayEntrance(RootContent, 0, 1, 8, 180);
            };
            DetachedFromVisualTree += (_, _) =>
            {
                DetachWindow();
                attachedViewModel?.StopHold();
            };
            Unloaded += (_, _) => attachedViewModel?.StopHold();
        }

        /// <summary>
        ///     切换当前绑定的操作面板视图模型.
        /// </summary>
        /// <param name="next">
        ///     待附加的视图模型, 可为 null.
        /// </param>
        private void AttachViewModel(OperationPanelViewModel? next)
        {
            if (ReferenceEquals(attachedViewModel, next))
            {
                return;
            }

            attachedViewModel = next;
        }

        /// <summary>
        ///     查找当前顶层窗口并订阅其失活事件, 失活时停止长按操作.
        /// </summary>
        private void AttachWindow()
        {
            DetachWindow();
            if (TopLevel.GetTopLevel(this) is Window window)
            {
                attachedWindow = window;
                attachedWindow.Deactivated += OnWindowDeactivated;
            }
        }

        /// <summary>
        ///     解除宿主窗口的失活事件订阅并清空引用.
        /// </summary>
        private void DetachWindow()
        {
            if (attachedWindow != null)
            {
                attachedWindow.Deactivated -= OnWindowDeactivated;
                attachedWindow = null;
            }
        }

        /// <summary>
        ///     宿主窗口失活时停止正在进行的加药或移除长按.
        /// </summary>
        private void OnWindowDeactivated(object? sender, System.EventArgs e)
        {
            attachedViewModel?.StopHold();
        }

        /// <summary>
        ///     加药按钮按下时开始加药长按.
        /// </summary>
        private void OnHoldDosePressed(object? sender, PointerPressedEventArgs e)
        {
            BeginHold(sender, e, true);
        }

        /// <summary>
        ///     移除按钮按下时开始移除长按.
        /// </summary>
        private void OnHoldRemovePressed(object? sender, PointerPressedEventArgs e)
        {
            BeginHold(sender, e, false);
        }

        /// <summary>
        ///     开始长按操作的公共流程: 校验左键、捕获指针并通知视图模型进入保持状态.
        /// </summary>
        /// <param name="sender">
        ///     按下事件的按钮控件.
        /// </param>
        /// <param name="e">
        ///     指针事件参数.
        /// </param>
        /// <param name="dose">
        ///     true 表示加药, false 表示移除.
        /// </param>
        private void BeginHold(object? sender, PointerPressedEventArgs e, bool dose)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            // 捕获指针以确保鼠标移出按钮或窗口后仍能收到松开事件.
            if (sender is Button button)
            {
                e.Pointer.Capture(button);
            }

            if (attachedViewModel != null)
            {
                attachedViewModel.StartHold(dose);
                // 视图模型未进入保持状态时立即释放捕获, 避免残留指针捕获.
                if (!attachedViewModel.IsHolding && sender is Button captureButton)
                {
                    e.Pointer.Capture(null);
                }
            }

            e.Handled = true;
        }

        /// <summary>
        ///     长按松开或指针捕获丢失时停止保持操作, 并释放指针捕获.
        /// </summary>
        private void OnHoldReleased(object? sender, RoutedEventArgs e)
        {
            attachedViewModel?.StopHold();
            if (sender is Button button && e is PointerReleasedEventArgs pointerEvent)
            {
                pointerEvent.Pointer.Capture(null);
            }
        }
    }
}
