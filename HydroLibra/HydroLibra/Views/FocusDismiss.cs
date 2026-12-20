using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace HydroLibra.Views
{
    /// <summary>
    ///     点击窗口非输入区域时让文本框 / 下拉框失去焦点.
    /// </summary>
    public static class FocusDismiss
    {
        /// <summary>
        ///     为窗口附加点击空白失焦行为.
        /// </summary>
        /// <param name="window">
        ///     窗口.
        /// </param>
        public static void Attach(Window window)
        {
            window.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel, true);
        }

        private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (sender is not Window window || e.Source is not Visual source || IsInsideInput(source))
            {
                return;
            }

            IInputElement? focused = window.FocusManager?.GetFocusedElement();
            if (focused is TextBox || focused is ComboBox)
            {
                window.Focusable = true;
                window.Focus();
            }
        }

        private static bool IsInsideInput(Visual visual)
        {
            Visual? current = visual;
            while (current != null)
            {
                if (current is TextBox || current is ComboBox)
                {
                    return true;
                }

                current = current.GetVisualParent();
            }

            return false;
        }
    }
}
