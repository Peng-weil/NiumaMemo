using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace LightNote
{
    // The envelope version is independent of the version of the JSON document.
    // v1: NIUMAF | version | mode | [salt | IV] | data | SHA256 or HMAC-SHA256.
    internal static class ArchiveFile
    {
        const int Header = 8, Block = 16, Tag = 32, ProtectedHeader = Header + 2 * Block;
        const int Limit = 64 * 1024 * 1024, MaxFile = Limit + ProtectedHeader + Block + Tag;
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("NIUMAF");
        const string Damaged = "存档格式不正确或文件不完整，请检查文件或改用备份。";
        const string TooLarge = "存档超过 64 MB，暂时无法处理。";
        const string Locked = "存档正被占用，或存储设备无法访问。请检查后重试。";
        const string Changed = "存档已变动，请重新打开并确认要同步的内容。";
        const string WrongPassword = "密码不正确或存档已损坏。";

        internal static byte[] Read(string path)
        {
            try
            {
                using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (stream.Length > MaxFile) throw new InvalidDataException(TooLarge);
                    byte[] bytes = new byte[(int)stream.Length];
                    for (int offset = 0, count; offset < bytes.Length; offset += count)
                    {
                        count = stream.Read(bytes, offset, bytes.Length - offset);
                        if (count == 0) throw new InvalidDataException(Damaged);
                    }
                    return bytes;
                }
            }
            catch (FileNotFoundException ex) { throw new IOException("找不到存档，请重新选择文件。", ex); }
            catch (IOException ex) { throw new IOException(Locked, ex); }
            catch (UnauthorizedAccessException ex) { throw new IOException("无法读取存档，请检查文件权限。", ex); }
        }

        internal static bool Encrypted(byte[] file)
        {
            if (file == null || file.Length < Header + Tag) throw new InvalidDataException(Damaged);
            if (file.Length > MaxFile) throw new InvalidDataException(TooLarge);
            for (int i = 0; i < Magic.Length; i++)
                if (file[i] != Magic[i]) throw new InvalidDataException(Damaged);
            if (file[6] != 1 || file[7] > 1) throw new InvalidDataException("不支持这种存档格式，请检查软件版本。");
            int size = file.Length - Tag - (file[7] == 1 ? ProtectedHeader : Header);
            if (file[7] == 1 && (size <= 0 || size % Block != 0)) throw new InvalidDataException(Damaged);
            if (file[7] == 0 && size > Limit) throw new InvalidDataException(TooLarge);
            return file[7] == 1;
        }

        // Use the system PBKDF2 implementation to keep encrypted sync responsive on .NET Framework.
        [DllImport("bcrypt.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int BCryptOpenAlgorithmProvider(out IntPtr algorithm, string name, string provider, int flags);
        [DllImport("bcrypt.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int BCryptDeriveKeyPBKDF2(IntPtr algorithm, byte[] password, int passwordBytes, byte[] salt,
            int saltBytes, ulong iterations, [Out] byte[] key, int keyBytes, int flags);
        [DllImport("bcrypt.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int BCryptCloseAlgorithmProvider(IntPtr algorithm, int flags);

        static void Derive(string password, byte[] salt, byte[] encryptionKey, byte[] macKey)
        {
            if (String.IsNullOrEmpty(password)) throw new InvalidDataException("请输入存档密码。");
            byte[] secret = Encoding.UTF8.GetBytes(password), keys = new byte[64];
            IntPtr algorithm = IntPtr.Zero;
            try
            {
                const int Hmac = 8;
                if (BCryptOpenAlgorithmProvider(out algorithm, "SHA256", null, Hmac) != 0 ||
                    BCryptDeriveKeyPBKDF2(algorithm, secret, secret.Length, salt, salt.Length, 600000, keys, keys.Length, 0) != 0)
                    throw new IOException("系统无法处理存档密码。");
                Buffer.BlockCopy(keys, 0, encryptionKey, 0, 32);
                Buffer.BlockCopy(keys, 32, macKey, 0, 32);
            }
            finally
            {
                if (algorithm != IntPtr.Zero) BCryptCloseAlgorithmProvider(algorithm, 0);
                Array.Clear(secret, 0, secret.Length);
                Array.Clear(keys, 0, keys.Length);
            }
        }

        static void CheckTag(byte[] file, byte[] expected, string error)
        {
            int diff = 0;
            for (int i = 0; i < Tag; i++) diff |= file[file.Length - Tag + i] ^ expected[i];
            if (diff != 0) throw new InvalidDataException(error);
        }

        static byte[] Process(byte[] source, string password, bool writing)
        {
            if (writing && source.Length > Limit) throw new InvalidDataException(TooLarge);
            bool protect = writing ? !String.IsNullOrEmpty(password) : Encrypted(source);
            int start = protect ? ProtectedHeader : Header;
            int size = writing ? (protect ? (source.Length / Block + 1) * Block : source.Length)
                : source.Length - start - Tag;
            byte[] file = writing ? new byte[start + size + Tag] : source;
            if (writing)
            {
                Magic.CopyTo(file, 0);
                file[6] = 1;
                file[7] = protect ? (byte)1 : (byte)0;
            }
            if (!protect)
            {
                using (var sha = SHA256.Create())
                {
                    if (writing)
                    {
                        source.CopyTo(file, start);
                        sha.ComputeHash(file, 0, start + size).CopyTo(file, start + size);
                        return file;
                    }
                    CheckTag(file, sha.ComputeHash(file, 0, start + size), Damaged);
                    byte[] data = new byte[size];
                    Buffer.BlockCopy(file, start, data, 0, size);
                    return data;
                }
            }
            byte[] salt = new byte[Block], iv = new byte[Block], encryptionKey = new byte[32], macKey = new byte[32];
            try
            {
                if (writing)
                {
                    using (var rng = RandomNumberGenerator.Create()) { rng.GetBytes(salt); rng.GetBytes(iv); }
                    salt.CopyTo(file, Header);
                    iv.CopyTo(file, Header + Block);
                }
                else
                {
                    Buffer.BlockCopy(file, Header, salt, 0, Block);
                    Buffer.BlockCopy(file, Header + Block, iv, 0, Block);
                }
                Derive(password, salt, encryptionKey, macKey);
                using (var aes = Aes.Create())
                using (var mac = new HMACSHA256(macKey))
                {
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    if (writing)
                    {
                        using (var enc = aes.CreateEncryptor(encryptionKey, iv))
                            enc.TransformFinalBlock(source, 0, source.Length).CopyTo(file, start);
                        mac.ComputeHash(file, 0, start + size).CopyTo(file, start + size);
                        return file;
                    }
                    // Verify the entire envelope before any decryption or deserialization.
                    CheckTag(file, mac.ComputeHash(file, 0, start + size), WrongPassword);
                    using (var dec = aes.CreateDecryptor(encryptionKey, iv))
                    {
                        byte[] data = dec.TransformFinalBlock(file, start, size);
                        if (data.Length > Limit) throw new InvalidDataException(TooLarge);
                        return data;
                    }
                }
            }
            catch (CryptographicException ex) { throw new InvalidDataException("系统无法处理加密存档。", ex); }
            finally
            {
                Array.Clear(encryptionKey, 0, encryptionKey.Length);
                Array.Clear(macKey, 0, macKey.Length);
            }
        }

        internal static byte[] Decode(byte[] file, string password) { return Process(file, password, false); }

        // Move within one directory only. Never fall back to truncating the original on a USB drive.
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool MoveFileExW(string source, string destination, int flags);

        static bool Matches(string path, byte[] expected)
        {
            using (var current = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                if (current.Length != expected.Length) return false;
                byte[] buffer = new byte[32768];
                for (int offset = 0, count; offset < expected.Length; offset += count)
                {
                    count = current.Read(buffer, 0, Math.Min(buffer.Length, expected.Length - offset));
                    if (count == 0) return false;
                    for (int i = 0; i < count; i++) if (expected[offset + i] != buffer[i]) return false;
                }
                return true;
            }
        }

        internal static void Write(string path, byte[] payload, string password, byte[] expected)
        {
            path = Path.GetFullPath(path);
            byte[] bytes = Process(payload, password, true);
            string key;
            using (var sha = SHA256.Create())
                key = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
            // Serialize the check/rename pair across app instances without leaving a lock on unplug.
            using (var gate = new Mutex(false, @"Local\NiumaMemo-archive-" + key))
            {
                try { if (!gate.WaitOne(0)) throw new IOException(Locked); }
                catch (AbandonedMutexException) { }
                try { Publish(path, bytes, expected); }
                finally { gate.ReleaseMutex(); }
            }
        }

        static void Publish(string path, byte[] bytes, byte[] expected)
        {
            // Keep the temporary path short even when the archive is deep on a USB drive.
            string temp = Path.Combine(Path.GetDirectoryName(path), Path.GetRandomFileName());
            bool created = false;
            try
            {
                using (var stream = File.Open(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (!Matches(temp, bytes)) throw new InvalidDataException("存档写入校验失败，已保留原文件。");
                if (expected == null ? File.Exists(path) : !Matches(path, expected))
                    throw new InvalidDataException(Changed);
                const int ReplaceExisting = 1, WriteThrough = 8;
                if (!MoveFileExW(temp, path, WriteThrough | (expected == null ? 0 : ReplaceExisting)))
                    throw new IOException("无法写入存档，请检查磁盘空间和文件权限。", new Win32Exception(Marshal.GetLastWin32Error()));
                created = false;
            }
            catch (FileNotFoundException ex) { throw new IOException(Changed, ex); }
            catch (IOException ex) { throw new IOException("写入失败，请检查存档是否被占用、磁盘空间和连接。", ex); }
            catch (UnauthorizedAccessException ex) { throw new IOException("无法写入存档，请检查文件权限。", ex); }
            finally
            {
                if (created) try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }
}
