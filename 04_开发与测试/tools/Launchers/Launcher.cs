using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var root = AppDomain.CurrentDomain.BaseDirectory;
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var defaultDesktopHome = Path.Combine(localAppData, "AxisLabSuite", "Simulator-2.1");

#if LAUNCH_WPF
        const string appTitle = "AxisLab WPF 上位机";
        var targetExe = Path.Combine(root, "apps", "Wpf", "AxisLab.WpfDemo.exe");
        var defaultWpfData = Path.Combine(localAppData, "AxisLabSuite", "Controller");
#else
        const string appTitle = "AxisLab 仿真器";
        var targetExe = Path.Combine(root, "apps", "Simulator", "AxisLab.exe");
#endif

        if (!File.Exists(targetExe))
        {
            MessageBox.Show(
                "未找到可执行程序：\n" + targetExe + "\n\n请先在项目根目录运行 04_开发与测试\\scripts\\build.ps1 完成构建。",
                appTitle,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        var psi = new ProcessStartInfo(targetExe)
        {
            WorkingDirectory = Path.GetDirectoryName(targetExe),
            UseShellExecute = false
        };

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AXISLAB_DESKTOP_HOME")))
            psi.EnvironmentVariables["AXISLAB_DESKTOP_HOME"] = defaultDesktopHome;

#if LAUNCH_WPF
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AXISLAB_WPF_DATA")))
            psi.EnvironmentVariables["AXISLAB_WPF_DATA"] = defaultWpfData;
#else
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AXISLAB_MODBUS_PORT")))
            psi.EnvironmentVariables["AXISLAB_MODBUS_PORT"] = "0";
#endif

        if (args.Length > 0)
            psi.Arguments = string.Join(" ", Array.ConvertAll(args, QuoteArg));

        try
        {
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            MessageBox.Show("启动失败：\n" + ex.Message, appTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static string QuoteArg(string arg)
    {
        if (string.IsNullOrEmpty(arg) || arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
            return arg;
        return "\"" + arg.Replace("\"", "\\\"") + "\"";
    }
}
