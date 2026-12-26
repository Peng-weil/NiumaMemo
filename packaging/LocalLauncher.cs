using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;

[assembly: AssemblyTitle("牛马备忘录")]
[assembly: AssemblyProduct("牛马备忘录")]
[assembly: AssemblyVersion("1.1.0.0")]

// Keep the taskbar target and the portable Data folder stable across local builds.
// An open application continues using its loaded version until the user exits.
internal static class LocalLauncher
{
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            string home = AppDomain.CurrentDomain.BaseDirectory;
            string id;
            using (var file = new FileStream(Path.Combine(home, "active.txt"), FileMode.Open,
                FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var reader = new StreamReader(file)) id = reader.ReadToEnd().Trim();
            if (!Regex.IsMatch(id, @"\A\d+\.\d+\.\d+\.\d+-[A-F0-9]{20}\z"))
                throw new InvalidDataException("安装记录无效。");
            return AppDomain.CurrentDomain.ExecuteAssembly(Path.Combine(home, "versions", id, "LightNote.exe"), args);
        }
        catch (Exception e)
        {
            if (Array.IndexOf(args, "--self-test") < 0 && Array.IndexOf(args, "--render-preview") < 0)
                MessageBox.Show("无法启动牛马备忘录。请检查安装目录。\n" + e.Message,
                    "牛马备忘录", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }
}
