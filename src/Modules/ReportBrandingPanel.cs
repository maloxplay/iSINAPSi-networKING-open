// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using ISinapsiNetworking.Core;
using ISinapsiNetworking.Net;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    /// <summary>
    /// alpha16.7: «Personalizzazione report» (sezione Avanzate): logo, nome azienda e contatti che compaiono in cima a ogni file prodotto dal programma
    /// (rapporti, esportazioni, registri). Tutto facoltativo: con i campi vuoti i file restano identici a quelli predefiniti. L'interfaccia del programma non cambia.
    /// </summary>
    internal static class ReportBrandingPanel
    {
        public static string Folder => Path.Combine(AppPaths.Data, ReportBranding.FolderName);

        /// <summary>Applica la personalizzazione salvata (all'avvio).</summary>
        public static void ApplyStored(AppData data)
        {
            try { ReportBranding.Configure(data.Branding, Folder); } catch (Exception ex) { FileLog.Write("Personalizzazione report: " + ex.Message); ReportBranding.Clear(); }
        }

        public static Control Build(NkContext ctx)
        {
            var company = new TextBox { Name = "personalizza-azienda", Width = 460, Margin = new Thickness(0, 0, 8, 6), PlaceholderText = "Nome azienda (es. Rossi Impianti S.r.l.)", MaxLength = ReportBranding.MaxCompany, HorizontalAlignment = HorizontalAlignment.Left };
            var contacts = new TextBox { Name = "personalizza-contatti", MaxWidth = 620, MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Stretch, Height = 76, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 8, 6), MaxLength = ReportBranding.MaxContacts, PlaceholderText = "Contatti (facoltativo, testo libero): indirizzo, P.IVA, telefono, e-mail, sito web" };
            var preview = new Image { Name = "personalizza-anteprima", MaxHeight = 80, MaxWidth = 260, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, IsVisible = false };
            var logoInfo = new TextBlock { Name = "personalizza-logo-info", Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
            var info = new TextBlock { Name = "personalizza-stato", Foreground = Ui.TextDim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
            Bitmap? bmp = null;

            void ShowLogo()
            {
                var d = ctx.Data.Branding; bmp?.Dispose(); bmp = null; preview.Source = null; preview.IsVisible = false;
                if (d.LogoFile.Length > 0)
                {
                    try
                    {
                        var rp = d.LogoRaster.Length > 0 ? Path.Combine(Folder, d.LogoRaster) : Path.Combine(Folder, d.LogoFile);
                        if (File.Exists(rp)) { using var fs = File.OpenRead(rp); bmp = new Bitmap(fs); preview.Source = bmp; preview.IsVisible = true; }
                    }
                    catch { }
                    logoInfo.Text = "Logo: " + (d.LogoOriginalName.Length > 0 ? d.LogoOriginalName : d.LogoFile) + " (copiato nei dati del programma)";
                }
                else logoInfo.Text = "Nessun logo.";
            }
            void ShowStatus()
            {
                info.Text = ReportBranding.Active
                    ? "Personalizzazione ATTIVA: l'intestazione appare in cima a ogni file prodotto; il piè di pagina dei file riporta «" + Brand.Credit + "»."
                    : "Personalizzazione non attiva: i file escono come di default («" + Brand.Credit + "»).";
                info.Foreground = ReportBranding.Active ? Ui.Lime : Ui.TextDim;
            }
            void Load()
            {
                var d = ctx.Data.Branding; company.Text = d.Company; contacts.Text = d.Contacts; ShowLogo(); ShowStatus();
            }
            // salva testi e logo, riapplica a tutti i generatori
            void Commit(string? msg = null)
            {
                var d = ctx.Data.Branding;
                d.Company = ReportBranding.Clean(company.Text, ReportBranding.MaxCompany);
                d.Contacts = ReportBranding.Clean(contacts.Text, ReportBranding.MaxContacts);
                ReportBranding.Configure(d, Folder);
                ctx.Save(); ShowStatus();
                if (msg != null) { info.Text = msg + " " + info.Text; }
            }

            var bPick = Ui.Btn("Scegli logo…", async () =>
            {
                try
                {
                    var w = ctx.MainWindow; if (w == null) return;
                    var files = await w.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Logo (PNG o JPG)", AllowMultiple = false, FileTypeFilter = new[] { new FilePickerFileType("Immagini logo") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.svg" } } } });
                    var path = files.FirstOrDefault()?.TryGetLocalPath(); if (path == null) return;
                    SetLogo(path);
                }
                catch (Exception ex) { info.Text = "Logo non caricato: " + ex.Message; info.Foreground = Ui.Warn; }
            }); bPick.Name = "personalizza-logo-scegli";
            var bRemove = Ui.Btn("Rimuovi logo", () => { ReportBranding.RemoveLogoFiles(ctx.Data.Branding, Folder); Commit(); ShowLogo(); }); bRemove.Name = "personalizza-logo-rimuovi";
            var bSave = Ui.Btn("Salva personalizzazione", () => Commit("Salvata."), true); bSave.Name = "personalizza-salva";
            var bReset = Ui.Btn("Azzera tutto", () =>
            {
                ReportBranding.RemoveLogoFiles(ctx.Data.Branding, Folder);
                ctx.Data.Branding = new ReportBrandingData(); company.Text = ""; contacts.Text = "";
                ReportBranding.Configure(ctx.Data.Branding, Folder); ctx.Save(); ShowLogo(); ShowStatus();
            }); bReset.Name = "personalizza-azzera";
            company.LostFocus += (o, e) => Commit(); contacts.LostFocus += (o, e) => Commit();

            // usato anche dai test: carica un logo da file
            void SetLogo(string path)
            {
                var err = ReportBranding.CheckLogo(path);
                if (err != null) { info.Text = "Logo non accettato: " + err; info.Foreground = Ui.Warn; return; }
                byte[]? raster = null;
                ReportBranding.StoreLogo(ctx.Data.Branding, path, Folder, raster);
                Commit(); ShowLogo();
            }
            LoadLogoHook = SetLogo;

            Load();
            var panel = new StackPanel { Name = "personalizza-pannello" };
            panel.Children.Add(Ui.Title("Personalizzazione report"));
            panel.Children.Add(Ui.Card(new StackPanel
            {
                Children =
                {
                    Ui.Label("Facoltativa. Logo, nome azienda e contatti compaiono in cima a ogni file prodotto dal programma (rapporti HTML e PDF, esportazioni CSV, TXT e JSON, registri, mappe). Con tutti i campi vuoti i file restano identici a quelli predefiniti. L'interfaccia del programma non viene modificata.", true),
                    Ui.Label("Logo (PNG o JPG, massimo 3 MB)", true),
                    Ui.Row(bPick, bRemove), preview, logoInfo,
                    Ui.Label("Nome azienda", true), company,
                    Ui.Label("Contatti (facoltativo, testo libero)", true), contacts,
                    Ui.Row(bSave, bReset), info,
                }
            }));
            return panel;
        }

        /// <summary>Solo per i test: carica un logo come se fosse scelto con il pulsante.</summary>
        internal static Action<string>? LoadLogoHook;
    }
}
