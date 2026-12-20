using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace HydroLibra.Controls
{
    /// <summary>
    ///     界面主题资源与排版字体访问辅助: 统一画刷回退和字体定义.
    /// </summary>
    internal static class UiThemeResources
    {
        /// <summary>
        ///     界面常规文本字体.
        /// </summary>
        internal static readonly Typeface UiTypeface = new Typeface(new FontFamily("Microsoft YaHei UI, Segoe UI Variable, Segoe UI"));

        /// <summary>
        ///     等宽文本字体, 用于数值与化学式.
        /// </summary>
        internal static readonly Typeface MonoTypeface = new Typeface(new FontFamily("Cascadia Mono, Consolas, Courier New"));

        /// <summary>
        ///     从主题资源读取画刷, 缺失时使用指定颜色作为回退.
        /// </summary>
        /// <param name="owner">
        ///     用于查找资源的控件.
        /// </param>
        /// <param name="key">
        ///     资源键.
        /// </param>
        /// <param name="fallback">
        ///     回退颜色.
        /// </param>
        /// <returns>
        ///     主题画刷或回退画刷.
        /// </returns>
        internal static IBrush FindBrush(StyledElement owner, string key, Color fallback)
        {
            if (owner.TryFindResource(key, out object? value) && value is IBrush brush)
            {
                return brush;
            }

            return new SolidColorBrush(fallback);
        }
    }
}
