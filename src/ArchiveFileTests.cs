using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace LightNote
{
    internal static class ArchiveFileTests
    {
        static bool Refused(Action operation)
        {
            try { operation(); }
            catch (InvalidDataException) { return true; }
            catch (IOException) { return true; }
            return false;
        }

        static byte[] Flip(byte[] file, int index)
        {
            byte[] result = (byte[])file.Clone();
            result[index] ^= 1;
            return result;
        }

        internal static void Run(string folder, Action<bool, string> check)
        {
            string dir = Path.Combine(folder, "archive-files-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "往返 🌱.niuma");
            byte[] first = Encoding.UTF8.GetBytes("会议记录\n进展与下一步 🌱");
            byte[] next = Encoding.UTF8.GetBytes("修订后");
            ArchiveFile.Write(path, first, null, null);
            byte[] original = ArchiveFile.Read(path);
            check(!ArchiveFile.Encrypted(original) && ArchiveFile.Decode(original, null).SequenceEqual(first),
                "Plain archive round-trips its exact bytes with a Unicode filename.");
            check(Refused(() => ArchiveFile.Decode(Flip(original, 8), null)) &&
                Refused(() => ArchiveFile.Decode(original.Take(original.Length - 1).ToArray(), null)) &&
                Refused(() => ArchiveFile.Decode(Flip(original, 6), null)) &&
                Refused(() => ArchiveFile.Decode(new byte[0], null)),
                "Corrupted, truncated, incompatible and empty archives are rejected.");
            check(Refused(() => ArchiveFile.Write(path, next, "", null)) && ArchiveFile.Read(path).SequenceEqual(original),
                "Create-only never overwrites an existing archive.");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                check(Refused(() => ArchiveFile.Write(path, next, null, original)) && Refused(() => ArchiveFile.Read(path)),
                    "A locked archive cannot be replaced or read.");
            check(ArchiveFile.Read(path).SequenceEqual(original) && Directory.GetFiles(dir).Length == 1,
                "Failed publication keeps the original intact and disposes its temporary file.");
            ArchiveFile.Write(path, next, "", original);
            byte[] updated = ArchiveFile.Read(path);
            check(ArchiveFile.Decode(updated, "").SequenceEqual(next) &&
                Refused(() => ArchiveFile.Write(path, first, null, original)) &&
                Refused(() => ArchiveFile.Write(path, first, null, Flip(updated, 8))) &&
                ArchiveFile.Read(path).SequenceEqual(updated),
                "Replacing requires an exact match with the preview, including equal-size changes.");
            string moved = Path.Combine(dir, "moved.niuma");
            File.Move(path, moved);
            check(Refused(() => ArchiveFile.Write(path, first, null, updated)) && !File.Exists(path) &&
                ArchiveFile.Read(moved).SequenceEqual(updated),
                "A missing destination is never recreated by a pending replacement.");
            byte[] other = Encoding.UTF8.GetBytes("另一个版本");
            bool firstFailed = false, otherFailed = false;
            Parallel.Invoke(
                () => firstFailed = Refused(() => ArchiveFile.Write(moved, first, null, updated)),
                () => otherFailed = Refused(() => ArchiveFile.Write(moved, other, null, updated)));
            check(firstFailed != otherFailed && ArchiveFile.Decode(ArchiveFile.Read(moved), null)
                .SequenceEqual(firstFailed ? other : first) && Directory.GetFiles(dir).Length == 1,
                "Competing saves based on a single preview publish exactly one complete file.");

            string password = "测试 " + Guid.NewGuid().ToString("N") + " 🌱";
            ArchiveFile.Write(path, first, password, null);
            byte[] locked = ArchiveFile.Read(path);
            check(ArchiveFile.Encrypted(locked) && ArchiveFile.Decode(locked, password).SequenceEqual(first) &&
                !Encoding.UTF8.GetString(locked).Contains(Encoding.UTF8.GetString(first)),
                "Encrypted archive reopens with its Unicode password and hides its body.");
            check(Refused(() => ArchiveFile.Decode(locked, null)) &&
                Refused(() => ArchiveFile.Decode(locked, password + "!")) &&
                Refused(() => ArchiveFile.Decode(Flip(locked, 24), password)) &&
                Refused(() => ArchiveFile.Decode(Flip(locked, 40), password)) &&
                Refused(() => ArchiveFile.Decode(Flip(locked, locked.Length - 1), password)) &&
                Refused(() => ArchiveFile.Decode(locked.Take(locked.Length - 1).ToArray(), password)),
                "Missing and wrong passwords, modified IV, ciphertext, tag and short blocks are refused.");
            ArchiveFile.Write(path, first, password, locked);
            byte[] refreshed = ArchiveFile.Read(path);
            check(!refreshed.SequenceEqual(locked) && ArchiveFile.Decode(refreshed, password).SequenceEqual(first),
                "Rewriting the same encrypted content uses fresh randomness.");
        }
    }
}
