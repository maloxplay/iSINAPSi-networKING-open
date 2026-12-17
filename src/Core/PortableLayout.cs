// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;

namespace ISinapsiNetworking.Core
{
    /// <summary>
    /// Dove mettere la cartella dei dati portable.
    /// Se l'eseguibile sta in «Nome.app/Contents/MacOS», i dati vanno accanto al bundle .app
    /// (non dentro il bundle). Altrimenti restano accanto all'eseguibile (portable Windows).
    /// </summary>
    public static class PortableLayout
    {
        public static string DataSibling(string exeDir)
        {
            if (string.IsNullOrWhiteSpace(exeDir)) return exeDir;
            var macos = exeDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.Equals(Path.GetFileName(macos), "MacOS", StringComparison.OrdinalIgnoreCase)) return macos;
            var contents = Path.GetDirectoryName(macos);
            if (contents == null || !string.Equals(Path.GetFileName(contents), "Contents", StringComparison.OrdinalIgnoreCase)) return macos;
            var app = Path.GetDirectoryName(contents);
            if (app == null || !app.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) return macos;
            var parent = Path.GetDirectoryName(app);
            return string.IsNullOrEmpty(parent) ? macos : parent;
        }
    }
}
