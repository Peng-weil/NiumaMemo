# 构建与验证 · Build and test

在 64 位 Windows 10 / 11 上使用 PowerShell 7 和 .NET Framework 4.8。将源码解压到较短的可写路径，打开 PowerShell 7 并进入源码根目录。无需 Visual Studio 或 API 密钥。

On 64-bit Windows 10 / 11, open PowerShell 7 in a short, writable checkout path. The build uses the .NET Framework 4.8 compiler included with Windows. No Visual Studio, service account or API key is needed.

```powershell
./build.ps1 -NoLocalUpdate
./build/LightNote.exe
```

结束程序请在托盘菜单选择「退出」。运行测试使用临时样例数据，模型请求均由模拟服务处理。测试脚本输出报告的本地位置。

Choose 退出 in the tray menu to exit. Tests use isolated sample data and simulated model responses. The script prints the path to the full report.

```powershell
./test.ps1 -NoLocalUpdate
```

这里的 `-NoLocalUpdate` 只在工作目录中生成和测试程序。若开发者已为自己的账户配置了本机安装目录，省略该参数会在测试通过后更新该目录中的程序。打包脚本始终禁用本机更新。

Use `-NoLocalUpdate` to keep builds and tests in the checkout. Developers who opted into a local installation can omit the flag to update it after the checks pass. Packaging always disables local updates.

## 打包 · Packages

```powershell
./packaging/package.ps1
Get-FileHash ./dist/NiumaMemo-v1.3.1-Setup.msi
Get-FileHash ./dist/NiumaMemo-v1.3.1-Portable.zip
```

脚本从通过测试的同一份可执行文件生成安装版、免安装版与 SHA-256 校验文件。默认输出到空的 `dist` 目录，再次运行可用 `-OutputDirectory` 指定另一空目录。两种版本均包含程序、运行配置和从仓库根目录 `LICENSE` 复制的 `LICENSE.txt`，安装版还会创建开始菜单快捷方式。不要把运行中的应用目录或私人存档直接压缩发布。

Both editions contain the tested executable, its runtime configuration and an exact copy of the repository's `LICENSE` named `LICENSE.txt`. The packager requires an empty `dist` directory or a new path passed to `-OutputDirectory`. Windows Installer and MakeCab produce a per-user MSI. No active data folder is used. Each MSI build gets a new package identifier, so compare checksums against the matching release.

GitHub 托管的临时 Windows 环境还会执行安装、快捷方式、文件一致性、卸载和数据保留检查。安装检查脚本仅允许在该临时环境运行。

Windows checks install the MSI on a disposable GitHub-hosted runner, check the Start menu entry, compare both editions and verify that uninstall preserves a test file. This installation check is restricted to that environment.

发布前还会用安装后的程序渲染首次使用指引，并分别校验、安装已发布的 v1.0、v1.0.1、v1.1、v1.2 和 v1.3，逐一测试升级到 v1.3.1。测试会检查旧版已移除、程序文件与免安装版一致，并验证升级和卸载后 `Data` 中的测试文件未变。

Before publishing, the installed app renders the first-run guide. The release job verifies the checksums of the published v1.0, v1.0.1, v1.1, v1.2 and v1.3 installers and tests upgrading each to v1.3.1. It checks that the old registration is gone, the files match the ZIP and the sample files in `Data` remain unchanged after upgrade and uninstall.

[中文](../README.md) · [English](../README.en.md)
