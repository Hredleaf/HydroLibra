using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using HydroLibra.Models;
using HydroLibra.ViewModels;
using HydroLibra.Views;

namespace HydroLibra.Services
{
    /// <summary>
    ///     独立窗口创建、关闭与返回协调. 用户关闭独立窗口不会自动停靠.
    /// </summary>
    public sealed class PanelWindowManager
    {
        private readonly MainWindowViewModel mainViewModel;
        private readonly Dictionary<PanelViewModelBase, PanelWindow> windows = new Dictionary<PanelViewModelBase, PanelWindow>();
        private readonly Dictionary<PanelViewModelBase, (double Width, double Height)> savedSizes = new Dictionary<PanelViewModelBase, (double, double)>();
        private MainWindow? mainWindow;
        private int cascadeIndex;

        /// <summary>
        ///     构造独立窗口管理器.
        /// </summary>
        /// <param name="mainViewModel">
        ///     主视图模型.
        /// </param>
        public PanelWindowManager(MainWindowViewModel mainViewModel)
        {
            this.mainViewModel = mainViewModel;
        }

        /// <summary>
        ///     绑定主窗口.
        /// </summary>
        /// <param name="window">
        ///     主窗口.
        /// </param>
        public void Attach(MainWindow window)
        {
            mainWindow = window;
        }

        /// <summary>
        ///     以独立窗口显示面板.
        /// </summary>
        /// <param name="panel">
        ///     面板视图模型.
        /// </param>
        public void ShowDetached(PanelViewModelBase panel, bool alignToRightView = false)
        {
            if (windows.TryGetValue(panel, out PanelWindow? existing))
            {
                existing.Activate();
                return;
            }

            PixelPoint? dockedOrigin = null;
            double dockedWidth = 0;
            double dockedHeight = 0;
            bool isDocked = ReferenceEquals(mainViewModel.PanelHost.DockedPanel, panel);
            if (isDocked || alignToRightView)
            {
                if (mainWindow != null && mainWindow.TryGetDockedPanelScreenRect(out PixelPoint origin, out double width, out double height, out _))
                {
                    dockedOrigin = origin;
                    dockedWidth = width;
                    dockedHeight = height;
                }

                if (isDocked)
                {
                    mainViewModel.PanelHost.Clear();
                }
            }

            panel.IsDetached = true;
            CreateWindow(panel, dockedOrigin, dockedWidth, dockedHeight);
            mainViewModel.UpdateCanDock();
            mainViewModel.RaisePanelActiveStates();
            mainViewModel.RaiseLayoutChanged();
        }

        /// <summary>
        ///     程序化关闭独立窗口, 不触发用户关闭逻辑.
        /// </summary>
        /// <param name="panel">
        ///     面板视图模型.
        /// </param>
        public void CloseDetached(PanelViewModelBase panel)
        {
            if (windows.TryGetValue(panel, out PanelWindow? window))
            {
                TrySaveSize(panel, window);
                windows.Remove(panel);
                window.CloseProgrammatically();
            }
        }

        /// <summary>
        ///     将独立窗口中的面板 / 图像视图返回主窗口右侧.
        ///     仅在主窗口当前没有右侧面板时执行, 只关闭当前窗口.
        /// </summary>
        /// <param name="panel">
        ///     面板视图模型.
        /// </param>
        public void ReturnToMain(PanelViewModelBase panel)
        {
            if (!mainViewModel.PanelHost.CanDock)
            {
                mainViewModel.UpdateCanDock();
                return;
            }

            if (!windows.ContainsKey(panel))
            {
                return;
            }

            TrySaveSize(panel, windows[panel]);
            PanelWindow window = windows[panel];
            windows.Remove(panel);
            window.CloseProgrammatically();
            panel.IsDetached = false;
            if (panel is ChartViewModel chart)
            {
                mainViewModel.PromoteExtraChartToMain(chart);
                return;
            }

            mainViewModel.PanelHost.Dock(panel);
            mainViewModel.UpdateCanDock();
            mainViewModel.RaisePanelActiveStates();
            mainViewModel.RaiseLayoutChanged();
        }

        /// <summary>
        ///     用户关闭独立窗口时处理: 只关闭窗口, 绝不自动停靠.
        /// </summary>
        /// <param name="window">
        ///     窗口.
        /// </param>
        public void HandleWindowClosed(PanelWindow window)
        {
            PanelViewModelBase panel = window.Panel;
            TrySaveSize(panel, window);
            if (windows.TryGetValue(panel, out PanelWindow? tracked) && ReferenceEquals(tracked, window))
            {
                windows.Remove(panel);
            }

            if (panel is ChartViewModel)
            {
                savedSizes.Remove(panel);
            }

            if (window.IsProgrammaticClose)
            {
                return;
            }

            if (panel is ChartViewModel chart)
            {
                mainViewModel.HandleDetachedChartClosed(chart);
                return;
            }

            panel.IsDetached = false;
            mainViewModel.UpdateCanDock();
            mainViewModel.RaisePanelActiveStates();
        }

        /// <summary>
        ///     获取当前最适合作为弹窗宿主的窗口.
        /// </summary>
        /// <returns>
        ///     活动独立窗口或主窗口.
        /// </returns>
        public Window? GetNoticeOwner()
        {
            foreach (PanelWindow window in windows.Values)
            {
                if (window.IsVisible && window.IsActive)
                {
                    return window;
                }
            }

            return mainWindow;
        }

        /// <summary>
        ///     强制关闭全部独立窗口.
        /// </summary>
        public void CloseAll()
        {
            List<PanelWindow> list = new List<PanelWindow>(windows.Values);
            windows.Clear();
            foreach (PanelWindow window in list)
            {
                try
                {
                    window.CloseProgrammatically();
                }
                catch (Exception)
                {
                }
            }
        }

        private void TrySaveSize(PanelViewModelBase panel, PanelWindow window)
        {
            if (window.Width > 0 && window.Height > 0 && double.IsFinite(window.Width) && double.IsFinite(window.Height))
            {
                savedSizes[panel] = (window.Width, window.Height);
            }
        }

        private void CreateWindow(PanelViewModelBase panel, PixelPoint? dockedOrigin, double dockedWidth, double dockedHeight)
        {
            PanelWindow window = new PanelWindow(panel, this, dockedOrigin);

            (double width, double height) = panel.Kind switch
            {
                PanelKind.Operation => (480.0, 780.0),
                PanelKind.Concentration => (820.0, 720.0),
                PanelKind.Settings => (520.0, 680.0),
                PanelKind.Chart => (860.0, 700.0),
                _ => (720.0, 620.0)
            };
            if (savedSizes.TryGetValue(panel, out (double Width, double Height) saved) && saved.Width > 0 && saved.Height > 0)
            {
                width = saved.Width;
                height = saved.Height;
            }

            if (dockedOrigin.HasValue && dockedWidth > 80 && dockedHeight > 80)
            {
                width = dockedWidth;
                height = dockedHeight;
            }

            window.Width = width;
            window.Height = height;
            window.MinWidth = Math.Min(width, 440);
            window.MinHeight = Math.Min(height, 380);
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            if (dockedOrigin.HasValue && dockedWidth > 80 && dockedHeight > 80)
            {
                window.Position = dockedOrigin.Value;
            }
            else
            {
                double offset = 48 + cascadeIndex * 28;
                cascadeIndex = (cascadeIndex + 1) % 6;
                double baseX = mainWindow?.Position.X ?? 100;
                double baseY = mainWindow?.Position.Y ?? 100;
                window.Position = new PixelPoint((int)(baseX + offset), (int)(baseY + offset));
            }

            windows[panel] = window;
            if (mainWindow != null)
            {
                window.Show(mainWindow);
            }
            else
            {
                window.Show();
            }
        }

    }
}
