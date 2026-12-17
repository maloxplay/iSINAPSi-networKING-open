// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using ISinapsiNetworking.Core;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using ISinapsiNetworking.Report;

namespace ISinapsiNetworking.UI
{
    /// <summary>Salvataggio dei report brevi (CSV, HTML e PDF) in Esportazioni, con il timbro del tecnico. Il file non si apre da solo:
    /// restituisce il percorso, e solo i pulsanti «Apri file» / «Apri cartella» di OperationBar lo aprono, su clic.</summary>
    internal static class Exporter
    {
        /// <summary>alpha14: registra l'export nella lavorazione attiva (sezione, titolo, sintesi) per la Relazione tecnica complessiva.</summary>
        public static void Record(NkContext ctx, string section, string title, IEnumerable<string> summary, string path)
        {
            if (ctx.Job == null) return;
            var sec = section switch { "qualita-rete" => "Qualità rete", "mappa-rete" => "Mappa di rete", var x when x.StartsWith("speed") || x.StartsWith("internet") => "Speed test", var x when x.StartsWith("wifi") => "Wi-Fi", var x when x.StartsWith("tvcc") => "TVCC", var x when x.StartsWith("cavo") || x.StartsWith("collaudo") => "Collaudo cavi/link", _ => section };
            JobStore.AddSection(ctx.Job, sec, title, string.Join(" · ", summary), path);
        }
        public static async Task<string?> Save(NkContext ctx, SimpleReport r, string prefix, string kind)
        {
            r.Stamp = ctx.Data.Stamp?.Text() ?? "";
            r.Job = ctx.Job?.Header ?? "";
            string path;
            try
            {
                path = SafeIo.FreeFile(SafeIo.EnsureDir(ctx.ExportDir), r.FileStem(prefix), "." + kind); // alpha14: cartella della lavorazione attiva
                if (kind == "csv") SafeIo.WriteAllText(path, r.Csv(), new UTF8Encoding(true)); // BOM per Excel italiano
                else if (kind == "html") SafeIo.WriteAllText(path, r.Html(), new UTF8Encoding(false));
                else { var bytes = await Task.Run(() => r.Pdf(PdfReport.LoadLogo())); SafeIo.WriteAllBytes(path, bytes); }
            }
            catch (Exception ex) { await Dialogs.Show(ctx.MainWindow, "Esportazione non riuscita. " + SafeIo.Describe(ex), Brand.Name, warning: true); return null; }
            FileLog.Write("Esportato " + path);
            Record(ctx, prefix, r.Title, r.Rows.Where(x => x.value.Length > 0).Take(4).Select(x => x.key + " " + x.value), path);
            ctx.Notify("Esportato " + kind.ToUpperInvariant() + ": " + path + " (non viene aperto automaticamente)", false);
            ctx.Status("Esportato: " + path);
            return path;
        }
    }
}
