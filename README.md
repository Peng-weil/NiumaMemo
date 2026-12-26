<p align="center"><img src="docs/icon.svg" width="78" height="78" alt="牛马备忘录图标"></p>
<h1 align="center">牛马备忘录</h1>
<p align="center">在 Windows 桌面上写一句话，记下今天的事，也记住下个月的截止日。</p>
<p align="center"><a href="https://github.com/Peng-weil/NiumaMemo/releases/download/v1.0.1/NiumaMemo-v1.0.1-Setup.msi"><strong>下载安装版</strong></a> · <a href="https://github.com/Peng-weil/NiumaMemo/releases/download/v1.0.1/NiumaMemo-v1.0.1-Portable.zip">免安装版</a> · <a href="https://github.com/Peng-weil/NiumaMemo/releases/tag/v1.0.1">v1.0.1 发布说明</a> · <a href="README.en.md">English</a></p>

输入「整理中文核心期刊目录，尽量年前」，按回车。便签会把「春节前」留在任务旁边，算出具体截止日。没写日期的事，会一直留在今日待办里，直到你勾掉它。

![同一张便签的浅色与深色界面。左侧预览春节前的截止日，右侧按今日、近期和长期分组显示任务。](docs/tasks.png)

## 先记一件事

第一次打开，点「明天提交周报」，直接输入自己的任务替换选中的「提交周报」，再按回车。「明天」会保留为截止日。示例可以跳过，之后在任务页右上角的「…」里选「任务示例」就能再看。

1. **写任务。** 直接输入「下周五前交初稿」或「六月中旬提交结题报告」。日期可以点日历改。常用中文日期和节日识别离线可用。
2. **分项目。** 点输入框旁的「项目」创建分类。不同便签共用项目名称和颜色，各自保存任务、笔记和未写完的草稿。
3. **拆阶段。** 点击左下角的「分阶段任务」，给整个计划设一个截止日，再给构思、初稿和定稿分别定日期。收起后也能看到下一步和进度。

![左侧是下一阶段和总截止日，右侧是三个阶段的编辑窗口。](docs/stages.png)

还可以设重复任务，切到「笔记」写会议记录，或把便签置顶。按 `Ctrl + Shift + N` 新建独立便签，按 `F2` 改名。找不到一张便签时，右键托盘图标打开「便签列表」。

## 安装与数据

适用于 64 位 Windows 10 / 11，需要 .NET Framework 4.8。界面为简体中文。**选一种方式即可**，两个版本默认各存一份数据。

| 下载 | 怎么打开 | 数据在哪里 |
| --- | --- | --- |
| [安装版 MSI](https://github.com/Peng-weil/NiumaMemo/releases/download/v1.0.1/NiumaMemo-v1.0.1-Setup.msi) | 双击安装，从开始菜单打开「牛马备忘录」 | `%LOCALAPPDATA%\Programs\NiumaMemo\Data` |
| [免安装版 ZIP](https://github.com/Peng-weil/NiumaMemo/releases/download/v1.0.1/NiumaMemo-v1.0.1-Portable.zip) | 解压到可写文件夹，运行 `LightNote.exe` | 程序旁的 `Data` 文件夹 |

从 v1.0 更新前，请先从托盘退出并备份 `Data`。安装版直接运行新版 MSI，免安装版将压缩包中的文件解压到原目录，保留 `Data`。

v1.0.1 未做代码签名。请从[正式发布页](https://github.com/Peng-weil/NiumaMemo/releases/tag/v1.0.1)下载，可用同页的 `SHA256SUMS.txt` 核对文件。备份前先右键托盘图标选择「退出」，再复制整个 `Data` 目录。通过 Windows 设置卸载安装版会保留该目录。**便签、任务和备份为本地明文，请勿公开。**

### 可选的 AI 识别

不开通任何服务也能使用。需要时，在「智能识别」中填入自己的 DeepSeek、通义千问或智谱 GLM 密钥。程序不附带密钥。模型设置使用 Windows 当前用户的凭据加密，换电脑后请重新配置。

保存配置后，默认会把符合条件的新增任务原文、参考日期和识别指令发给所选服务商。取消勾选「添加任务后自动识别」可改为手动调用。「测试」会发送固定示例。请求可能计费，请勿提交敏感信息。分阶段任务使用本地识别。

[从源码构建和测试](docs/BUILD.md) · [反馈问题](https://github.com/Peng-weil/NiumaMemo/issues/new/choose) · [报告安全问题](SECURITY.md)

个人可以自用、修改和免费分发，禁止商用。分发时请保留版权声明和[个人非商业许可](LICENSE)，修改版须标明已修改。

## 关于这枚图标

按作者的说法，这是一款「完全基于 GPT 6.3 构建的牛马备忘录」。做图标时，我们有过这么一段对话。

> **我**　还是丑，是否可以用那种，黑白极简的？那种一笔画类型的？就是勾出轮廓就行，然后结合一些设计的，你懂我意思吗，有一些类似的设计，不需要画这么具体。
>
> **GPT**　懂了，你想要的是一个抽象的黑白线标。牛只留一弯角，马只留耳尖和鼻梁，用一条连续的线把它们连起来。眼睛、鬃毛、填色和渐变都去掉。界面也会收掉大面积彩色，让颜色只承担项目分类和到期提醒。

<p align="center"><img src="docs/icon.svg" width="112" height="112" alt="一笔画的牛角和马头"></p>
<p align="center">结果，画成了「牛子与马」。</p>
