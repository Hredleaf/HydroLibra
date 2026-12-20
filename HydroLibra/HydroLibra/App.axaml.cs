using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using HydroLibra.ViewModels;
using HydroLibra.Views;

namespace HydroLibra
{
    /// <summary>
    ///     应用程序定义.
    /// </summary>
    public partial class App : Application
    {
        /// <inheritdoc />
        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
            MenuBase.OpenedEvent.AddClassHandler<ContextMenu>((menu, _) => ViewAnimations.PlayEntrance(menu, 0, 0.97, 4, 120));

#if DEBUG
            this.AttachDeveloperTools();
#endif
        }

        /// <inheritdoc />
        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktopLifetime)
            {
                MainWindowViewModel viewModel = new MainWindowViewModel();
                desktopLifetime.MainWindow = new MainWindow
                {
                    DataContext = viewModel
                };
            }

            base.OnFrameworkInitializationCompleted();
        }
    }
}
