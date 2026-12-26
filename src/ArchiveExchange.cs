using System;
using System.IO;
using System.Linq;
using System.Globalization;

namespace LightNote
{
    internal sealed class ArchiveExchange
    {
        readonly Persistence persistence;
        readonly NoteStore current;
        readonly ArchiveContents local;
        internal string BackupFolder { get { return Path.Combine(Path.GetDirectoryName(persistence.FilePath), "ArchiveBackups"); } }
        internal NoteStore Result { get; private set; }
        internal int Received, Sent;
        internal bool Reload { get; private set; }

        internal ArchiveExchange(Persistence storage, NoteStore store)
        {
            persistence = storage; current = store;
            local = ArchiveJson.Copy(ArchiveContents.Capture(store));
            local.Validate();
        }

        internal static string Status(NoteStore store)
        {
            var link = store.Archive;
            if (link == null) return "已保存到本机";
            int n = link.Basis.Changes(ArchiveContents.Capture(store));
            return (n == 0 ? "本机无待同步改动" : "本机有 " + n + " 项改动待同步") + "\n上次同步  " + link.Last;
        }
        static void CheckNew(string path)
        {
            if (!String.Equals(Path.GetExtension(path), ".niuma", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请使用 .niuma 文件名。");
            if (File.Exists(path)) throw new IOException("已有同名文件。请换个名称，或选择已有存档进行同步。");
        }
        internal void Export(string path, string password)
        {
            CheckNew(path);
            WriteVerified(path, new ArchiveDocument { Data = local, Backup = true }, password, null);
        }
        static int ScheduleFormat(string repeat)
        {
            switch (repeat)
            {
                case null:
                case "daily":
                case "weekdays": return 1;
                case "weekly":
                case "monthly": return 3;
                default: return RepeatRule.Parse(repeat).AfterCompletion ? 5 : 4;
            }
        }
        static void WriteVerified(string path, ArchiveDocument doc, string password, byte[] expected)
        {
            // Never let an older client drop a schedule or tags on write.
            foreach (var task in doc.Data.Tasks)
            {
                doc.Format = Math.Max(doc.Format, ScheduleFormat(task.Repeat));
                if (task.Tags != null) doc.Format = Math.Max(doc.Format, 2);
                if (task.CompletedFor != null) doc.Format = Math.Max(doc.Format, 6);
            }
            foreach (var draft in doc.Data.Notes.SelectMany(n => n.Drafts))
            {
                doc.Format = Math.Max(doc.Format, ScheduleFormat(draft.Repeat));
                if (draft.ScheduleFrom != null) doc.Format = Math.Max(doc.Format, 3);
                if (draft.Tags != null || draft.OverrideForProject != null) doc.Format = Math.Max(doc.Format, 2);
            }
            byte[] raw = ArchiveJson.Bytes(doc);
            ArchiveFile.Write(path, raw, password, expected);
            if (!ArchiveFile.Decode(ArchiveFile.Read(path), password).SequenceEqual(raw))
                throw new IOException("写入后未能核对存档，请保持设备连接并重试。本机内容未替换。");
        }
        internal void Create(string path, string password)
        {
            CheckNew(path);
            var doc = new ArchiveDocument { Data = local };
            var next = ArchiveJson.Copy(current);
            AssertUnchanged();
            WriteVerified(path, doc, password, null);
            Link(next, path, doc, password);
            Sent = local.Notes.Count + local.Tasks.Count + local.Projects.Count;
        }
        void Link(NoteStore store, string path, ArchiveDocument doc, string password)
        {
            store.Archive = new ArchiveLink { Id = doc.Id, Head = doc.Head, Last = ArchiveDocument.Stamp(),
                Path = Path.GetFullPath(path), Basis = ArchiveJson.Copy(doc.Data), Encrypted = !String.IsNullOrEmpty(password) };
            try { persistence.Save(store); }
            catch (Exception ex) { throw new IOException("存档已有合并结果，但本机保存失败。本机原内容仍在，请检查磁盘空间后用同一份存档重试。", ex); }
            Result = store;
        }
        void AssertUnchanged()
        {
            if (!ArchiveJson.Same(local, ArchiveContents.Capture(current)))
                throw new IOException("操作期间本机内容有变化，请重新同步。");
        }
        static void AssertCurrentFile(string path, byte[] encoded)
        {
            if (!ArchiveFile.Read(path).SequenceEqual(encoded))
                throw new IOException("文件在确认期间已变动，请重新选择。");
        }

        internal void Sync(string path, byte[] encoded, string password, ArchiveChoice choose,
            Func<string,bool> approve, bool requireLinked = false)
        {
            var doc = ArchiveDocument.Load(encoded, password);
            if (doc.Backup) throw new InvalidDataException("这是独立备份。请用「恢复备份」打开，或选择日常使用的随身存档。");
            if (!ArchiveFile.Encrypted(encoded)) password = "";
            var link = current.Archive;
            bool connected = link != null && doc.Id == link.Id;
            if (requireLinked && !connected)
                throw new InvalidDataException("这个位置的文件已更换。请点「选择存档」核对后再合并。");
            if (connected)
            {
                if (link.Encrypted && String.IsNullOrEmpty(password))
                    throw new InvalidDataException("这份存档原本设有密码，当前文件未加密。请重新选择原存档。");
                if (doc.Head == link.Head ? !ArchiveJson.Same(link.Basis, doc.Data) : !doc.Previous.Contains(link.Head))
                    throw new InvalidDataException("这份存档比本机上次同步的版本更旧，或来自另一份副本。请换回最近使用的文件。");
                link.Basis.Validate();
            }
            var merge = new ArchiveMerge(connected ? link.Basis : null, local, doc, choose);
            var combined = merge.Run();
            var next = combined.Materialize(current);
            var result = ArchiveContents.Capture(next);
            result.Validate();
            Received = local.Changes(result);
            Sent = doc.Data.Changes(result);
            Reload = Received > 0;
            bool write = Sent > 0 || !doc.Removed.SequenceEqual(merge.Removed);
            if (!connected)
            {
                string prompt = "存档中有 " + doc.Data.Summary() + "\n合并后有 " + result.Summary() +
                    "\n\n" + (link != null ? "将改用此存档，原存档文件不变。" : "以后可直接同步这份文件。") +
                    (Sent != 0 ? "\n本机的改动也会写入这份存档。" : "");
                if (!approve(prompt)) throw new OperationCanceledException();
            }
            AssertUnchanged();
            AssertCurrentFile(path, encoded);
            if (write || Reload || !connected)
            {
                Snapshot(local, "本机", "");
                if (write) Snapshot(doc.Data, "存档", password);
            }
            if (write)
            {
                doc.Previous.Add(doc.Head); doc.Head = Guid.NewGuid().ToString("N");
                doc.Data = result; doc.Removed = merge.Removed; doc.Saved = ArchiveDocument.Stamp();
                WriteVerified(path, doc, password, encoded);
            }
            else AssertCurrentFile(path, encoded);
            // Never advance the checkpoint before the portable copy is verified.
            Link(next, path, doc, password);
        }

        internal void Restore(string path, byte[] encoded, string password, Func<string,bool> approve)
        {
            var doc = ArchiveDocument.Load(encoded, password);
            var next = doc.Data.Materialize(current);
            next.Archive = null; // a rollback must not become a series of deletions on the other machine
            if (!approve(doc.Saved + "\n" + doc.Data.Summary() +
                "\n\n将替换本机全部便签、任务和项目，原内容会自动备份。\n恢复后将断开随身存档，不会改动另一台电脑。"))
                throw new OperationCanceledException();
            AssertUnchanged(); AssertCurrentFile(path, encoded);
            Snapshot(local, "本机", "");
            persistence.Save(next);
            Result = next; Reload = true;
        }

        void Snapshot(ArchiveContents data, string source, string password)
        {
            var folder = Directory.CreateDirectory(BackupFolder);
            string prefix = "自动备份-" + source + "-";
            string name = prefix + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) +
                "-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".niuma";
            // Windows can accept notes.json here while rejecting a longer dated snapshot.
            if (folder.FullName.Length + 1 + name.Length >= 260)
                name = prefix + "s" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".niuma";
            if (folder.FullName.Length + 1 + name.Length >= 260)
                throw new IOException("自动备份目录过深，请将便签数据移到路径较短的文件夹后重试。");
            WriteVerified(Path.Combine(folder.FullName, name), new ArchiveDocument { Backup = true, Data = data }, password, null);
            // Rotate only our own snapshot names, not user exports.
            foreach (var file in folder.GetFiles(prefix + "*.niuma")
                .Where(f => System.Text.RegularExpressions.Regex.IsMatch(f.Name, "^" + prefix + @"(?:[0-9]{8}-[0-9]{6}-[0-9]{3}-[0-9a-f]{8}|s[0-9a-f]{12})\.niuma$"))
                .OrderByDescending(f => f.LastWriteTimeUtc).Skip(12))
            {
                try { file.Delete(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
