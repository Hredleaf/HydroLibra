using System;
using System.Linq;
using Avalonia;
using HydroLibra.Verification;

namespace HydroLibra.Desktop
{
    /// <summary>
    ///     桌面应用入口: 支持无界面自检模式与 Avalonia 桌面生命周期启动.
    /// </summary>
    internal sealed class Program
    {
        /// <summary>
        ///     应用程序入口.
        /// </summary>
        /// <param name="args">
        ///     命令行参数.
        /// </param>
        /// <returns>
        ///     进程退出码.
        /// </returns>
        [STAThread]
        public static int Main(string[] args)
        {
            if (args != null && args.Any(argument => string.Equals(argument, "--self-test", StringComparison.OrdinalIgnoreCase)))
            {
                Console.OutputEncoding = System.Text.Encoding.UTF8;
                return EngineSelfTest.Run();
            }

            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args ?? Array.Empty<string>());
        }

        /// <summary>
        ///     构建 Avalonia 应用配置, 同时供可视化设计器使用.
        /// </summary>
        /// <returns>
        ///     应用构建器.
        /// </returns>
        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder
                .Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace();
        }
    }
}
