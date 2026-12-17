// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Platform;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// alpha5: unico punto che apre un file esportato o la sua cartella. Chiamato SOLO dai gestori di clic dei pulsanti
    /// «Apri file» / «Apri cartella» di OperationBar (verificato da una guardia nei test); mai dal percorso di esportazione.
    /// </summary>
    internal static class ExportOpener
    {
        /// <summary>Sostituibile nei test dell'interfaccia (nessun processo reale).</summary>
        internal static ILauncher? Override;
        private static ILauncher Launcher => Override ?? PlatformServices.Current.Launcher;

        public static bool OpenFile(NkContext ctx, string path) => Run(ctx, path, false);
        public static bool OpenFolder(NkContext ctx, string path) => Run(ctx, path, true);

        /// <summary>Cartelle dell'app che si possono aprire (anche le loro sottocartelle).</summary>
        internal static IEnumerable<string?> Roots(NkContext ctx)
        {
            yield return AppPaths.ExportsPath;
            yield return AppPaths.Data;
            yield return ISinapsiNetworking.Net.CableSessionStore.FallbackBase;
            string? s = null; try { s = ISinapsiNetworking.Net.CableSessionStore.PeekBase(ctx.Data.Cable?.SessionBase); } catch { }
            yield return s;
        }

        private static bool Run(NkContext ctx, string path, bool folder)
        {
            string? why; string full;
            bool isDir = folder && System.IO.Directory.Exists(path);
            if (isDir) why = ExportOpen.ValidateFolder(path, Roots(ctx), out full);
            else why = ExportOpen.Validate(path, AppPaths.ExportsPath, out full);
            if (why != null) { FileLog.Write("Apertura rifiutata (" + why + "): " + path); ctx.Notify("Apertura non consentita: " + why + ".", true); return false; }
            try
            {
                if (isDir) Launcher.OpenFolder(full); else if (folder) Launcher.RevealFile(full); else Launcher.OpenFile(full);
                FileLog.Write((folder ? "Aperta la cartella di " : "Aperto ") + full + " (su richiesta)");
                return true;
            }
            catch (Exception ex) { ctx.Notify("Impossibile aprire il file o la cartella. " + SafeIo.Describe(ex), true); return false; }
        }
    }
}
