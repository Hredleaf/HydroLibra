using HydroLibra.Models;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     主窗口右侧面板停靠宿主.
    /// </summary>
    public sealed class PanelHostViewModel : ViewModelBase
    {
        private PanelViewModelBase? dockedPanel;

        /// <summary>
        ///     当前停靠面板.
        /// </summary>
        public PanelViewModelBase? DockedPanel
        {
            get => dockedPanel;
            private set
            {
                if (SetProperty(ref dockedPanel, value))
                {
                    OnPropertyChanged(nameof(HasDockedPanel));
                    OnPropertyChanged(nameof(ActivePanelKind));
                    OnPropertyChanged(nameof(CanDock));
                }
            }
        }

        /// <summary>
        ///     是否有面板停靠.
        /// </summary>
        public bool HasDockedPanel => dockedPanel != null;

        /// <summary>
        ///     当前停靠面板类型.
        /// </summary>
        public PanelKind? ActivePanelKind => dockedPanel?.Kind;

        /// <summary>
        ///     是否还可以停靠新面板.
        /// </summary>
        public bool CanDock => dockedPanel == null;

        /// <summary>
        ///     停靠面板, 替换已有面板.
        /// </summary>
        /// <param name="panel">
        ///     面板视图模型.
        /// </param>
        public void Dock(PanelViewModelBase panel)
        {
            if (ReferenceEquals(dockedPanel, panel))
            {
                return;
            }

            if (dockedPanel != null)
            {
                dockedPanel.IsDockedInMain = false;
                OnPropertyChanged(nameof(DockedPanel));
            }

            panel.IsDetached = false;
            panel.IsDockedInMain = true;
            DockedPanel = panel;
        }

        /// <summary>
        ///     清空停靠面板.
        /// </summary>
        public void Clear()
        {
            PanelViewModelBase? previous = dockedPanel;
            if (previous != null)
            {
                previous.IsDockedInMain = false;
                DockedPanel = null;
            }
        }
    }
}
