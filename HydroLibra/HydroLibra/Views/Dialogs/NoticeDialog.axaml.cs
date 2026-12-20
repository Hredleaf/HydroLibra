using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace HydroLibra.Views.Dialogs
{
    /// <summary>
    ///     提示弹窗: 所有操作反馈与错误提示统一使用模态弹窗展示.
    /// </summary>
    public partial class NoticeDialog : Window
    {
        /// <summary>
        ///     构造提示弹窗.
        /// </summary>
        /// <param name="message">
        ///     提示内容.
        /// </param>
        /// <param name="isError">
        ///     是否为错误提示.
        /// </param>
        public NoticeDialog(string message, bool isError)
        {
            InitializeComponent();
            FocusDismiss.Attach(this);
            Title = isError ? "提示 · 错误" : "提示";
            HeadingText.Text = isError ? "操作未完成" : "提示";
            HeadingText.Classes.Add(isError ? "danger" : "accent");
            MessageText.Text = message;
            Opened += (_, _) =>
            {
                ViewAnimations.PlayEntrance(ContentRoot, 0, 0.96, 0, 140);
                OkButton.Focus();
            };
        }

        /// <inheritdoc />
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key == Key.Escape || e.Key == Key.Enter)
            {
                Close();
                e.Handled = true;
            }
        }

        private void OnOkClick(object? sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
