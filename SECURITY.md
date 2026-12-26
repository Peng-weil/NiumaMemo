# 安全反馈 · Security

若发现安全问题，请先查看仓库 **Security → Advisories → Report a vulnerability** 是否可用。若不可用，请在 Issues 中只提出建立私下联系的请求，勿公开复现细节。

Never attach API keys, task text, personal notes, model settings, crash logs with personal paths or your `Data` directory to a public issue. Use GitHub's private vulnerability reporting option under Security if it is available. Otherwise, open a minimal issue asking for a private contact channel without disclosing the vulnerability.

本机任务、笔记及其自动备份为明文。随身存档和单独导出的备份可选密码保护，密码仅保护设置了密码的文件。请勿把 `Data` 目录或 `.niuma` 文件上传至公开仓库。使用自动识别前，确认任务内容可以发送给所选服务商。若误公开密钥，请立即在服务商处撤销并更换。

Local tasks, notes and their automatic backups are stored in plain text. You can set a password for a sync archive or exported backup. It protects only that file. Keep `Data` and `.niuma` files out of public repositories. Review what you can share with a provider before enabling recognition. If you expose a key, revoke and replace it with your provider.
