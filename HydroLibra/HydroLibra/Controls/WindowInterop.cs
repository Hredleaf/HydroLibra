using System;
using System.Runtime.InteropServices;

namespace HydroLibra.Controls
{
    /// <summary>
    ///     Windows 窗口坐标查询互操作封装.
    /// </summary>
    internal static class WindowInterop
    {
        /// <summary>
        ///     窗口屏幕矩形.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct NativeRect
        {
            /// <summary>
            ///     矩形左边界屏幕横坐标, 单位 px.
            /// </summary>
            internal int Left;

            /// <summary>
            ///     矩形上边界屏幕纵坐标, 单位 px.
            /// </summary>
            internal int Top;

            /// <summary>
            ///     矩形右边界屏幕横坐标, 单位 px.
            /// </summary>
            internal int Right;

            /// <summary>
            ///     矩形下边界屏幕纵坐标, 单位 px.
            /// </summary>
            internal int Bottom;
        }

        /// <summary>
        ///     屏幕像素点.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        internal struct NativePoint
        {
            /// <summary>
            ///     屏幕横坐标, 单位 px.
            /// </summary>
            internal int X;

            /// <summary>
            ///     屏幕纵坐标, 单位 px.
            /// </summary>
            internal int Y;
        }

        /// <summary>
        ///     读取窗口在屏幕坐标系中的外框矩形.
        /// </summary>
        /// <param name="windowHandle">
        ///     窗口句柄.
        /// </param>
        /// <param name="rect">
        ///     接收矩形的结构体.
        /// </param>
        /// <returns>
        ///     是否读取成功.
        /// </returns>
        [DllImport("user32.dll")]
        internal static extern bool GetWindowRect(IntPtr windowHandle, out NativeRect rect);

        /// <summary>
        ///     把窗口客户区原点转换为屏幕坐标.
        /// </summary>
        /// <param name="windowHandle">
        ///     窗口句柄.
        /// </param>
        /// <param name="point">
        ///     接收屏幕坐标的结构体.
        /// </param>
        /// <returns>
        ///     是否转换成功.
        /// </returns>
        [DllImport("user32.dll")]
        internal static extern bool ClientToScreen(IntPtr windowHandle, ref NativePoint point);
    }
}
