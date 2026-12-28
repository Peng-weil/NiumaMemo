<p align="center"><img src="docs/icon.svg" width="78" height="78" alt="Niuma Memo icon"></p>
<h1 align="center">Niuma Memo · 牛马备忘录</h1>
<p align="center">A Windows sticky note for today’s tasks and next month’s deadlines.</p>
<p align="center"><a href="https://github.com/Peng-weil/NiumaMemo/releases/download/v1.3/NiumaMemo-v1.3-Setup.msi"><strong>Download v1.3 installer</strong></a> · <a href="https://github.com/Peng-weil/NiumaMemo/releases/download/v1.3/NiumaMemo-v1.3-Portable.zip">Portable ZIP</a> · <a href="https://github.com/Peng-weil/NiumaMemo/releases/tag/v1.3">Release notes</a> · <a href="README.md">简体中文</a></p>

Type “新建一个设计项目，年前交初稿（评审A7）” and press Enter. Review the Design project and due date, then click 确认添加. The task appears as 交初稿 (submit the draft) with two tags, 春节前 (before Spring Festival) and 评审A7 (review A7).

**New in v1.3**　Set custom schedules and record the day you actually finished a task. Click a task title to edit it in the same form you used to create it. Tasks without deadlines have their own group.

**The interface and date parser use Simplified Chinese.** This page explains the controls in English.

![Reviewing a task in the light theme and viewing tasks grouped by project in the dark theme.](docs/tasks.png)

## Get started

Skip the tour at any time or replay it from **… → 使用指引** (Guide). It highlights the controls and leaves your task list empty.

<p align="center"><img src="docs/guide.png" width="420" alt="The first-run tour points to the control for the current step."></p>

1. **Capture a task.** Try “下周五前交初稿” (submit a draft by next Friday) or “六月中旬提交结题报告” (submit the final report in mid-June). Common Chinese dates and holidays work offline. Click the calendar to adjust a date.
2. **Group by project.** Use 项目 beside the input box to create a project. Notes share project names and colors. Each note keeps its own tasks, text and drafts.
3. **Plan in stages.** Select 分阶段任务 at the bottom left. Set an overall deadline, then give each step its own due date. Plans open expanded. Checking the last step completes the plan. Uncheck any step to reopen it.

**Review and edit.** Check the project, dates, repeat settings and tags before saving. Press Enter in the title field to save or Esc to return to the draft. Plain tasks go straight into the list. Click a title or right-click and choose 编辑任务 (Edit task), then select 更新任务 (Update task). One-off tasks without a deadline stay in 未设截止日期 until you finish them.

![An expanded plan with all its steps, and an editor with three deadlines.](docs/stages.png)

## Recurring tasks

Try “每隔两周换一次猫砂” (change the cat litter every two weeks). If you finish two days late, 按原计划 keeps the original schedule. 按完成日 schedules the next change two weeks after you actually finished. To log yesterday’s work today, right-click the checkbox and pick yesterday.

“每周一、周五洗猫碗” schedules a task for Mondays and Fridays. Choose 重复 → 自定义重复 to adjust the interval and weekdays. These schedules work offline without AI. [Task and schedule guide in Chinese](docs/task-fields.md)

Switch to 笔记 for meeting notes. Press `Ctrl + Shift + N` for a separate note and click its name to rename it. To find a hidden note, right-click the tray icon and choose 便签列表.

## Switch between two PCs

Upgrade both PCs to v1.3 before syncing. Older versions cannot read archives with new fields. Click the green check at the bottom right or open **… → 存档与同步** (Archives and sync). **The check means your changes are saved locally. Sync manually when switching PCs.**

1. **At work**, select 创建存档 (Create archive) and save the `.niuma` file on a USB drive. You can set a password.
2. **At home**, select 选择存档 (Choose archive), open the same file, check the proposed changes and click 合并并使用 (Merge and use).
3. **Each time you switch**, click 立即同步 (Sync now) before leaving. Wait for sync to finish before ejecting the drive. On the other PC, click 立即同步 before editing. If the drive letter changes, use 选择存档 to locate the original file.

The archive includes all notes, tasks, stage progress, projects, drafts and the recycle bin. Window settings and AI keys stay on each PC. Separate changes merge automatically. If both PCs edit the same field differently, or one deletes an item the other edits, choose 保留本机版本 (Keep local) or 采用存档版本 (Use archive) for each conflict. You can also cancel the sync.

### Backups and passwords

- **Save a snapshot** with 导出备份 (Export backup). Keep this file for recovery, separate from your sync archive.
- **Restore a snapshot** with 恢复备份 (Restore backup). Confirming replaces all local content and disconnects the sync archive. The archive and the other PC remain unchanged. `Data\ArchiveBackups` holds up to 12 automatic backups each of local content and the archive.
- **A password protects only the file you set it on.** Lost passwords cannot be recovered. Local notes and automatic copies of local content remain in plain text. Keep your `Data` folder and archive files private.

## Install or upgrade

For 64-bit Windows 10 / 11 with .NET Framework 4.8. Choose one edition. Each uses its own data directory by default.

| Download | Open the app | Default data directory |
| --- | --- | --- |
| [Installer MSI](https://github.com/Peng-weil/NiumaMemo/releases/download/v1.3/NiumaMemo-v1.3-Setup.msi) | Double-click the MSI, then open 牛马备忘录 from Start | `%LOCALAPPDATA%\Programs\NiumaMemo\Data` |
| [Portable ZIP](https://github.com/Peng-weil/NiumaMemo/releases/download/v1.3/NiumaMemo-v1.3-Portable.zip) | Extract to a writable folder and run `LightNote.exe` | `Data` beside the executable |

**Upgrading from v1.0, v1.0.1, v1.1 or v1.2?** Right-click the tray icon, choose 退出 (Exit) and copy the entire `Data` folder somewhere safe. Run the new MSI or extract the portable ZIP into the existing folder, keeping `Data`. On first launch, v1.3 upgrades the data format automatically. Older versions cannot read the new format. Use your pre-upgrade backup if you need to go back.

The v1.3 binaries are unsigned. Download from the [release page](https://github.com/Peng-weil/NiumaMemo/releases/tag/v1.3) and compare the file hash with [SHA256SUMS.txt](https://github.com/Peng-weil/NiumaMemo/releases/download/v1.3/SHA256SUMS.txt). Uninstalling through Windows Settings preserves your data directory.

### Optional AI recognition

No account or API key is required. To enable AI, open 智能识别 and supply your own DeepSeek, Qwen or Zhipu GLM key. No key is included. Windows protects saved model settings under the current user account. Configure them again on a new computer.

Once configured, automatic recognition sends the current input or its extracted task text, the reference date and extraction instructions to the selected provider. The request goes out before you confirm. Click 跳过 to review the local result without waiting. Uncheck 自动识别任务和指令 for manual requests. 测试连接 sends a fixed example. The provider may charge for requests. Avoid sending sensitive information. Stage dates are parsed locally.

[Build and test](docs/BUILD.md) · [Report a bug](https://github.com/Peng-weil/NiumaMemo/issues/new/choose) · [Security](SECURITY.md)

Individuals may use, modify and redistribute the software free of charge for noncommercial purposes only. Distribute copies under the same terms, include the copyright notice and full [Personal Noncommercial License](LICENSE), and identify modified versions.

## How the icon happened

The creator describes Niuma Memo as “built entirely with GPT 6.3.” The name 牛马 literally means “ox and horse,” Chinese shorthand for those of us working like beasts of burden. Here's a translation of the exchange behind the icon.

> **Me**　Still ugly. Can we go minimalist, black and white? Something like a single stroke, just the outline. You know what I mean? It doesn't need to be so literal.
>
> **GPT**　Got it. You want an abstract black-and-white line mark. Just one curved horn for the ox, the tip of an ear and the bridge of the nose for the horse. One continuous line to connect them. No eyes, mane, fills or gradients. I'll also dial back color in the interface and save it for projects and deadlines.

<p align="center"><img src="docs/icon.svg" width="112" height="112" alt="The single-stroke ox horn and horse head"></p>
<p align="center">And that’s how we ended up with “牛子与马.” The horse turned out fine. The horn is open to interpretation.</p>
