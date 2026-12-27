// SPDX-License-Identifier: GPL-3.0-or-later
// Exercise the real staging/verification path without touching autostart, shortcuts or installed apps.
using System;
using System.Globalization;
using System.IO;

internal static class TestInstall
{
    static void CheckLanguage(string culture, bool russian)
    {
        if (SetupText.UseRussian(CultureInfo.GetCultureInfo(culture)) != russian)
            throw new Exception("Unexpected installer language for " + culture);
    }

    // Only modify the temporary installed copy, never the release files.
    static void RejectChange(string copy, string destination, string relativePath)
    {
        string file = Path.Combine(copy, relativePath);
        string name = Path.GetFileName(file);
        long length = new FileInfo(file).Length;
        File.AppendAllText(file, "x");
        try {
            Installer.InstallFiles(copy, destination);
            throw new Exception("Modified file accepted: " + name);
        } catch (Installer.Problem ex) {
            if (!ex.Detail.For(true).Contains("Не совпадает SHA-256: " + name) ||
                !ex.Detail.For(false).Contains("SHA-256 mismatch: " + name) ||
                Directory.GetFileSystemEntries(destination).Length != 0) throw;
            Console.WriteLine("OK: modified {0} rejected, localized error, clean rollback", name);
        } finally {
            using (FileStream stream = File.OpenWrite(file)) stream.SetLength(length);
        }
    }

    static int Main(string[] args)
    {
        CheckLanguage("ru-RU", true);
        CheckLanguage("uk-UA", true);
        CheckLanguage("be-BY", true);
        CheckLanguage("kk-KZ", true);
        CheckLanguage("hy-AM", true);
        CheckLanguage("en-US", false);
        CheckLanguage("de-DE", false);
        Console.WriteLine("OK: installer language defaults");
        string source = Path.GetFullPath(args[0]);
        string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "RechSetupTest-" + Guid.NewGuid().ToString("N"))).FullName;
        try {
            Installer.InstallFiles(source, dir);
            string good = Path.Combine(dir, "Rech");
            string bad = Directory.CreateDirectory(Path.Combine(dir, "test")).FullName;
            if (Directory.GetFiles(good, "*", SearchOption.AllDirectories).Length != 12)
                throw new Exception("Unexpected files");
            Console.WriteLine("OK: offline installation (12 files, all verified)");
            try {
                Installer.InstallFiles(source, dir);
                throw new Exception("Overwrite");
            } catch (Installer.Problem) {
                Console.WriteLine("OK: won't overwrite an existing profile");
            }
            RejectChange(good, bad, "Речь.txt");
            RejectChange(good, bad, "Rech.txt");
            RejectChange(good, bad, Path.Combine("models", "tinypar.tpar"));
        } finally { Directory.Delete(dir, true); }
        return 0;
    }
}
