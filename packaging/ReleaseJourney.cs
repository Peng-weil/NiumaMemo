// Black-box test of the published Windows downloads. No references to the app project.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Automation;

internal static class ReleaseJourney
{
    const string Release = "https://github.com/Peng-weil/NiumaMemo/releases/download/v1.0/";
    const string Msi = "NiumaMemo-v1.0-Setup.msi";
    const string Zip = "NiumaMemo-v1.0-Portable.zip";
    const string TaskText = "准备彩旗";
    const string DraftText = "核对活动清单";
    static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static string Local, Installed, Link;
    static readonly string Downloads = Path.Combine(Profile, "Downloads");
    static readonly string Portable = Path.Combine(Downloads, "免安装版 Windows", "牛马备忘录");
    static readonly string Report = Path.Combine(Profile, "journey.txt");

    public class Store { public Note[] Notes {get;set;} public TaskRow[] PlannerTasks {get;set;} public object[] Projects {get;set;} }
    public class Note
    {
        public string Id {get;set;} public string Title {get;set;}
        public string Markdown {get;set;} public string RichText {get;set;}
        public TaskRow[] Drafts {get;set;}
    }
    public class TaskRow
    {
        public string Text {get;set;} public string NoteId {get;set;}
        public string DueOn {get;set;} public string DateLabel {get;set;}
        public bool Done {get;set;} public string CompletedOn {get;set;}
    }

    static void Log(string message) { File.AppendAllText(Report, message + Environment.NewLine, Encoding.UTF8); }
    static void Require(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }

    static string Digest(string file)
    {
        using (var sha = SHA256.Create())
        using (var input = File.OpenRead(file))
            return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
    }

    static void Download()
    {
        Directory.CreateDirectory(Downloads);
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        using (var web = new WebClient())
        {
            web.Headers.Add("User-Agent", "NiumaMemo-Install-Check");
            var sums = web.DownloadString(Release + "SHA256SUMS.txt");
            foreach (var name in new[] { Msi, Zip })
            {
                var file = Path.Combine(Downloads, name);
                web.DownloadFile(Release + name, file);
                string expected = name == Msi
                    ? "f0f9e055ad8ebb373e40ae0e18142dc8743160e29591378ec1e86fb4dc5bea21"
                    : "15ba7072f1a9693e2c03d07bc2e7d68d2f99e43f25e7ac8a43498d07fe34b97b";
                Require(Digest(file) == expected && sums.Contains(expected + "  " + name), "Download checksum mismatch");
                Log("PASS anonymous HTTPS download and pinned SHA-256: " + name);
            }
        }
        ZipFile.ExtractToDirectory(Path.Combine(Downloads, Zip), Portable);
        Require(Directory.GetFileSystemEntries(Portable).Length == 2, "Unexpected portable payload");
    }

    private sealed class PolicyBlocked : Exception { }

    static void Setup(bool install)
    {
        var action = install ? "/i" : "/x";
        string trace = Path.Combine(Profile, "installer.log");
        var args = action + " \"" + Path.Combine(Downloads, Msi) + "\" /qn /norestart /L*v \"" + trace + "\"";
        using (var proc = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), args) {
            UseShellExecute = false
        }))
        {
            Require(proc.WaitForExit(90000), "Installer timeout");
            if (proc.ExitCode != 0 && File.Exists(trace))
            {
                foreach (var line in File.ReadLines(trace).Where(x =>
                    x.Contains("DisableMSI") || x.Contains("DisableUserInstalls") ||
                    x.Contains("forbidden by system policy") || x.Contains("MainEngineThread is returning")).Take(10))
                    Log("Installer: " + line);
            }
            if (install && proc.ExitCode == 1625 && !Directory.Exists(Installed) && !File.Exists(Link))
                throw new PolicyBlocked();
            Require(proc.ExitCode == 0, action + " exit code " + proc.ExitCode);
        }
        Require(File.Exists(Link) == install, "Start menu entry mismatch");
        foreach (string name in new[] { "LightNote.exe", "LightNote.exe.config" })
        {
            var file = Path.Combine(Installed, name);
            Require(File.Exists(file) == install, "Installed files mismatch");
            if (install) Require(Digest(file) == Digest(Path.Combine(Portable, name)), "Edition mismatch");
        }
        Log(install ? "PASS per-user MSI, files match ZIP and Start menu link created"
                    : "PASS uninstall removed app files and shortcut");
    }

    static Store State(string folder)
    {
        var file = Path.Combine(folder, "Data", "notes.json");
        return new JavaScriptSerializer().Deserialize<Store>(File.ReadAllText(file, Encoding.UTF8));
    }
    static void WaitFor(Func<bool> condition, string operation, int seconds = 18)
    {
        var time = Stopwatch.StartNew();
        while (time.Elapsed.TotalSeconds < seconds)
        {
            try { if (condition()) return; }
            catch (ElementNotAvailableException) { }
            catch (IOException) { }
            Thread.Sleep(200);
        }
        throw new TimeoutException(operation);
    }
    static AutomationElement Control(Process app, ControlType type, string name)
    {
        AutomationElement control = null;
        var condition = new AndCondition(new PropertyCondition(AutomationElement.ControlTypeProperty, type),
            new PropertyCondition(AutomationElement.NameProperty, name));
        WaitFor(delegate {
            app.Refresh();
            Require(!app.HasExited, "Application exited while waiting for " + name);
            var handle = app.MainWindowHandle;
            if (handle == IntPtr.Zero) return false;
            var window = AutomationElement.FromHandle(handle);
            if (window == null || window.Current.ProcessId != app.Id) return false;
            control = window.FindFirst(TreeScope.Descendants, condition);
            return control != null && control.Current.IsEnabled && !control.Current.IsOffscreen;
        }, "Waiting for control " + name);
        return control;
    }
    static ValuePattern Editor(Process app)
    {
        return (ValuePattern)Control(app, ControlType.Edit, "新增任务 1").GetCurrentPattern(ValuePattern.Pattern);
    }
    static void Click(Process app, string button)
    {
        ((InvokePattern)Control(app, ControlType.Button, button).GetCurrentPattern(InvokePattern.Pattern)).Invoke();
    }
    static TogglePattern Check(Process app)
    {
        return (TogglePattern)Control(app, ControlType.CheckBox, "完成：" + TaskText).GetCurrentPattern(TogglePattern.Pattern);
    }
    static Process Open(string folder)
    {
        string exe = Path.Combine(folder, "LightNote.exe");
        Require(!Process.GetProcessesByName("LightNote").Any(), "An earlier instance is still running");
        Process started = Process.Start(new ProcessStartInfo(folder == Installed ? Link : exe) { UseShellExecute = true });
        Process app = null;
        WaitFor(delegate {
            app = Process.GetProcessesByName("LightNote").SingleOrDefault();
            return app != null && app.MainWindowHandle != IntPtr.Zero;
        }, "Application window after launch", 25);
        Require(String.Equals(app.MainModule.FileName, exe, StringComparison.OrdinalIgnoreCase), "Unexpected executable");
        // Shell links can return no process. Keep its handle while the window is still alive.
        if (started != null && started.Id == app.Id) { app.Dispose(); app = started; }
        Require(app.Handle != IntPtr.Zero, "Missing application handle");
        Editor(app);
        Log("PASS visible window and enabled task editor via " + (folder == Installed ? "Start menu shortcut" : "extracted executable"));
        return app;
    }
    static void Exit(Process app)
    {
        Click(app, "便签菜单");
        Click(app, "退出牛马备忘录");
        Require(app.WaitForExit(15000) && app.ExitCode == 0, "Clean exit failed");
    }

    static bool IsSaved(string folder, bool completed)
    {
        var store = State(folder);
        if (store.Notes.Length != 1 || store.PlannerTasks.Length != 1) return false;
        var row = store.PlannerTasks[0];
        var note = store.Notes[0];
        return note.Drafts.Length == 1 && note.Drafts[0].Text == DraftText &&
            row.NoteId == note.Id && row.Text == TaskText && row.DateLabel == "儿童节前" &&
            row.DueOn != null && row.DueOn.EndsWith("-05-31") &&
            DateTime.ParseExact(row.DueOn, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) >= DateTime.Today &&
            row.Done == completed && (!completed || !String.IsNullOrEmpty(row.CompletedOn));
    }
    static void Exercise(string folder)
    {
        var data = Path.Combine(folder, "Data");
        Require(!Directory.Exists(data), "Data exists before first launch");
        using (var app = Open(folder))
        {
            var store = State(folder);
            var note = store.Notes.Single();
            Require(store.PlannerTasks.Length == 0 && store.Projects.Length == 0 &&
                String.IsNullOrEmpty(note.Markdown) && String.IsNullOrEmpty(note.RichText) &&
                String.IsNullOrEmpty(Editor(app).Current.Value) && !File.Exists(Path.Combine(data, "model.dpapi")),
                "Expected a clean installation");
            Log("PASS one blank note, no tasks, projects or API settings");
            Editor(app).SetValue("儿童节之前，准备彩旗");
            Click(app, "添加任务 1");
            Require(Check(app).Current.ToggleState == ToggleState.Off, "New task should be open");
            Editor(app).SetValue(DraftText);
            WaitFor(delegate { return IsSaved(folder, false); }, "Automatic save of task, date and draft");
            Log("PASS via UI: add Chinese task, infer holiday deadline, autosave task and draft");
            Exit(app);
        }
        using (var app = Open(folder))
        {
            Require(Editor(app).Current.Value == DraftText, "Missing draft after restart");
            var item = Check(app);
            Require(item.Current.ToggleState == ToggleState.Off, "Missing open task after restart");
            item.Toggle();
            WaitFor(delegate { return IsSaved(folder, true); }, "Completion persisted");
            Exit(app);
            Require(IsSaved(folder, true), "Data lost on exit");
            Log("PASS restart restored task and draft, completion saved, exited from menu");
        }
        Require(Directory.GetFiles(data, "*.log").Length == 0 && !File.Exists(Path.Combine(data, "model.dpapi")),
            "Unexpected application log or model settings");
    }
    static void InstalledJourney()
    {
        Setup(true);
        Exercise(Installed);
        Setup(false);
        Require(IsSaved(Installed, true), "Uninstall did not retain data");
        Setup(true);
        using (var app = Open(Installed))
        {
            Require(Editor(app).Current.Value == DraftText && IsSaved(Installed, true), "Reinstallation lost data");
            Exit(app);
        }
        Setup(false);
        Log("PASS reinstall retained completed task and draft");
    }
    [MTAThread]
    static int Main()
    {
        if (!Environment.UserName.StartsWith("NMQa", StringComparison.OrdinalIgnoreCase) ||
            !Profile.EndsWith("\\" + Environment.UserName, StringComparison.OrdinalIgnoreCase)) return 2;
        try
        {
            var principal = new WindowsPrincipal(WindowsIdentity.GetCurrent());
            Require(!principal.IsInRole(WindowsBuiltInRole.Administrator) &&
                principal.IsInRole(WindowsBuiltInRole.User), "Not a standard user");
            // A non-interactive profile may have never had its shell folders opened by Explorer.
            Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create);
            var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs, Environment.SpecialFolderOption.Create);
            Require(Local.StartsWith(Profile + "\\", StringComparison.OrdinalIgnoreCase), "Local application data path mismatch: " + Local);
            Require(programs.StartsWith(Profile + "\\", StringComparison.OrdinalIgnoreCase), "Start menu path mismatch: " + programs);
            Require(Path.GetTempPath().StartsWith(Profile + "\\", StringComparison.OrdinalIgnoreCase), "Temp folder mismatch: " + Path.GetTempPath());
            Directory.CreateDirectory(Path.GetTempPath());
            Installed = Path.Combine(Local, "Programs", "NiumaMemo");
            Link = Path.Combine(programs, "牛马备忘录.lnk");
            Require(!Directory.Exists(Installed) && !File.Exists(Link) && !Directory.Exists(Portable), "Existing installation");
            Log("PASS clean profile, standard Windows user, not administrator");
            Download();
            int failures = 0;
            bool blocked = false;
            try { InstalledJourney(); }
            catch (PolicyBlocked) { Log("BLOCKED MSI: Windows Installer policy rejected this per-user install (1625)"); blocked = true; }
            catch (Exception ex) { Log("FAIL installed: " + ex.Message + " " + ex.StackTrace); failures++; }
            try { Exercise(Portable); } catch (Exception ex) { Log("FAIL portable: " + ex.Message + " " + ex.StackTrace); failures++; }
            if (failures > 0) return 1;
            if (blocked) { Log("PASS portable only, MSI blocked by policy"); return 25; }
            Require(State(Installed).Notes[0].Id != State(Portable).Notes[0].Id, "Editions shared a note");
            Log("PASS independent storage for installed and portable editions");
            return 0;
        }
        catch (Exception error) { Log("FAIL " + error.Message); return 1; }
    }
}
