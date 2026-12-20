using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace HydroLibra.Views.Dialogs
{
    /// <summary>
    ///     确认操作模态对话框.
    /// </summary>
    public partial class ConfirmDialog : Window
    {
        /// <summary>
        ///     构造确认对话框.
        /// </summary>
        /// <param name="title">
        ///     标题.
        /// </param>
        /// <param name="message">
        ///     确认消息.
        /// </param>
        /// <param name="confirmText">
        ///     确认按钮文本.
        /// </param>
        public ConfirmDialog(string title, string message, string confirmText)
        {
            InitializeComponent();
            FocusDismiss.Attach(this);
            Title = title;
            HeadingText.Text = title;
            MessageText.Text = message;
            ConfirmButton.Content = confirmText;
            Opened += (_, _) =>
            {
                ViewAnimations.PlayEntrance(ContentRoot, 0, 0.96, 0, 140);
                ConfirmButton.Focus();
            };
        }

        /// <inheritdoc />
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Escape)
            {
                Close(false);
                e.Handled = true;
            }
        }

        private void OnConfirmClick(object? sender, RoutedEventArgs e)
        {
            Close(true);
        }

        private void OnCancelClick(object? sender, RoutedEventArgs e)
        {
            Close(false);
        }
    }
}
