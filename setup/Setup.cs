// SPDX-License-Identifier: GPL-3.0-or-later
// Rech installer. Free software under GNU GPL version 3 or later; no warranty.
using System;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyVersion("2.3.0.0")]

#if CHECK_ONLY
// Compile the entire installer without release binaries. These are never valid hashes.
internal static class BuildHashes
{
    internal const string GPL="", Notice="", Silero="", RechExe = "", AsrExe = "", RechIco = "", LiveIco = "", RechTxt = "", RechTxtEn = "";
    internal const string HistoryArguments = "--history";
}
#endif

// Keep both messages so a language change can also translate the last result.
internal sealed class SetupText
{
    readonly string ru, en;
    internal SetupText(string russian, string english) { ru = russian; en = english; }
    internal string For(bool russian) { return russian ? ru : en; }
    internal SetupText WithLine(SetupText line)
    {
        return new SetupText(ru + "\n" + line.ru, en + "\n" + line.en);
    }

    internal static bool UseRussian(CultureInfo culture)
    {
        string code = culture.TwoLetterISOLanguageName;
        return code == "ru" || code == "uk" || code == "be" || code == "kk" || code == "ky"
            || code == "uz" || code == "hy" || code == "az" || code == "tg" || code == "tk";
    }
}

internal sealed class Setup : Form
{
    static readonly Color Ink = Color.FromArgb(238, 243, 244);
    static readonly Color Soft = Color.FromArgb(166, 178, 191);
    static readonly Color Mint = Color.FromArgb(221, 225, 232);
    static readonly Color Night = Color.FromArgb(30, 31, 35);
    static readonly Color PanelColor = Color.FromArgb(43, 45, 50);
    readonly Label brand, location, description, source, status;
    readonly ComboBox language;
    SetupText result;
    readonly Button action;
    readonly CheckBox automatic;
    bool busy, finished;

    [STAThread]
    static void Main()
    {
#if !CHECK_ONLY
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Setup());
#endif
    }

    Setup()
    {
        Font = new Font("Segoe UI", 10f);
        BackColor = Night;
        ForeColor = Ink;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(506, 445);
        PictureBox wave = new PictureBox { Bounds = new Rectangle(28, 24, 50, 56) };
        wave.Paint += delegate(object sender, PaintEventArgs e) {
            e.Graphics.ScaleTransform(wave.Width / 50f, wave.Height / 56f);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int[] heights = { 5, 13, 21, 10, 16, 5 };
            using (Pen p = new Pen(Mint, 4)) {
                p.StartCap = p.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                for (int i = 0; i < heights.Length; i++)
                    e.Graphics.DrawLine(p, 4 + 8*i, 28 - heights[i], 4 + 8*i, 28 + heights[i]);
            }
        };
        Controls.Add(wave);
        brand = Caption("", 88, 21, 180, 56, Ink);
        brand.Font = new Font(Font.FontFamily, 24, FontStyle.Bold);
        language = new ComboBox { Bounds = new Rectangle(324, 37, 152, 30),
            DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat,
            BackColor = PanelColor, ForeColor = Ink, TabIndex = 0 };
        language.Items.AddRange(new object[] { "Русский", "English" });
        Controls.Add(language);
        location = Caption("", 30, 85, 450, 28, Soft);
        description = Caption("", 30, 122, 240, 30, Ink);
        Caption("2.3.0  ·  Windows x64", 272, 122, 204, 30, Soft).TextAlign = ContentAlignment.MiddleRight;
        source = Caption("", 30, 157, 446, 40, Soft);
        source.BackColor = PanelColor;
        automatic = new CheckBox { Bounds = new Rectangle(31, 213, 446, 32), FlatStyle = FlatStyle.Flat, TabIndex = 1 };
        automatic.Checked = true;
        Controls.Add(automatic);
        status = Caption("", 30, 252, 446, 106, Soft);
        action = MakeButton("", 30, 374, 446, true);
        action.TabIndex = 2;
        action.Click += Start;
        AcceptButton = action;
        language.SelectedIndexChanged += delegate { ApplyLanguage(); };
        language.SelectedIndex = SetupText.UseRussian(CultureInfo.CurrentUICulture) ? 0 : 1;
    }

    void ApplyLanguage()
    {
        bool ru = language.SelectedIndex == 0;
        Text = ru ? "Установка · Речь" : "Rech Setup";
        language.AccessibleName = ru ? "Язык установщика" : "Installer language";
        brand.Text = ru ? "Речь" : "Rech";
        location.Text = (ru ? "Для текущего пользователя" : "Current user only") + @"  ·  %LOCALAPPDATA%\Rech";
        description.Text = ru ? "Автономная диктовка" : "Offline dictation";
        source.Text = "  RU   /   EN   /   UK      ·      " + (ru ? "Модели уже в комплекте" : "Models included");
        automatic.Text = ru ? "Запускать при входе в Windows" : "Start Rech when I sign in to Windows";
        action.Text = finished ? (ru ? "Закрыть" : "Close") :
            result != null ? (ru ? "Повторить" : "Retry") : (ru ? "Установить" : "Install");
        if (result != null) status.Text = result.For(ru);
        else status.Text = ru
            ? "Проверим файлы, добавим ярлык в меню «Пуск» и запустим «Речь». Для диктовки зажмите Caps Lock."
            : "Setup will verify the files, add a Start menu shortcut and launch Rech. Hold Caps Lock to dictate.";
    }

    Label Caption(string text, int x, int y, int w, int h, Color color)
    {
        Label label = new Label { Text = text, UseMnemonic = false, Bounds = new Rectangle(x,y,w,h),
            TextAlign = ContentAlignment.MiddleLeft, ForeColor = color };
        Controls.Add(label);
        return label;
    }

    Button MakeButton(string text, int x, int y, int w, bool primary)
    {
        Button button = new Button { Text = text, Bounds = new Rectangle(x,y,w,40),
            FlatStyle = FlatStyle.Flat, BackColor = primary ? Mint : PanelColor,
            ForeColor = primary ? Night : Ink, Cursor = Cursors.Hand };
        button.FlatAppearance.BorderSize = 0;
        Controls.Add(button);
        return button;
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true;
        base.OnFormClosing(e);
    }

    void Start(object sender, EventArgs e)
    {
        if (finished) { Close(); return; }
        if (busy) return;
        busy = true;
        action.Enabled = automatic.Enabled = language.Enabled = false;
        bool russian = language.SelectedIndex == 0;
        status.ForeColor = Soft;
        status.Text = russian ? "Проверяем файлы…" : "Verifying files…";
        bool auto = automatic.Checked;
        Thread worker = new Thread(delegate() {
            bool installed = false;
            SetupText message;
            try {
                message = Installer.Install(auto, russian);
                installed = true;
            } catch (Installer.Problem ex) { message = ex.Detail; }
            catch (Exception) {
                message = new SetupText("Не удалось установить. Проверьте доступ и место на диске.",
                    "Installation failed. Check your permissions and free disk space.");
            }
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke((MethodInvoker)delegate {
                busy = false;
                finished = installed;
                result = message;
                action.Enabled = language.Enabled = true;
                automatic.Enabled = !finished;
                status.ForeColor = finished ? Mint : Color.FromArgb(255, 168, 140);
                ApplyLanguage();
            });
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }
}

internal static class Installer
{
    internal sealed class Problem : Exception
    {
        internal readonly SetupText Detail;
        internal Problem(SetupText text) : base(text.For(SetupText.UseRussian(CultureInfo.CurrentUICulture)))
        { Detail = text; }
        internal Problem(string ru, string en) : this(new SetupText(ru, en)) { }
    }
    sealed class Item
    {
        internal readonly string Name, Hash;
        internal Item(string name, string hash) { Name = name; Hash = hash; }
    }
    static readonly Item[] ProgramFiles = {
        new Item("Rech.exe", BuildHashes.RechExe), new Item("rech-asr.exe", BuildHashes.AsrExe),
        new Item("rech.ico", BuildHashes.RechIco), new Item("live.ico", BuildHashes.LiveIco),
        new Item("Речь.txt", BuildHashes.RechTxt), new Item("Rech.txt", BuildHashes.RechTxtEn),
        new Item("LICENSE", BuildHashes.GPL),
        new Item("THIRD_PARTY_NOTICES.md", BuildHashes.Notice), new Item("LICENSE-Silero.txt", BuildHashes.Silero)
    };
    static readonly Item[] Models = {
        new Item("en-ru-uk.tzf", "78ab8bfdf294829dcc804ec9403283bb9ce4e69483ea59812c49ea5934b7ee69"),
        new Item("tinypar.tpar", "0a1d94dd4580a67ba3a38946ff66681e2640bf02e411604410a12b6103896ac9"),
        new Item("silero_vad.onnx", "f6f4407b41e05e277e7f5cfd9b9ae957b1dfe763c6076a934734c0b448e09b31")
    };
    static readonly SetupText Exists = new SetupText("Папка Rech уже занята. Ничего не изменено.",
        "The Rech folder is already in use. Nothing was changed.");
    static readonly SetupText LocalOnly = new SetupText("Нужна локальная папка без ссылок.",
        "Use a local folder without symbolic links or junctions.");
    static readonly SetupText StartupUnchanged = new SetupText("Автозапуск не изменён.",
        "Startup settings were not changed.");

    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true, SetLastError=true)]
    static extern bool CreateDirectoryW(string path, IntPtr security);

    static string LocalFolder(string path)
    {
        if (String.IsNullOrEmpty(path) || path.Length < 3 || path[1] != ':' || path[2] != '\\')
            throw new Problem(LocalOnly);
        string full = Path.GetFullPath(path);
        DriveType type = new DriveInfo(Path.GetPathRoot(full)).DriveType;
        if (type != DriveType.Fixed && type != DriveType.Removable) throw new Problem(LocalOnly);
        string current = Path.GetPathRoot(full);
        foreach (string part in full.Substring(current.Length).Split('\\')) {
            if (part.Length == 0) continue;
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                throw new Problem(LocalOnly);
        }
        return full;
    }

    static string Special(Environment.SpecialFolder folder)
    {
        return LocalFolder(Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify));
    }

    static bool Occupied(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
    }

    static void CopyChecked(Item file, string source, string destination, ref int created)
    {
        string from = Path.Combine(source, file.Name);
        try {
            if ((File.GetAttributes(from) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw new Problem("Нужен обычный файл: " + file.Name, "Expected a regular file: " + file.Name);
            using (FileStream input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream output = new FileStream(Path.Combine(destination, file.Name), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                ++created;
                input.CopyTo(output);
                output.Position = 0;
                string hash;
                using (SHA256 sha = SHA256.Create())
                    hash = BitConverter.ToString(sha.ComputeHash(output)).Replace("-", "");
                if (!String.Equals(hash, file.Hash, StringComparison.OrdinalIgnoreCase))
                    throw new Problem("Не совпадает SHA-256: " + file.Name + ". Проверьте архив.",
                        "SHA-256 mismatch: " + file.Name + ". Check the archive.");
            }
        } catch (FileNotFoundException) {
            throw new Problem("Не найден " + file.Name + ". Распакуйте весь архив.",
                "Missing file: " + file.Name + ". Extract the entire archive.");
        }
    }

    static void NewFolder(string path)
    {
        if (!CreateDirectoryW(path, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    static void Clean(string dir, Item[] files, int created)
    {
        // Scanner handles can transiently block cleanup. Retry only our own files,
        // never recurse and never follow a replaced staging directory.
        for (int attempt = 0; attempt < 6; attempt++) {
            try {
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return;
                for (int i = 0; i < created; i++) File.Delete(Path.Combine(dir, files[i].Name));
                Directory.Delete(dir, false);
                return;
            } catch (DirectoryNotFoundException) { return; }
              catch (IOException) { }
              catch (UnauthorizedAccessException) { }
            Thread.Sleep(20 << attempt);
        }
    }

    internal static SetupText Install(bool auto, bool russian)
    {
        string parent = Special(Environment.SpecialFolder.LocalApplicationData);
        string source = LocalFolder(AppDomain.CurrentDomain.BaseDirectory);
        InstallFiles(source, parent);
        return Activate(Path.Combine(parent, "Rech"), auto, russian);
    }

    internal static void InstallFiles(string source, string parent)
    {
        string target = Path.Combine(parent, "Rech");
        if (Occupied(target)) throw new Problem(Exists);
        foreach (Item file in ProgramFiles) {
            if (file.Hash == null || file.Hash.Length != 64 || !Array.TrueForAll(file.Hash.ToCharArray(), Uri.IsHexDigit))
                throw new Problem("Ошибка сборки: нет SHA-256 для " + file.Name,
                    "Invalid package: missing or invalid SHA-256 for " + file.Name);
        }
        string speech;
        try {speech = LocalFolder(Path.Combine(source, "models"));}
        catch (IOException) {
            throw new Problem("Распакуйте архив целиком, вместе с папкой models.",
                "Extract the entire archive, including the models folder.");
        }
        string stage = Path.Combine(parent, ".Rech-" + Guid.NewGuid().ToString("N"));
        string models = Path.Combine(stage, "models");
        int programsWritten = 0, modelsWritten = 0;
        bool published = false, madeModels = false;
        NewFolder(stage);
        try {
            NewFolder(models);
            madeModels = true;
            foreach (Item f in ProgramFiles) CopyChecked(f, source, stage, ref programsWritten);
            foreach (Item f in Models) CopyChecked(f, speech, models, ref modelsWritten);
            // Same parent, no merge or replacement, even with two concurrent installers.
            Directory.Move(stage, target);
            published = true;
        } finally {
            if (!published) {
                if (madeModels) Clean(models, Models, modelsWritten);
                Clean(stage, ProgramFiles, programsWritten);
            }
        }
    }

    static SetupText Activate(string target, bool auto, bool russian)
    {
        SetupText result = new SetupText("Речь установлена.", "Rech is installed.");
        try {
            Shortcut(target, Special(Environment.SpecialFolder.Programs),
                russian ? "Речь — История.lnk" : "Rech — History.lnk", BuildHashes.HistoryArguments);
        } catch (Exception) {
            result = result.WithLine(new SetupText("Ярлык истории не добавлен.", "Could not add the History shortcut."));
        }
        if (auto) {
            try { result = result.WithLine(Autostart(target, russian)); }
            catch (Exception) { result = result.WithLine(StartupUnchanged); }
        }
        try {
            var info = new System.Diagnostics.ProcessStartInfo(Path.Combine(target, "Rech.exe"), "--tray");
            info.WorkingDirectory = target;
            info.UseShellExecute = false;
            using(var child=System.Diagnostics.Process.Start(info)) {
                if (child.WaitForExit(650)) result = result.WithLine(new SetupText(
                    "Закройте копию из архива и запустите установленный Rech.exe.",
                    "Close the portable copy and run the installed Rech.exe."));
            }
        } catch {
            result = result.WithLine(new SetupText("Запустите установленный Rech.exe.", "Run the installed Rech.exe."));
        }
        return result;
    }

    static dynamic Com(string name)
    {
        return Activator.CreateInstance(Type.GetTypeFromProgID(name, true));
    }

    static void Shortcut(string target, string folder, string name, string args)
    {
        string link = Path.Combine(folder, name);
        if (Occupied(link)) throw new IOException();
        string temp = Path.Combine(Path.GetDirectoryName(target), ".Rech-" + Guid.NewGuid().ToString("N"));
        NewFolder(temp);
        string draft = Path.Combine(temp, "new.lnk");
        bool saved = false;
        try {
            dynamic shell = Com("WScript.Shell");
            dynamic shortcut = shell.CreateShortcut(draft);
            shortcut.TargetPath = Path.Combine(target, "Rech.exe");
            shortcut.WorkingDirectory = target;
            shortcut.Arguments = args;
            shortcut.IconLocation = Path.Combine(target, "rech.ico") + ",0";
            shortcut.Save();
            saved = true;
            File.Move(draft, link); // Never overwrite an existing shortcut.
            saved = false;
        } finally {
            try {
                if (saved) File.Delete(draft);
                Directory.Delete(temp, false);
            } catch (Exception) { }
        }
    }

    static SetupText Autostart(string target, bool russian)
    {
        string folder = Special(Environment.SpecialFolder.Startup);
        const string ruName = "Речь.lnk", enName = "Rech.lnk";
        if (Occupied(Path.Combine(folder, ruName)) || Occupied(Path.Combine(folder, enName)))
            return StartupUnchanged;
        try {
            Schedule(target);
            return new SetupText("Автозапуск с перезапуском при сбое.", "Starts at sign-in and restarts after a crash.");
        } catch (UnauthorizedAccessException) { }
        catch (COMException ex) {
            if (ex.ErrorCode != unchecked((int)0x80070005) && ex.ErrorCode != unchecked((int)0x80070522)) throw;
        }
        Shortcut(target, folder, russian ? ruName : enName, "--tray");
        return new SetupText("Автозапуск через ярлык, без перезапуска.",
            "Starts via a shortcut. No automatic restart after a crash.");
    }

    static void Schedule(string target)
    {
        const int CreateOnly = 2, InteractiveToken = 3, Logon = 9, Exec = 0;
        string sid;
        using (WindowsIdentity user = WindowsIdentity.GetCurrent()) sid = user.User.Value;
        dynamic service = Com("Schedule.Service");
        service.Connect();
        dynamic root = service.GetFolder(@"\");
        dynamic task = service.NewTask(0);
        task.Principal.UserId = sid;
        task.Principal.LogonType = InteractiveToken;
        task.Principal.RunLevel = 0;
        dynamic settings = task.Settings;
        settings.MultipleInstances = 2;
        settings.DisallowStartIfOnBatteries = false;
        settings.StopIfGoingOnBatteries = false;
        settings.ExecutionTimeLimit = "PT0S";
        settings.RestartInterval = "PT1M";
        settings.RestartCount = 10;
        settings.StartWhenAvailable = true;
        dynamic trigger = task.Triggers.Create(Logon);
        trigger.UserId = sid;
        dynamic action = task.Actions.Create(Exec);
        action.Path = Path.Combine(target, "Rech.exe");
        action.WorkingDirectory = target;
        action.Arguments = "--tray";
        root.RegisterTaskDefinition("Rech-Logon-" + sid, task, CreateOnly, sid, null, InteractiveToken, null);
    }
}
