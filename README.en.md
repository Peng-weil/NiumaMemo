<p align="center"><img src="docs/icon.svg" width="78" height="78" alt="Niuma Memo icon"></p>
<h1 align="center">Niuma Memo · 牛马备忘录</h1>
<p align="center">Sticky notes for Windows that keep today's work and longer deadlines in view.</p>
<p align="center"><a href="https://github.com/Peng-weil/NiumaMemo/releases/download/v1.0/NiumaMemo-v1.0-Setup.msi"><strong>Download installer</strong></a> · <a href="https://github.com/Peng-weil/NiumaMemo/releases/download/v1.0/NiumaMemo-v1.0-Portable.zip">Portable ZIP</a> · <a href="https://github.com/Peng-weil/NiumaMemo/releases/tag/v1.0">v1.0 release notes</a> · <a href="README.md">简体中文</a></p>

Type “整理中文核心期刊目录，尽量年前” and press Enter. The note keeps the reminder “before Spring Festival” next to your task and shows the corresponding date. Leave the date out and the task carries over each day until you check it off.

**The app interface and date parser use Simplified Chinese.** This page explains the controls in English.

![Light and dark notes showing a Spring Festival deadline preview and the resulting task list.](docs/tasks.png)

## Get started

1. **Capture a task.** Try “下周五前交初稿” (submit a draft by next Friday) or “六月中旬提交结题报告” (submit the final report in mid-June). Common Chinese dates and holidays work offline. Click the calendar to adjust a date.
2. **Group by project.** Use 项目 beside the input box to create a project. Notes share project names and colors. Each note keeps its own tasks, text and drafts.
3. **Plan in stages.** Select 分阶段任务 at the bottom left. Set an overall deadline, then give each step its own due date. Collapse the plan to see progress and the next step.

![A collapsed plan with the next step, and an editor with three deadlines.](docs/stages.png)

Set recurring tasks, pin a window, or switch to 笔记 for meeting notes. Press `Ctrl + Shift + N` for a separate note and `F2` to rename it. To find a hidden note, right-click the tray icon and choose 便签列表.

## Installation and local data

For 64-bit Windows 10 / 11 with .NET Framework 4.8. Choose one edition. Each uses its own data directory.

| Download | Open the app | Data directory |
| --- | --- | --- |
| [Installer MSI](https://github.com/Peng-weil/NiumaMemo/releases/download/v1.0/NiumaMemo-v1.0-Setup.msi) | Double-click the MSI, then open 牛马备忘录 from Start | `%LOCALAPPDATA%\Programs\NiumaMemo\Data` |
| [Portable ZIP](https://github.com/Peng-weil/NiumaMemo/releases/download/v1.0/NiumaMemo-v1.0-Portable.zip) | Extract to a writable folder and run `LightNote.exe` | `Data` beside the executable |

The v1.0 binaries are unsigned. Download from the [release page](https://github.com/Peng-weil/NiumaMemo/releases/tag/v1.0) and compare the file hash with `SHA256SUMS.txt`. To back up your notes, right-click the tray icon, select 退出 (Exit), then copy the entire `Data` folder. Uninstalling through Windows Settings preserves it. **Notes, tasks and backups are stored locally in plain text. Keep them private.**

### Optional AI recognition

No account or API key is required. To enable AI, open 智能识别 and supply your own DeepSeek, Qwen or Zhipu GLM key. No key is included. Windows protects saved model settings under the current user account. Configure them again on a new computer.

Once configured, automatic recognition sends eligible new tasks, the reference date and extraction instructions to the selected provider. Uncheck 添加任务后自动识别 to switch to manual requests. 测试 sends a fixed test example. The provider may charge for requests. Avoid sending sensitive information. Stage dates are parsed locally.

[Build and test](docs/BUILD.md) · [Report a bug](https://github.com/Peng-weil/NiumaMemo/issues/new/choose) · [Security](SECURITY.md)

Individuals may use, modify and redistribute the software free of charge for noncommercial purposes only. Keep the copyright notice and the [Personal Noncommercial License](LICENSE) with each copy and identify modified versions. Earlier license grants are unaffected.

## How the icon happened

The creator describes Niuma Memo as “built entirely with GPT 6.3.” The name 牛马 literally means “ox and horse,” Chinese shorthand for those of us working like beasts of burden. Here's a translation of the exchange behind the icon.

> **Me**　Still ugly. Can we go minimalist, black and white? Something like a single stroke, just the outline. You know what I mean? It doesn't need to be so literal.
>
> **GPT**　Got it. You want an abstract black-and-white line mark. Just one curved horn for the ox, the tip of an ear and the bridge of the nose for the horse. One continuous line to connect them. No eyes, mane, fills or gradients. I'll also dial back color in the interface and save it for projects and deadlines.

<p align="center"><img src="docs/icon.svg" width="112" height="112" alt="The single-stroke ox horn and horse head"></p>
<p align="center">And that’s how we ended up with “牛子与马.” The horse turned out fine. The horn is open to interpretation.</p>
