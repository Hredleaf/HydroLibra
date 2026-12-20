using System;
using Avalonia;
using Avalonia.Controls;
using HydroLibra.Controls;
using HydroLibra.Services;
using HydroLibra.ViewModels;

namespace HydroLibra.Views
{
    /// <summary>
    ///     独立面板窗口: 承载弹出面板视图, 负责客户区位置对齐、入场动画与关闭通知.
    /// </summary>
    public partial class PanelWindow : Window
    {
        // 所属窗口管理器, 以及弹出后希望保持一致的客户区屏幕原点.
        private readonly PanelWindowManager manager;
        private readonly PixelPoint? alignedClientOrigin;

        /// <summary>
        ///     构造独立面板窗口.
        /// </summary>
        /// <param name="panel">
        ///     面板视图模型.
        /// </param>
        /// <param name="manager">
        ///     窗口管理器.
        /// </param>
        /// <param name="alignedClientOrigin">
        ///     希望保持一致的客户区屏幕左上角像素坐标, 用于弹出后保持位置.
        /// </param>
        public PanelWindow(PanelViewModelBase panel, PanelWindowManager manager, PixelPoint? alignedClientOrigin = null)
        {
            this.manager = manager;
            this.alignedClientOrigin = alignedClientOrigin;
            Panel = panel;
            InitializeComponent();
            FocusDismiss.Attach(this);
            DataContext = panel;
            Opened += (_, _) =>
            {
                AlignClientOrigin();
                ViewAnimations.PlayEntrance(ContentRoot, 0, 0.98, 0, 150);
            };
            Closed += (_, _) => this.manager.HandleWindowClosed(this);
        }

        /// <summary>
        ///     窗口打开后通过 Win32 客户区坐标校正窗口位置, 使客户区左上角与期望屏幕坐标一致.
        /// </summary>
        private void AlignClientOrigin()
        {
            if (!alignedClientOrigin.HasValue)
            {
                return;
            }

            IntPtr handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            WindowInterop.NativePoint origin = new WindowInterop.NativePoint();
            if (!WindowInterop.ClientToScreen(handle, ref origin))
            {
                return;
            }

            int deltaX = alignedClientOrigin.Value.X - origin.X;
            int deltaY = alignedClientOrigin.Value.Y - origin.Y;
            if (deltaX != 0 || deltaY != 0)
            {
                Position = new PixelPoint(Position.X + deltaX, Position.Y + deltaY);
            }
        }

        /// <summary>
        ///     面板视图模型.
        /// </summary>
        public PanelViewModelBase Panel { get; }

        /// <summary>
        ///     是否为程序主动关闭.
        /// </summary>
        public bool IsProgrammaticClose { get; private set; }

        /// <summary>
        ///     程序主动关闭窗口, 不触发用户关闭逻辑.
        /// </summary>
        public void CloseProgrammatically()
        {
            IsProgrammaticClose = true;
            Close();
        }
    }
}
