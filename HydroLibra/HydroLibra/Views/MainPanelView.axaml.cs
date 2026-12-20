using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using HydroLibra.ViewModels;

namespace HydroLibra.Views
{
    /// <summary>
    ///     左侧主面板视图: 方案列表项交互、右键菜单操作、重命名聚焦以及活动面板入口指示器动画.
    /// </summary>
    public partial class MainPanelView : UserControl
    {
        /// <summary>
        ///     已订阅 PropertyChanged 的方案项集合, 用于跟踪重命名状态并避免重复订阅.
        /// </summary>
        private readonly HashSet<SolutionItemViewModel> hookedSolutions = new HashSet<SolutionItemViewModel>();

        /// <summary>
        ///     当前附加的主窗口视图模型.
        /// </summary>
        private MainWindowViewModel? attachedMain;

        /// <summary>
        ///     最近一次右键按下时记录的方案项, 作为右键菜单的上下文目标.
        /// </summary>
        private SolutionItemViewModel? contextSolution;

        /// <summary>
        ///     是否已向 UI 线程投递入口指示器刷新请求, 用于合并重复更新.
        /// </summary>
        private bool entryIndicatorUpdatePosted;

        /// <summary>
        ///     上一次更新的活动入口索引, 用于判断是否需要移动指示器.
        /// </summary>
        private int lastEntryIndex = -2;

        /// <summary>
        ///     正在运行的入口指示器位移动画句柄.
        /// </summary>
        private AnimationHandle? entryIndicatorAnimation;

        /// <summary>
        ///     左侧入口选中指示器的纵向平移变换, 动画通过修改其 Y 值移动指示条.
        /// </summary>
        private readonly TranslateTransform entryIndicatorTransform = new TranslateTransform();

        /// <summary>
        ///     构造左侧主面板视图.
        /// </summary>
        public MainPanelView()
        {
            InitializeComponent();
            EntryIndicator.RenderTransform = entryIndicatorTransform;
            DataContextChanged += (_, _) => HookMain(DataContext as MainWindowViewModel);
            AttachedToVisualTree += (_, _) =>
            {
                HookMain(DataContext as MainWindowViewModel);
                Dispatcher.UIThread.Post(() => UpdateEntryIndicator(false), DispatcherPriority.Loaded);
            };
            DetachedFromVisualTree += (_, _) =>
            {
                entryIndicatorAnimation?.Stop();
                entryIndicatorAnimation = null;
                HookMain(null);
            };
        }

        /// <summary>
        ///     切换主窗口视图模型绑定, 同步维护方案集合、主视图模型属性与各方案项的事件订阅.
        /// </summary>
        /// <param name="next">
        ///     待附加的主窗口视图模型, 为 null 时解除全部订阅.
        /// </param>
        private void HookMain(MainWindowViewModel? next)
        {
            if (ReferenceEquals(attachedMain, next))
            {
                return;
            }

            // 先解除旧视图模型及其方案项的订阅, 避免残留事件回调.
            if (attachedMain != null)
            {
                attachedMain.Solutions.CollectionChanged -= OnSolutionsCollectionChanged;
                attachedMain.PropertyChanged -= OnMainPropertyChanged;
            }

            foreach (SolutionItemViewModel solution in hookedSolutions)
            {
                solution.PropertyChanged -= OnSolutionPropertyChanged;
            }

            hookedSolutions.Clear();
            attachedMain = next;
            if (attachedMain != null)
            {
                // 订阅方案集合、主视图模型属性及已有方案项的名称编辑状态.
                attachedMain.Solutions.CollectionChanged += OnSolutionsCollectionChanged;
                attachedMain.PropertyChanged += OnMainPropertyChanged;
                foreach (SolutionItemViewModel solution in attachedMain.Solutions)
                {
                    HookSolution(solution);
                }
            }
        }

        /// <summary>
        ///     主视图模型属性变化时, 若涉及活动面板状态则请求刷新入口指示器.
        /// </summary>
        private void OnMainPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(MainWindowViewModel.IsOperationActive) ||
                e.PropertyName == nameof(MainWindowViewModel.IsConcentrationActive) ||
                e.PropertyName == nameof(MainWindowViewModel.IsChartActive) ||
                e.PropertyName == nameof(MainWindowViewModel.IsSettingsActive) ||
                e.PropertyName == nameof(MainWindowViewModel.ActivePanelKind))
            {
                RequestEntryIndicatorUpdate();
            }
        }

        /// <summary>
        ///     合并同一帧内的多次状态变化, 在渲染阶段统一刷新入口指示器.
        /// </summary>
        private void RequestEntryIndicatorUpdate()
        {
            if (entryIndicatorUpdatePosted)
            {
                return;
            }

            entryIndicatorUpdatePosted = true;
            Dispatcher.UIThread.Post(() =>
            {
                entryIndicatorUpdatePosted = false;
                UpdateEntryIndicator(true);
            }, DispatcherPriority.Render);
        }

        /// <summary>
        ///     根据当前活动面板计算入口索引, 并将选中指示条移动到对应入口位置.
        /// </summary>
        /// <param name="animate">
        ///     是否允许使用缓动动画移动指示条.
        /// </param>
        private void UpdateEntryIndicator(bool animate)
        {
            // 依次根据四个面板的激活标记确定当前入口索引.
            int activeIndex = -1;
            if (attachedMain != null)
            {
                if (attachedMain.IsOperationActive)
                {
                    activeIndex = 0;
                }
                else if (attachedMain.IsConcentrationActive)
                {
                    activeIndex = 1;
                }
                else if (attachedMain.IsChartActive)
                {
                    activeIndex = 2;
                }
                else if (attachedMain.IsSettingsActive)
                {
                    activeIndex = 3;
                }
            }

            if (activeIndex < 0)
            {
                entryIndicatorAnimation?.Stop();
                entryIndicatorAnimation = null;
                EntryIndicator.IsVisible = false;
                lastEntryIndex = activeIndex;
                return;
            }

            // 入口高度 38 加间距 6, 再将 26 高的指示条在入口内垂直居中.
            const double entryHeight = 38;
            const double entrySpacing = 6;
            double targetY = activeIndex * (entryHeight + entrySpacing) + (entryHeight - 26) * 0.5;
            if (!animate || !EntryIndicator.IsVisible)
            {
                entryIndicatorAnimation?.Stop();
                entryIndicatorAnimation = null;
                entryIndicatorTransform.Y = targetY;
                EntryIndicator.IsVisible = true;
                lastEntryIndex = activeIndex;
                return;
            }

            if (activeIndex == lastEntryIndex)
            {
                return;
            }

            lastEntryIndex = activeIndex;
            double startY = entryIndicatorTransform.Y;
            if (Math.Abs(startY - targetY) < 0.5)
            {
                entryIndicatorAnimation?.Stop();
                entryIndicatorAnimation = null;
                entryIndicatorTransform.Y = targetY;
                return;
            }

            entryIndicatorAnimation?.Stop();
            AnimationHandle? handle = null;
            handle = UiAnimationScheduler.Start(160.0, progress =>
            {
                if (progress >= 1)
                {
                    entryIndicatorTransform.Y = targetY;
                    if (ReferenceEquals(entryIndicatorAnimation, handle))
                    {
                        entryIndicatorAnimation = null;
                    }

                    return;
                }

                // 使用三次缓出曲线在 160 毫秒内完成指示条位移动画.
                double eased = 1 - Math.Pow(1 - progress, 3);
                entryIndicatorTransform.Y = startY + (targetY - startY) * eased;
            });
            entryIndicatorAnimation = handle;
        }

        /// <summary>
        ///     方案集合变化时补充新增方案项的事件订阅, 并清理已移除方案项的旧订阅.
        /// </summary>
        private void OnSolutionsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (attachedMain == null)
            {
                return;
            }

            // 为新增方案补充订阅.
            foreach (SolutionItemViewModel solution in attachedMain.Solutions)
            {
                HookSolution(solution);
            }

            // 移除已不在集合中的方案项订阅.
            foreach (SolutionItemViewModel solution in hookedSolutions.ToList())
            {
                if (!attachedMain.Solutions.Contains(solution))
                {
                    solution.PropertyChanged -= OnSolutionPropertyChanged;
                    hookedSolutions.Remove(solution);
                }
            }
        }

        /// <summary>
        ///     为尚未订阅的方案项注册属性变化事件, 并记录到已订阅集合中.
        /// </summary>
        /// <param name="solution">
        ///     待订阅的方案项视图模型.
        /// </param>
        private void HookSolution(SolutionItemViewModel solution)
        {
            if (hookedSolutions.Add(solution))
            {
                solution.PropertyChanged += OnSolutionPropertyChanged;
            }
        }

        /// <summary>
        ///     方案项进入重命名状态时, 延迟到输入阶段聚焦其重命名文本框.
        /// </summary>
        private void OnSolutionPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(SolutionItemViewModel.IsEditingName) || sender is not SolutionItemViewModel item || !item.IsEditingName)
            {
                return;
            }

            // 等待界面完成文本框可见性与数据上下文更新后再聚焦.
            Dispatcher.UIThread.Post(() => FocusRenameBox(item), DispatcherPriority.Input);
        }

        /// <summary>
        ///     查找指定方案项当前可见的重命名文本框, 并使其获得焦点且全选文本.
        /// </summary>
        /// <param name="item">
        ///     正在重命名的方案项.
        /// </param>
        private void FocusRenameBox(SolutionItemViewModel item)
        {
            TextBox? box = this.GetVisualDescendants()
                .OfType<TextBox>()
                .FirstOrDefault(textBox => ReferenceEquals(textBox.DataContext, item) && textBox.IsVisible);
            if (box != null)
            {
                box.Focus();
                box.SelectAll();
            }
        }

        /// <summary>
        ///     处理方案行按下事件: 右键记录上下文方案, 左键切换当前活动方案.
        /// </summary>
        private void OnSolutionRowPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (sender is not Border border || border.DataContext is not SolutionItemViewModel item || attachedMain == null)
            {
                return;
            }

            PointerPoint point = e.GetCurrentPoint(this);
            // 右键仅记录上下文目标, 由菜单项点击时再切换活动方案.
            if (point.Properties.IsRightButtonPressed)
            {
                contextSolution = item;
                return;
            }

            if (point.Properties.IsLeftButtonPressed)
            {
                attachedMain.ActiveSolution = item;
            }
        }

        /// <summary>
        ///     双击方案行时进入重命名状态.
        /// </summary>
        private void OnSolutionDoubleTapped(object? sender, TappedEventArgs e)
        {
            if (sender is Border border && border.DataContext is SolutionItemViewModel item && !item.IsEditingName)
            {
                item.BeginRename();
                e.Handled = true;
            }
        }

        /// <summary>
        ///     重命名文本框按键处理: 回车提交新名称, Esc 取消重命名.
        /// </summary>
        private void OnRenameKeyDown(object? sender, KeyEventArgs e)
        {
            if (sender is TextBox textBox && textBox.DataContext is SolutionItemViewModel item)
            {
                if (e.Key == Key.Enter)
                {
                    item.CommitRename();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    item.CancelRename();
                    e.Handled = true;
                }
            }
        }

        /// <summary>
        ///     重命名文本框失焦时提交当前输入.
        /// </summary>
        private void OnRenameLostFocus(object? sender, RoutedEventArgs e)
        {
            if (sender is TextBox textBox && textBox.DataContext is SolutionItemViewModel item && item.IsEditingName)
            {
                item.CommitRename();
            }
        }

        /// <summary>
        ///     解析菜单操作的目标方案项, 优先取事件源的上下文, 其次为右键记录项与当前活动方案.
        /// </summary>
        /// <param name="sender">
        ///     触发菜单操作的事件源控件.
        /// </param>
        /// <returns>
        ///     目标方案项, 无法解析时返回 null.
        /// </returns>
        private SolutionItemViewModel? ResolveContextSolution(object? sender)
        {
            if (sender is Control control && control.DataContext is SolutionItemViewModel item)
            {
                return item;
            }

            return contextSolution ?? attachedMain?.ActiveSolution;
        }

        /// <summary>
        ///     右键菜单点击重命名: 将目标方案设为活动方案并进入重命名状态.
        /// </summary>
        private void OnRenameMenuItemClick(object? sender, RoutedEventArgs e)
        {
            SolutionItemViewModel? item = ResolveContextSolution(sender);
            if (item != null && attachedMain != null)
            {
                attachedMain.ActiveSolution = item;
                item.BeginRename();
            }
        }

        /// <summary>
        ///     右键菜单点击复制: 将目标方案设为活动方案并执行复制命令.
        /// </summary>
        private void OnCopyMenuItemClick(object? sender, RoutedEventArgs e)
        {
            SolutionItemViewModel? item = ResolveContextSolution(sender);
            if (item != null && attachedMain != null)
            {
                attachedMain.ActiveSolution = item;
                ExecuteCommand(attachedMain.CopySolutionCommand);
            }
        }

        /// <summary>
        ///     右键菜单点击重置: 将目标方案设为活动方案并执行重置命令.
        /// </summary>
        private void OnResetMenuItemClick(object? sender, RoutedEventArgs e)
        {
            SolutionItemViewModel? item = ResolveContextSolution(sender);
            if (item != null && attachedMain != null)
            {
                attachedMain.ActiveSolution = item;
                ExecuteCommand(attachedMain.ResetSolutionCommand);
            }
        }

        /// <summary>
        ///     右键菜单点击删除: 对目标方案执行带确认的删除操作.
        /// </summary>
        private async void OnDeleteMenuItemClick(object? sender, RoutedEventArgs e)
        {
            SolutionItemViewModel? item = ResolveContextSolution(sender);
            if (item != null && attachedMain != null)
            {
                await attachedMain.DeleteSolutionWithConfirmAsync(item);
            }
        }

        /// <summary>
        ///     点击删除按钮: 对当前活动方案执行带确认的删除操作.
        /// </summary>
        private async void OnDeleteButtonClick(object? sender, RoutedEventArgs e)
        {
            if (attachedMain != null)
            {
                await attachedMain.DeleteSolutionWithConfirmAsync(attachedMain.ActiveSolution);
            }
        }

        /// <summary>
        ///     在命令可执行时执行该命令.
        /// </summary>
        /// <param name="command">
        ///     待执行的命令.
        /// </param>
        private static void ExecuteCommand(System.Windows.Input.ICommand command)
        {
            if (command.CanExecute(null))
            {
                command.Execute(null);
            }
        }
    }
}
