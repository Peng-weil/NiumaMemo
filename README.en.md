<p align="center"><img src="docs/icon.svg" width="78" height="78" alt="Niuma Memo icon"></p>
<h1 align="center">Niuma Memo · 牛马备忘录</h1>
<p align="center">A Windows desktop sticky note for tasks, project deadlines and a record of completed work. Your data stays on your PC by default.</p>
<p align="center"><a href="https://github.com/Peng-weil/NiumaMemo/releases/download/v1.3.1/NiumaMemo-v1.3.1-Setup.msi"><strong>Download v1.3.1 installer</strong></a> · <a href="https://github.com/Peng-weil/NiumaMemo/releases/download/v1.3.1/NiumaMemo-v1.3.1-Portable.zip">Portable ZIP</a> · <a href="https://github.com/Peng-weil/NiumaMemo/releases/tag/v1.3.1">Release notes</a> · <a href="README.md">简体中文</a></p>

**The interface and date parser use Simplified Chinese.** This page explains the controls in English.

Type “新建一个设计项目，年前交初稿（评审A7）” and press Enter. Review the Design project and due date, then click 确认添加. The task appears as 交初稿 (submit the draft) with two tags, 春节前 (before Spring Festival) and 评审A7 (review A7).

## What’s new in v1.3.1

- **Review completed work.** Completed tasks and plans stay in 已完成 (Completed), most recent first, with gray strikethrough text. Right-click and select 删除已完成任务 to remove one. For recurring tasks, choose the date you checked them off in the calendar.
- **Switch views in one click.** Choose 按日期 (By date) to see upcoming deadlines or 按项目 (By project) to group tasks. Drag project tabs left or right to reorder groups. Drag a task’s title or description up or down to move the whole row within a group. Press `Esc` to cancel a drag.
- **Add details below the title.** Short tasks fit on one line. Longer ones can split at a natural pause. The list uses regular Windows system fonts. Click a title or description to edit it, or choose ＋ 说明 to add details.

<p align="center"><img src="docs/edit-task.png" width="48%" alt="Editing a task to finish a draft and adding a note to start the first review on Wednesday"> <img src="docs/tasks.png" width="48%" alt="Tasks grouped by project in the dark theme, with completed work crossed out in gray"></p>

## Get started

Skip the tour at any time or replay it from **… → 使用指引** (Guide). It highlights the controls and leaves your task list empty.

<p align="center"><img src="docs/guide.png" width="420" alt="The first-run tour points to the control for the current step."></p>

1. **Capture a task.** Try “下周五前交初稿” (submit a draft by next Friday) or “六月中旬提交结题报告” (submit the final report in mid-June). Common Chinese dates and holidays work offline. Click the calendar to adjust a date.
2. **Group by project.** Use 项目 beside the input box to create a project. Notes share project names and colors. Each note keeps its own tasks, text and drafts.
3. **Plan in stages.** Select 分阶段任务 at the bottom left. Set an overall deadline, then give each step its own due date. Plans open expanded. Checking the last step completes the plan. Uncheck any step to reopen it.

![An expanded plan with all its steps, and an editor with three deadlines.](docs/stages.png)

**Review and edit.** Check the project, dates, repeat settings and tags before saving. Press Enter in the title field to save or `Esc` to return to the draft. Plain tasks can go straight into the list. Select 更新任务 (Update task) to save edits.

**Restore the sort order.** After dragging rows, click either view button again to restore due date order within groups. In date view, one-off tasks without a deadline stay in 未设截止日期 until you finish them.

**Keep notes.** Switch to 笔记 for meeting notes. Press `Ctrl + Shift + N` for a separate note and click its name to rename it. To find a hidden note, right-click the tray icon and choose 便签列表.

## Recurring tasks

Try “每隔两周换一次猫砂” (change the cat litter every two weeks). If you finish two days late, 按原计划 keeps the original schedule. 按完成日 schedules the next change two weeks after you actually finished. To log yesterday’s work today, right-click the checkbox and pick yesterday.

“每周一、周五洗猫碗” schedules a task for Mondays and Fridays. Choose 重复 → 自定义重复 to adjust the interval and weekdays. These schedules work offline without AI. [Task and schedule guide in Chinese](docs/task-fields.md)

## Switch between two PCs

We recommend using v1.3.1 on both PCs. Click the green check at the bottom right or open **… → 存档与同步** (Archives and sync). **The check means your changes are saved locally. Sync manually when switching PCs.**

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
| [Installer MSI](https://github.com/Peng-weil/NiumaMemo/releases/download/v1.3.1/NiumaMemo-v1.3.1-Setup.msi) | Double-click the MSI, then open 牛马备忘录 from Start | `%LOCALAPPDATA%\Programs\NiumaMemo\Data` |
| [Portable ZIP](https://github.com/Peng-weil/NiumaMemo/releases/download/v1.3.1/NiumaMemo-v1.3.1-Portable.zip) | Extract to a writable folder and run `LightNote.exe` | `Data` beside the executable |

**Before upgrading**, right-click the tray icon, choose 退出 (Exit) and copy the entire `Data` folder somewhere safe. Run the new MSI or extract the portable ZIP into the existing folder, keeping `Data`.

- **From v1.3**, keep using your existing data and archives. The file formats are unchanged.
- **From v1.2 or earlier**, the app upgrades your data on first launch. Older versions cannot read the new format. Use your pre-upgrade backup if you need to go back.

The v1.3.1 binaries are unsigned. Download from the [release page](https://github.com/Peng-weil/NiumaMemo/releases/tag/v1.3.1) and compare the file hash with [SHA256SUMS.txt](https://github.com/Peng-weil/NiumaMemo/releases/download/v1.3.1/SHA256SUMS.txt). Uninstalling through Windows Settings preserves your data directory.

### Optional AI recognition

Common dates, repeat schedules and splitting long text into a title and description all work offline. With AI enabled, you may also see a shorter title suggestion for a new task. Edit it or click 用完整正文 (Use full text) before saving. Opening the list formats existing tasks locally.

To enable AI, open 智能识别 and supply your own DeepSeek, Qwen or Zhipu GLM key. No key is included. Windows protects saved model settings under the current user account. Configure them again on a new computer.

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
