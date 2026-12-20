using Avalonia;
using Avalonia.Controls;

namespace HydroLibra.Controls
{
    /// <summary>
    ///     分段切换按钮: IsActive 驱动样式与滑动指示条.
    /// </summary>
    public sealed class SegmentButton : Button
    {
        /// <summary>
        ///     是否处于激活状态.
        /// </summary>
        public static readonly StyledProperty<bool> IsActiveProperty =
            AvaloniaProperty.Register<SegmentButton, bool>(nameof(IsActive));

        /// <summary>
        ///     是否处于激活状态.
        /// </summary>
        public bool IsActive
        {
            get => GetValue(IsActiveProperty);
            set => SetValue(IsActiveProperty, value);
        }

        /// <inheritdoc />
        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsActiveProperty)
            {
                bool active = change.GetNewValue<bool>();
                if (active)
                {
                    if (!Classes.Contains("active"))
                    {
                        Classes.Add("active");
                    }
                }
                else
                {
                    Classes.Remove("active");
                }
            }
        }
    }
}
