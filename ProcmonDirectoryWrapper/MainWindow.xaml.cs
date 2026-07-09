using System;
using System.Net;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using ProcmonDirectoryWrapper.Models;
using ProcmonDirectoryWrapper.Services;

namespace ProcmonDirectoryWrapper
{
    /// <summary>
    /// Main window code-behind: handles UI events, state management, and orchestrates
    /// ProcmonService / CsvParserService calls.
    /// </summary>
    public partial class MainWindow : Window
    {
        // ── State ──────────────────────────────────────────────
        private enum AppState
        {
            Idle,
            Capturing,
            Stopping,
            Converting,
            Displaying
        }

        private AppState _state = AppState.Idle;
        private ProcmonService _procmonService;
        private readonly CsvParserService _csvParser = new CsvParserService();
        private List<ProcmonEntry> _currentResults;

        // ── Initialization ─────────────────────────────────────
        public MainWindow()
        {
            InitializeComponent();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Store Procmon.exe in the same directory as the wrapper
            string appDir = AppDomain.CurrentDomain.BaseDirectory;
            string procmonPath = Path.Combine(appDir, "Procmon.exe");

            _procmonService = new ProcmonService(procmonPath);

            if (!_procmonService.Exists)
            {
                SetEnvBanner(false, "首次运行：正在从微软官方安全下载 Procmon.exe...");
                BtnStart.IsEnabled = false;
                
                try
                {
                    // Ensure TLS 1.2 is enabled for modern HTTPS
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    using (var client = new WebClient())
                    {
                        await client.DownloadFileTaskAsync(new Uri("https://live.sysinternals.com/Procmon.exe"), procmonPath);
                    }
                }
                catch (Exception ex)
                {
                    SetEnvBanner(false, string.Format("下载 Procmon.exe 失败，请手动下载放到同级目录：{0}", ex.Message));
                    return;
                }
            }

            // Environment check
            if (_procmonService.Exists)
            {
                SetEnvBanner(true, "✔ 已就绪 (合法调用官方 Procmon.exe，静默虚拟桌面模式)");
                BtnStart.IsEnabled = true; // explicitly enable because it might have been disabled
            }
            else
            {
                SetEnvBanner(false, "✖ 未能找到 Procmon.exe");
                BtnStart.IsEnabled = false;
            }
        }

        // ── Environment Banner ─────────────────────────────────
        private void SetEnvBanner(bool ok, string message)
        {
            if (ok)
            {
                EnvCheckBanner.Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x3A, 0x2E)); // dark green
                EnvCheckIcon.Foreground = FindResource("AccentGreen") as Brush;
                EnvCheckText.Text = message;
            }
            else
            {
                EnvCheckBanner.Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x1E, 0x2E)); // dark red
                EnvCheckIcon.Foreground = FindResource("AccentRed") as Brush;
                EnvCheckText.Text = message;
            }
        }

        // ── Browse Button ──────────────────────────────────────
        private void BtnBrowse_Click(object sender, RoutedEventArgs e)
        {
            // WPF doesn't have FolderBrowserDialog natively; use Windows Forms interop
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "选择要监控的目标目录";
                dialog.ShowNewFolderButton = false;

                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    TxtTargetDir.Text = dialog.SelectedPath;
                }
            }
        }

        // ── Start Monitoring ───────────────────────────────────
        private async void BtnStart_Click(object sender, RoutedEventArgs e)
        {
            // Validate target directory
            string targetDir = TxtTargetDir.Text.Trim();
            if (string.IsNullOrEmpty(targetDir))
            {
                MessageBox.Show("请先输入或选择一个目标监控目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!Directory.Exists(targetDir))
            {
                MessageBox.Show(string.Format("目录不存在：{0}", targetDir), "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            try
            {
                TransitionTo(AppState.Capturing);
                await Task.Run(() => _procmonService.StartCapture());
                SetStatus("● 正在监控中… 操作目标目录后点击【停止监控】");
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format("启动 Procmon 失败：\n{0}", ex.Message), "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                TransitionTo(AppState.Idle);
            }
        }

        // ── Stop Monitoring ────────────────────────────────────
        private async void BtnStop_Click(object sender, RoutedEventArgs e)
        {
            string targetDir = TxtTargetDir.Text.Trim();

            try
            {
                // Step 1: Stop capture
                TransitionTo(AppState.Stopping);
                SetStatus("正在停止 Procmon…");
                await _procmonService.StopCaptureAsync();

                // Step 2: Convert PML to CSV
                TransitionTo(AppState.Converting);
                SetStatus("正在将 PML 转换为 CSV（可能需要较长时间）…");
                await _procmonService.ConvertToCsvAsync(180); // 3 min timeout

                // Step 3: Parse and filter CSV
                TransitionTo(AppState.Displaying);
                SetStatus("正在解析和过滤 CSV 数据…");
                string csvOutputPath = _procmonService.CsvOutputPath;
                _currentResults = await Task.Run(() =>
                    _csvParser.ParseAndFilter(csvOutputPath, targetDir));

                // Step 4: Display results
                DataGridResults.ItemsSource = _currentResults;
                TxtRecordCount.Text = string.Format("共 {0} 条记录", _currentResults.Count);
                BtnExport.IsEnabled = _currentResults.Count > 0;

                TransitionTo(AppState.Idle);
                SetStatus(string.Format("完成！共过滤出 {0} 条匹配记录。", _currentResults.Count));
            }
            catch (FileNotFoundException fnf)
            {
                MessageBox.Show(string.Format("文件未找到：\n{0}", fnf.Message), "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                TransitionTo(AppState.Idle);
                SetStatus("操作失败 — 文件未找到。");
            }
            catch (TimeoutException tex)
            {
                MessageBox.Show(tex.Message, "超时", MessageBoxButton.OK, MessageBoxImage.Warning);
                TransitionTo(AppState.Idle);
                SetStatus("操作失败 — CSV 转换超时。");
            }
            catch (Exception ex)
            {
                MessageBox.Show(string.Format("处理失败：\n{0}", ex.Message), "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                TransitionTo(AppState.Idle);
                SetStatus("操作失败。");
            }
        }

        // ── Export to CSV ──────────────────────────────────────
        private void BtnExport_Click(object sender, RoutedEventArgs e)
        {
            if (_currentResults == null || _currentResults.Count == 0)
            {
                MessageBox.Show("没有可导出的数据。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dlg = new SaveFileDialog
            {
                Title = "导出过滤结果",
                Filter = "CSV 文件 (*.csv)|*.csv",
                DefaultExt = ".csv",
                FileName = string.Format("procmon_filtered_{0}.csv", DateTime.Now.ToString("yyyyMMdd_HHmmss"))
            };

            if (dlg.ShowDialog() == true)
            {
                try
                {
                    CsvParserService.ExportToCsv(_currentResults, dlg.FileName);
                    MessageBox.Show(
                        string.Format("已成功导出 {0} 条记录到：\n{1}", _currentResults.Count, dlg.FileName),
                        "导出成功", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(string.Format("导出失败：\n{0}", ex.Message), "错误", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        // ── State Machine ──────────────────────────────────────
        private void TransitionTo(AppState newState)
        {
            _state = newState;

            switch (newState)
            {
                case AppState.Idle:
                    BtnStart.IsEnabled = _procmonService.Exists;
                    BtnStop.IsEnabled = false;
                    BtnBrowse.IsEnabled = true;
                    TxtTargetDir.IsEnabled = true;
                    ProgressIndicator.Visibility = Visibility.Collapsed;
                    break;

                case AppState.Capturing:
                    BtnStart.IsEnabled = false;
                    BtnStop.IsEnabled = true;
                    BtnBrowse.IsEnabled = false;
                    TxtTargetDir.IsEnabled = false;
                    ProgressIndicator.Visibility = Visibility.Visible;
                    break;

                case AppState.Stopping:
                case AppState.Converting:
                case AppState.Displaying:
                    BtnStart.IsEnabled = false;
                    BtnStop.IsEnabled = false;
                    BtnBrowse.IsEnabled = false;
                    TxtTargetDir.IsEnabled = false;
                    ProgressIndicator.Visibility = Visibility.Visible;
                    break;
            }
        }

        private void SetStatus(string text)
        {
            TxtStatus.Text = text;
        }
    }
}
