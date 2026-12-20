using System;
using System.Collections.Generic;
using System.Diagnostics;
using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace HydroLibra.Views
{
    /// <summary>
    ///     界面动画取消句柄.
    /// </summary>
    internal sealed class AnimationHandle
    {
        /// <summary>
        ///     是否已被取消, 调度器在下一帧跳过并移除已取消的动画.
        /// </summary>
        internal bool Cancelled { get; set; }

        /// <summary>
        ///     取消动画.
        /// </summary>
        internal void Stop()
        {
            Cancelled = true;
        }
    }

    /// <summary>
    ///     共享 UI 帧调度器: 所有轻量补间动画共用一个定时器, 空闲时自动停止.
    /// </summary>
    internal static class UiAnimationScheduler
    {
        /// <summary>
        ///     单条补间动画的调度条目: 记录取消句柄、时长、起始时间与进度回调.
        /// </summary>
        private sealed class Entry
        {
            /// <summary>
            ///     构造动画调度条目.
            /// </summary>
            /// <param name="handle">
            ///     取消句柄.
            /// </param>
            /// <param name="durationMilliseconds">
            ///     动画时长, 单位 ms.
            /// </param>
            /// <param name="startSeconds">
            ///     起始时刻, 单位 s.
            /// </param>
            /// <param name="onProgress">
            ///     进度回调, 参数范围 0 到 1.
            /// </param>
            internal Entry(AnimationHandle handle, double durationMilliseconds, double startSeconds, Action<double> onProgress)
            {
                Handle = handle;
                DurationMilliseconds = durationMilliseconds;
                StartSeconds = startSeconds;
                OnProgress = onProgress;
            }

            /// <summary>
            ///     动画取消句柄.
            /// </summary>
            internal AnimationHandle Handle { get; }

            /// <summary>
            ///     动画时长, 单位 ms.
            /// </summary>
            internal double DurationMilliseconds { get; }

            /// <summary>
            ///     动画起始时刻, 单位 s.
            /// </summary>
            internal double StartSeconds { get; }

            /// <summary>
            ///     进度回调.
            /// </summary>
            internal Action<double> OnProgress { get; }

            /// <summary>
            ///     本帧结束后是否应移除该条目.
            /// </summary>
            internal bool Finished { get; set; }
        }

        // 当前活跃动画条目列表、共享帧定时器、单调时钟与运行标记.
        private static readonly List<Entry> entries = new List<Entry>();
        private static readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        private static readonly Stopwatch clock = Stopwatch.StartNew();
        private static bool running;

        /// <summary>
        ///     静态构造函数: 绑定定时器帧回调.
        /// </summary>
        static UiAnimationScheduler()
        {
            timer.Tick += (_, _) => OnTick();
        }

        /// <summary>
        ///     注册一条补间动画并按需启动共享定时器, 时长为 0 或负数时立即以进度 1 完成.
        /// </summary>
        /// <param name="durationMilliseconds">
        ///     动画时长, 单位 ms.
        /// </param>
        /// <param name="onProgress">
        ///     进度回调, 参数范围 0 到 1.
        /// </param>
        /// <returns>
        ///     可用于取消动画的句柄.
        /// </returns>
        internal static AnimationHandle Start(double durationMilliseconds, Action<double> onProgress)
        {
            AnimationHandle handle = new AnimationHandle();
            if (durationMilliseconds <= 0)
            {
                onProgress(1);
                handle.Stop();
                return handle;
            }

            entries.Add(new Entry(handle, durationMilliseconds, clock.Elapsed.TotalSeconds, onProgress));
            if (!running)
            {
                running = true;
                timer.Start();
            }

            return handle;
        }

        /// <summary>
        ///     每帧推进全部活跃动画的进度并回调, 压缩移除已完成或已取消的条目, 无剩余动画时停止定时器.
        /// </summary>
        private static void OnTick()
        {
            double now = clock.Elapsed.TotalSeconds;
            int count = entries.Count;
            for (int index = 0; index < count; index++)
            {
                Entry entry = entries[index];
                if (entry.Handle.Cancelled)
                {
                    entry.Finished = true;
                    continue;
                }

                double progress = Math.Clamp((now - entry.StartSeconds) * 1000.0 / entry.DurationMilliseconds, 0, 1);
                entry.OnProgress(progress);
                if (progress >= 1)
                {
                    entry.Finished = true;
                }
            }

            int write = 0;
            for (int read = 0; read < count; read++)
            {
                Entry entry = entries[read];
                if (!entry.Finished && !entry.Handle.Cancelled)
                {
                    entries[write++] = entry;
                }
            }

            if (write < count)
            {
                entries.RemoveRange(write, count - write);
            }

            if (entries.Count == 0)
            {
                timer.Stop();
                running = false;
            }
        }
    }

    /// <summary>
    ///     轻量界面过渡动画辅助: 淡入、缩放与位移, 不阻塞输入.
    /// </summary>
    public static class ViewAnimations
    {
        // 共享的三次缓出曲线实例.
        private static readonly CubicEaseOut Ease = new CubicEaseOut();

        /// <summary>
        ///     播放淡入 + 缩放 / 位移动画.
        /// </summary>
        /// <param name="root">
        ///     目标控件.
        /// </param>
        /// <param name="fromOpacity">
        ///     起始透明度.
        /// </param>
        /// <param name="fromScale">
        ///     起始缩放.
        /// </param>
        /// <param name="fromOffsetY">
        ///     起始垂直位移, 单位 px.
        /// </param>
        /// <param name="durationMilliseconds">
        ///     时长, 单位 ms.
        /// </param>
        public static void PlayEntrance(Control? root, double fromOpacity, double fromScale, double fromOffsetY, int durationMilliseconds)
        {
            if (root == null)
            {
                return;
            }

            ScaleTransform scale = new ScaleTransform(fromScale, fromScale);
            TranslateTransform translate = new TranslateTransform(0, fromOffsetY);
            TransformGroup group = new TransformGroup();
            group.Children.Add(scale);
            group.Children.Add(translate);
            root.RenderTransformOrigin = RelativePoint.Center;
            root.RenderTransform = group;
            root.Opacity = fromOpacity;
            if (durationMilliseconds <= 0)
            {
                root.Opacity = 1;
                scale.ScaleX = 1;
                scale.ScaleY = 1;
                translate.Y = 0;
                return;
            }

            UiAnimationScheduler.Start(durationMilliseconds, progress =>
            {
                if (progress >= 1)
                {
                    root.Opacity = 1;
                    scale.ScaleX = 1;
                    scale.ScaleY = 1;
                    translate.Y = 0;
                    return;
                }

                double eased = Ease.Ease(progress);
                root.Opacity = fromOpacity + (1 - fromOpacity) * eased;
                double scaleValue = fromScale + (1 - fromScale) * eased;
                scale.ScaleX = scaleValue;
                scale.ScaleY = scaleValue;
                translate.Y = fromOffsetY * (1 - eased);
            });
        }

        /// <summary>
        ///     以非线性缓出曲线把数值从起点过渡到终点.
        /// </summary>
        /// <param name="from">
        ///     起始值.
        /// </param>
        /// <param name="to">
        ///     终点值.
        /// </param>
        /// <param name="durationMilliseconds">
        ///     时长, 单位 ms.
        /// </param>
        /// <param name="apply">
        ///     应用当前值的回调.
        /// </param>
        public static void AnimateValue(double from, double to, int durationMilliseconds, Action<double> apply)
        {
            if (durationMilliseconds <= 0 || Math.Abs(to - from) < 1e-9)
            {
                apply(to);
                return;
            }

            UiAnimationScheduler.Start(durationMilliseconds, progress =>
            {
                if (progress >= 1)
                {
                    apply(to);
                    return;
                }

                double eased = Ease.Ease(progress);
                apply(from + (to - from) * eased);
            });
        }
    }
}
