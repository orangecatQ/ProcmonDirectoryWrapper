using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ProcmonDirectoryWrapper.Services
{
    /// <summary>
    /// Encapsulates all Procmon.exe CLI interactions.
    /// Uses a hidden Windows Desktop (via CreateDesktop API) to ensure Procmon
    /// and all its child processes (e.g. Procmon64.exe) never show any visible windows.
    /// </summary>
    public class ProcmonService
    {
        // ── Win32 P/Invoke: Desktop ────────────────────────────

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateDesktop(
            string lpszDesktop,
            IntPtr lpszDevice,
            IntPtr pDevmode,
            int dwFlags,
            uint dwDesiredAccess,
            IntPtr lpsa);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool CloseDesktop(IntPtr hDesktop);

        // ── Win32 P/Invoke: Process ────────────────────────────

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcess(
            string lpApplicationName,
            string lpCommandLine,
            IntPtr lpProcessAttributes,
            IntPtr lpThreadAttributes,
            bool bInheritHandles,
            uint dwCreationFlags,
            IntPtr lpEnvironment,
            string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll")]
        private static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        [DllImport("kernel32.dll")]
        private static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        // ── Win32 Structures ───────────────────────────────────

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        // ── Constants ──────────────────────────────────────────

        private const uint GENERIC_ALL = 0x10000000;
        private const int STARTF_USESHOWWINDOW = 0x00000001;
        private const short SW_HIDE = 0;
        private const uint WAIT_OBJECT_0 = 0x00000000;
        private const uint WAIT_TIMEOUT = 0x00000102;
        private const uint STILL_ACTIVE = 259;
        private const string HIDDEN_DESKTOP = "ProcmonHiddenDesktop";

        // ── Fields ─────────────────────────────────────────────

        private readonly string _procmonPath;
        private readonly string _pmlPath;
        private readonly string _csvPath;
        private IntPtr _hiddenDesktop = IntPtr.Zero;

        /// <summary>Full path to the generated CSV file after conversion.</summary>
        public string CsvOutputPath
        {
            get { return _csvPath; }
        }

        /// <summary>Full path to the PML capture file.</summary>
        public string PmlOutputPath
        {
            get { return _pmlPath; }
        }

        /// <summary>
        /// Checks whether Procmon.exe exists at the configured path.
        /// </summary>
        public bool Exists
        {
            get { return File.Exists(_procmonPath); }
        }

        public ProcmonService(string procmonExePath)
        {
            if (procmonExePath == null)
                throw new ArgumentNullException("procmonExePath");
            _procmonPath = procmonExePath;
            string tempDir = Path.GetTempPath();
            _pmlPath = Path.Combine(tempDir, "procmon_capture.pml");
            _csvPath = Path.Combine(tempDir, "procmon_capture.csv");
        }

        // ── Hidden Desktop Management ──────────────────────────

        /// <summary>
        /// Creates (or reuses) a hidden desktop that is never displayed on screen.
        /// All Procmon processes are launched on this desktop so their windows are invisible.
        /// </summary>
        private void EnsureHiddenDesktop()
        {
            if (_hiddenDesktop == IntPtr.Zero)
            {
                _hiddenDesktop = CreateDesktop(
                    HIDDEN_DESKTOP, IntPtr.Zero, IntPtr.Zero,
                    0, GENERIC_ALL, IntPtr.Zero);

                if (_hiddenDesktop == IntPtr.Zero)
                {
                    throw new InvalidOperationException(
                        string.Format("无法创建隐藏桌面，Win32 错误码: {0}", Marshal.GetLastWin32Error()));
                }
            }
        }

        /// <summary>
        /// Starts a process on the hidden desktop using CreateProcess API.
        /// The process and all its child processes will have their windows on the hidden desktop,
        /// making them completely invisible to the user.
        /// </summary>
        /// <returns>Process handle and ID. Caller must CloseHandle on hProcess and hThread.</returns>
        private PROCESS_INFORMATION StartOnHiddenDesktop(string arguments)
        {
            EnsureHiddenDesktop();

            var si = new STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            si.lpDesktop = HIDDEN_DESKTOP;
            si.dwFlags = STARTF_USESHOWWINDOW;
            si.wShowWindow = SW_HIDE;

            PROCESS_INFORMATION pi;
            string commandLine = string.Format("\"{0}\" {1}", _procmonPath, arguments);

            bool success = CreateProcess(
                null,
                commandLine,
                IntPtr.Zero,
                IntPtr.Zero,
                false,
                0,
                IntPtr.Zero,
                null,
                ref si,
                out pi);

            if (!success)
            {
                throw new InvalidOperationException(
                    string.Format("无法启动 Procmon 进程，Win32 错误码: {0}", Marshal.GetLastWin32Error()));
            }

            return pi;
        }

        // ── Capture Operations ─────────────────────────────────

        /// <summary>
        /// Starts Procmon capture on a hidden desktop. No window will ever be visible.
        /// Command: Procmon.exe /AcceptEula /Quiet /Minimized /BackingFile "...\procmon_capture.pml"
        /// </summary>
        public void StartCapture()
        {
            // Clean up previous capture files
            TryDeleteFile(_pmlPath);
            TryDeleteFile(_csvPath);

            string arguments = string.Format(
                "/AcceptEula /Quiet /Minimized /BackingFile \"{0}\"", _pmlPath);

            PROCESS_INFORMATION pi = StartOnHiddenDesktop(arguments);

            // Close handles — Procmon continues running in the background
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
        }

        /// <summary>
        /// Terminates Procmon capture on the hidden desktop.
        /// Command: Procmon.exe /Terminate
        /// </summary>
        public async Task StopCaptureAsync()
        {
            await Task.Run(() =>
            {
                PROCESS_INFORMATION pi = StartOnHiddenDesktop("/Terminate");

                try
                {
                    // Wait up to 30 seconds for the terminate command to complete
                    WaitForSingleObject(pi.hProcess, 30000);
                }
                finally
                {
                    CloseHandle(pi.hThread);
                    CloseHandle(pi.hProcess);
                }
            });

            // Give Procmon a moment to finish writing the PML file
            await Task.Delay(2000);
        }

        /// <summary>
        /// Converts the PML capture to CSV format on the hidden desktop.
        /// Command: Procmon.exe /AcceptEula /OpenLog "...\procmon_capture.pml" /SaveAs "...\procmon_capture.csv"
        /// </summary>
        /// <param name="timeoutSeconds">Maximum wait time in seconds (default 120).</param>
        public async Task ConvertToCsvAsync(int timeoutSeconds = 120)
        {
            if (!File.Exists(_pmlPath))
            {
                throw new FileNotFoundException("PML 捕获文件不存在，可能监控未正常运行。", _pmlPath);
            }

            TryDeleteFile(_csvPath);

            string arguments = string.Format(
                "/AcceptEula /OpenLog \"{0}\" /SaveAs \"{1}\"", _pmlPath, _csvPath);

            await Task.Run(() =>
            {
                PROCESS_INFORMATION pi = StartOnHiddenDesktop(arguments);

                try
                {
                    uint result = WaitForSingleObject(pi.hProcess, (uint)(timeoutSeconds * 1000));

                    if (result == WAIT_TIMEOUT)
                    {
                        TerminateProcess(pi.hProcess, 1);
                        throw new TimeoutException(
                            string.Format("Procmon CSV 转换超时（>{0}秒），已终止进程。", timeoutSeconds));
                    }
                }
                finally
                {
                    CloseHandle(pi.hThread);
                    CloseHandle(pi.hProcess);
                }
            });

            if (!File.Exists(_csvPath))
            {
                throw new FileNotFoundException("CSV 转换完成但文件未生成，请检查 PML 文件是否有效。", _csvPath);
            }
        }

        // ── Cleanup ────────────────────────────────────────────

        /// <summary>
        /// Cleans up temporary PML and CSV files, and closes the hidden desktop.
        /// </summary>
        public void CleanupTempFiles()
        {
            TryDeleteFile(_pmlPath);
            TryDeleteFile(_csvPath);

            if (_hiddenDesktop != IntPtr.Zero)
            {
                CloseDesktop(_hiddenDesktop);
                _hiddenDesktop = IntPtr.Zero;
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch
            {
                // Silently ignore delete failures
            }
        }
    }
}
