using System;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using HydroLibra.Models;

namespace HydroLibra.ViewModels
{
    /// <summary>
    ///     侧面板视图模型基类.
    /// </summary>
    public abstract class PanelViewModelBase : ViewModelBase
    {
        private string title = string.Empty;
        private string subtitle = string.Empty;
        private bool isDetached;
        private bool canDockToMain;
        private bool isTransient;
        private bool canPopOut = true;

        /// <summary>
        ///     构造面板基类.
        /// </summary>
        protected PanelViewModelBase()
        {
            PopOutCommand = new RelayCommand(() => RequestPopOut?.Invoke(this));
            DockToMainCommand = new RelayCommand(() => RequestDockToMain?.Invoke(this));
            CloseCommand = new RelayCommand(() => RequestClose?.Invoke(this));
        }

        /// <summary>
        ///     弹出为独立窗口请求.
        /// </summary>
        public Action<PanelViewModelBase>? RequestPopOut { get; set; }

        /// <summary>
        ///     停靠回主窗口请求.
        /// </summary>
        public Action<PanelViewModelBase>? RequestDockToMain { get; set; }

        /// <summary>
        ///     关闭停靠视图请求.
        /// </summary>
        public Action<PanelViewModelBase>? RequestClose { get; set; }

        /// <summary>
        ///     面板类型.
        /// </summary>
        public abstract PanelKind Kind { get; }

        /// <summary>
        ///     面板标题.
        /// </summary>
        public string Title
        {
            get => title;
            protected set => SetProperty(ref title, value);
        }

        /// <summary>
        ///     面板副标题.
        /// </summary>
        public string Subtitle
        {
            get => subtitle;
            protected set
            {
                if (SetProperty(ref subtitle, value))
                {
                    OnPropertyChanged(nameof(HasSubtitle));
                }
            }
        }

        /// <summary>
        ///     是否有副标题.
        /// </summary>
        public bool HasSubtitle => !string.IsNullOrEmpty(subtitle);

        /// <summary>
        ///     是否独立显示.
        /// </summary>
        public bool IsDetached
        {
            get => isDetached;
            set
            {
                if (SetProperty(ref isDetached, value))
                {
                    OnPropertyChanged(nameof(WindowTitle));
                    OnPropertyChanged(nameof(IsDocked));
                    OnPropertyChanged(nameof(CanPopOut));
                }
            }
        }

        /// <summary>
        ///     是否停靠在主窗口右侧.
        /// </summary>
        public bool IsDocked => !isDetached && IsDockedInMain;

        /// <summary>
        ///     是否停靠在主窗口右侧, 由宿主设置.
        /// </summary>
        public bool IsDockedInMain { get; set; }

        /// <summary>
        ///     是否可以弹出为独立窗口.
        /// </summary>
        public bool CanPopOut
        {
            get => canPopOut;
            private set => SetProperty(ref canPopOut, value);
        }

        /// <summary>
        ///     更新弹出可用性.
        /// </summary>
        /// <param name="value">
        ///     是否可用.
        /// </param>
        public void SetCanPopOut(bool value)
        {
            CanPopOut = value;
        }

        /// <summary>
        ///     是否可以停靠回主窗口.
        /// </summary>
        public bool CanDockToMain
        {
            get => canDockToMain;
            set
            {
                if (SetProperty(ref canDockToMain, value))
                {
                    OnPropertyChanged(nameof(DockToMainToolTip));
                }
            }
        }

        /// <summary>
        ///     返回主窗口按钮提示.
        /// </summary>
        public string DockToMainToolTip => canDockToMain ? "返回主窗口" : "主窗口已有右侧面板，请先关闭或弹出它";

        /// <summary>
        ///     是否为图像面板.
        /// </summary>
        public bool IsChartPanel => Kind == PanelKind.Chart;

        /// <summary>
        ///     新建图像窗口命令.
        /// </summary>
        public ICommand? NewImageWindowCommand { get; protected set; }

        /// <summary>
        ///     是否为额外独立图像窗口.
        /// </summary>
        public bool IsTransient
        {
            get => isTransient;
            set => SetProperty(ref isTransient, value);
        }

        /// <summary>
        ///     独立窗口标题.
        /// </summary>
        public string WindowTitle => string.IsNullOrEmpty(Title) ? "HydroLibra" : "HydroLibra · " + Title;

        /// <summary>
        ///     弹出独立窗口命令.
        /// </summary>
        public ICommand PopOutCommand { get; }

        /// <summary>
        ///     停靠回主窗口命令.
        /// </summary>
        public ICommand DockToMainCommand { get; }

        /// <summary>
        ///     关闭停靠视图命令.
        /// </summary>
        public ICommand CloseCommand { get; }
    }
}
