using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace HydroLibra.Views.Dialogs
{
    /// <summary>
    ///     新建 / 复制溶液命名模态对话框.
    /// </summary>
    public partial class NamingDialog : Window
    {
        private const int MaxNameLength = 48;

        /// <summary>
        ///     构造命名对话框.
        /// </summary>
        /// <param name="title">
        ///     标题.
        /// </param>
        /// <param name="defaultName">
        ///     默认名称.
        /// </param>
        public NamingDialog(string title, string defaultName)
        {
            InitializeComponent();
            FocusDismiss.Attach(this);
            Title = title;
            HeadingText.Text = title;
            NameBox.Text = defaultName;
            Opened += (_, _) =>
            {
                ViewAnimations.PlayEntrance(ContentRoot, 0, 0.96, 0, 140);
                Dispatcher.UIThread.Post(() =>
                {
                    NameBox.Focus();
                    NameBox.SelectAll();
                }, DispatcherPriority.Input);
            };
            NameBox.PropertyChanged += (_, args) =>
            {
                if (args.Property == TextBox.TextProperty)
                {
                    ErrorText.IsVisible = false;
                    NameBox.Classes.Remove("error");
                }
            };
        }

        /// <summary>
        ///     当前输入名称.
        /// </summary>
        public string SolutionName => NameBox.Text ?? string.Empty;

        private void OnConfirmClick(object? sender, RoutedEventArgs e)
        {
            Confirm();
        }

        private void OnCancelClick(object? sender, RoutedEventArgs e)
        {
            Close(null);
        }

        private void OnNameKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                Confirm();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Close(null);
                e.Handled = true;
            }
        }

        private void Confirm()
        {
            string trimmed = (NameBox.Text ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                ShowError("名称不能为空");
                return;
            }

            if (trimmed.Length > MaxNameLength)
            {
                ShowError("名称不能超过 48 个字符");
                return;
            }

            Close(trimmed);
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.IsVisible = true;
            NameBox.Classes.Add("error");
            NameBox.Focus();
        }
    }
}
