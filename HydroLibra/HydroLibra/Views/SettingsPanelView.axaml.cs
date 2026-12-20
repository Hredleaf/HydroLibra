using Avalonia.Controls;
using Avalonia.Input;
using HydroLibra.ViewModels;

namespace HydroLibra.Views
{
    /// <summary>
    ///     设置面板视图.
    /// </summary>
    public partial class SettingsPanelView : UserControl
    {
        /// <summary>
        ///     构建设置面板视图.
        /// </summary>
        public SettingsPanelView()
        {
            InitializeComponent();
            AttachedToVisualTree += (_, _) => ViewAnimations.PlayEntrance(RootContent, 0, 1, 8, 180);
        }

        /// <summary>
        ///     设置项输入框按键处理: 回车时提交文本输入.
        /// </summary>
        private void OnInputKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                (DataContext as SettingsPanelViewModel)?.CommitTextInputs();
                e.Handled = true;
            }
        }

        /// <summary>
        ///     设置项输入框失焦时提交文本输入.
        /// </summary>
        private void OnInputLostFocus(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            (DataContext as SettingsPanelViewModel)?.CommitTextInputs();
        }
    }
}
