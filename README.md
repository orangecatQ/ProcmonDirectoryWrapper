# Procmon Directory Wrapper

一个基于 WPF (.NET Framework) 的 Windows GUI 工具，作为 Sysinternals [Process Monitor (Procmon.exe)](https://learn.microsoft.com/en-us/sysinternals/downloads/procmon) 的前端封装套件。

## 功能

- 📁 输入目标目录，自动调用 Procmon 进行后台**静默**日志收集
- 📊 收集结束后自动将 PML 日志转为 CSV，在内存中进行数据清洗和过滤
- 🔍 三重过滤规则：目标路径前缀匹配 + 操作类型筛选 + 系统噪音黑名单排除
- 📤 过滤结果展示在 DataGrid 中，支持一键导出 CSV
- 🔒 通过 `app.manifest` 自动请求管理员权限
- 👻 使用 Win32 `CreateDesktop` API 让 Procmon 运行在不可见的虚拟桌面上，完全无窗口闪烁

## 截图

> 暗色 Catppuccin 主题界面，包含环境检查横幅、配置区、数据表格和导出按钮。

## 使用方法

1. 从 [Releases](https://github.com/orangecatQ/ProcmonDirectoryWrapper/releases) 页面下载最新版的 `ProcmonDirectoryWrapper.exe`。
2. 双击运行 `ProcmonDirectoryWrapper.exe`。程序**首次运行时会自动从微软官方安全下载 `Procmon.exe`** 到同级目录，以确保符合 Sysinternals 开源许可协议。
3. 输入或浏览选择**目标监控目录**。
4. 点击 **【开始监控】** → 在目标目录执行您要监控的文件操作 → 点击 **【停止监控】**。
5. 程序会自动在内存中转换数据、过滤，并在界面表格中展示结果。
6. 可选：点击 **【导出当前结果为 CSV】** 将过滤后的数据保存到本地。

## 过滤规则

过滤后只保留满足**所有**以下条件的记录：

| 规则 | 说明 |
|------|------|
| 路径前缀 | `Path` 必须以用户输入的目标目录开头（忽略大小写） |
| 操作类型 | `Operation` 包含 `Read` 或等于 `CreateFile` |
| 黑名单排除 | `Process Name` 不能是以下进程：explorer.exe, MsMpEng.exe, SearchIndexer.exe, SearchProtocolHost.exe, SearchFilterHost.exe, svchost.exe, sihost.exe, csrss.exe |

## 技术架构

- **框架**: WPF (.NET Framework 4.0)
- **CSV 解析**: `Microsoft.VisualBasic.FileIO.TextFieldParser`（正确处理含逗号路径）
- **静默运行**: Win32 `CreateDesktop` + `CreateProcess` API（隐藏虚拟桌面）
- **异步**: async/await 全程异步，UI 不卡死
- **权限**: `app.manifest` 配置 `requireAdministrator`

## 项目结构

```
ProcmonDirectoryWrapper/
├── ProcmonDirectoryWrapper.sln
└── ProcmonDirectoryWrapper/
    ├── ProcmonDirectoryWrapper.csproj
    ├── app.manifest                  # 管理员权限
    ├── App.xaml / App.xaml.cs        # 应用入口
    ├── MainWindow.xaml / .xaml.cs    # 主界面 + 状态机
    ├── Models/
    │   └── ProcmonEntry.cs           # 数据模型
    ├── Services/
    │   ├── ProcmonService.cs         # Procmon CLI 封装 + 隐藏桌面
    │   └── CsvParserService.cs       # CSV 解析 + 过滤
    └── Properties/
        └── AssemblyInfo.cs
```

## 构建与发布

**本地构建**:
```bash
# 使用 .NET Framework MSBuild
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe ProcmonDirectoryWrapper.sln /p:Configuration=Release
```

**自动发布 (CI/CD)**:
本项目已配置 GitHub Actions 工作流。当推送以 `v` 开头的标签（例如 `v1.0.0`）时，GitHub Actions 会自动编译项目，并将生成的单文件 `ProcmonDirectoryWrapper.exe` 附加到 GitHub Releases 页面，供直接下载。

## License

MIT
