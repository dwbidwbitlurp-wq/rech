// SPDX-License-Identifier: GPL-3.0-or-later
// Exercise the real staging/verification path without touching autostart, shortcuts or installed apps.
using System;
using System.IO;
internal static class TestInstall {
    static int Main(string[] args) {
        string source = Path.GetFullPath(args[0]);
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"RechSetupTest-"+Guid.NewGuid().ToString("N"))).FullName;
        try {
            Installer.InstallFiles(source,dir);
            string good=Path.Combine(dir,"Rech"),bad=Directory.CreateDirectory(Path.Combine(dir,"test")).FullName;
            if(Directory.GetFiles(good,"*",SearchOption.AllDirectories).Length!=11)throw new Exception("Unexpected files");
            Console.WriteLine("OK: offline installation (11 files, all verified)");
            try{Installer.InstallFiles(source,dir);throw new Exception("Overwrite");}catch(Installer.Problem){Console.WriteLine("OK: won't overwrite an existing profile");}
            File.AppendAllText(Path.Combine(good,"models","tinypar.tpar"),"x");
            try{Installer.InstallFiles(good,bad);throw new Exception("Modified model accepted");}catch(Installer.Problem){if(Directory.GetFileSystemEntries(bad).Length!=0)throw;Console.WriteLine("OK: modified model rejected, clean rollback");}
        }finally{Directory.Delete(dir,true);}return 0;
    }
}
