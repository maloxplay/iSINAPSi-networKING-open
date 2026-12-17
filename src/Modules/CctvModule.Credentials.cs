// SPDX-License-Identifier: GPL-3.0-only
// iSINAPSi | networKING · TVCC · developed by Manuele Cesarini overnext
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ISinapsiNetworking.Net.Cctv;
using ISinapsiNetworking.UI;

namespace ISinapsiNetworking.Modules
{
    internal sealed partial class CctvModule
    {
        internal CctvCredentialStore? CredStore;
        internal CheckBox RememberCreds = null!, RememberBuilder = null!;
        internal TextBox DetailUser = null!, DetailPass = null!;
        internal CheckBox RememberDetail = null!;
        internal TextBlock CredInfo = null!, CredHintBar = null!;
        internal StackPanel CredList = null!;
        internal TextBox MasterPass = null!;
        bool _credTried;
        internal string RouteWarning = "";

        internal CctvCredentialStore Store16()
        {
            if (CredStore == null) CredStore = new CctvCredentialStore(Path.Combine(AppPaths.Data, "TVCC"));
            if (!_credTried) { _credTried = true; try { CredStore.Load(); } catch (CctvMasterPasswordRequired) { } catch { } }
            return CredStore;
        }

        internal CheckBox RememberBox(string name)
        {
            var c = Ui.Check("Ricorda credenziali per questo IP", false); c.Name = name; return c;
        }

        /// <summary>Credenziali salvate per l'apparato (IP, oppure stesso MAC se l'IP è cambiato).</summary>
        internal CctvSavedCredential? SavedFor(string ip, string mac = "")
        {
            var s = Store16();
            if (s.Locked) return null;
            return s.Find(ip, mac);
        }

        internal void RememberIfAsked(CheckBox box, string ip, string user, string pass, string mac = "")
        {
            if (box?.IsChecked != true || ip.Trim().Length == 0 || user.Trim().Length == 0) return;
            var s = Store16();
            if (s.Locked) { Log("Credenziali salvate protette da password principale: aprile da «Credenziali salvate»."); return; }
            try { s.Remember(ip.Trim(), user.Trim(), pass ?? "", mac); RefreshCredList(); }
            catch (Exception ex) { Log("Credenziali non salvate: " + Core.SafeIo.Describe(ex)); }
        }

        /// <summary>Dopo la ricerca: riempie le credenziali del passo 2 se tutti gli apparati salvati hanno le stesse, e segna le righe.</summary>
        internal void PrefillAfterScan()
        {
            var saved = Devices.Select(d => SavedFor(d.Ip, d.Mac)).Where(x => x != null).Cast<CctvSavedCredential>().ToList();
            foreach (var c in saved)
            {
                var d = Devices.FirstOrDefault(x => x.Ip == c.Ip || (c.Mac.Length > 0 && x.Mac == c.Mac));
                if (d != null) DeviceCreds[d.Ip] = new CctvCredentials(c.User, c.Password);
            }
            if (saved.Count > 0 && saved.Select(c => c.User + "\n" + c.Password).Distinct().Count() == 1 && (Pass.Text ?? "").Length == 0)
            { User.Text = saved[0].User; Pass.Text = saved[0].Password; }
            RefreshResults();
        }

        internal void ApplyKeyIcons()
        {
            foreach (var r in ResultRows) r.KeyIcon = SavedFor(r.Ip, r.Mac) != null ? "\U0001F511" : "";
        }

        Control DetailCredRow()
        {
            DetailUser = Ui.Input("", 130, "utente"); DetailUser.Name = "tvcc-det-utente";
            DetailPass = Ui.Input("", 150, "password"); DetailPass.Name = "tvcc-det-password"; DetailPass.PasswordChar = '\u2022';
            RememberDetail = RememberBox("tvcc-det-ricorda");
            var use = Ui.Btn("Usa per questo apparato", () =>
            {
                var row = SelectedRow; if (row == null) return;
                var u = (DetailUser.Text ?? "").Trim();
                DeviceCreds[row.Ip] = new CctvCredentials(u, DetailPass.Text ?? "");
                RememberIfAsked(RememberDetail, row.Ip, u, DetailPass.Text ?? "", row.Mac);
                RefreshResults();
            });
            use.Name = "tvcc-det-usa";
            return Ui.Row(Ui.Label("Utente"), DetailUser, Ui.Label("Password"), DetailPass, use, RememberDetail);
        }

        internal void PrefillDetail(CctvResultRow row)
        {
            if (DetailUser == null) return;
            var c = DeviceCreds.TryGetValue(row.Ip, out var dc) ? new CctvSavedCredential { User = dc.User, Password = dc.Password } : SavedFor(row.Ip, row.Mac);
            DetailUser.Text = c?.User ?? ""; DetailPass.Text = c?.Password ?? "";
        }

        Control CredentialsCard()
        {
            CredInfo = Plain("", true); CredInfo.Name = "tvcc-cred-info";
            CredList = new StackPanel { Name = "tvcc-cred-elenco" };
            MasterPass = Ui.Input("", 200, "password principale (facoltativa)"); MasterPass.Name = "tvcc-cred-principale"; MasterPass.PasswordChar = '\u2022';
            var setMaster = Ui.Btn("Imposta password principale", () => MasterAction(true)); setMaster.Name = "tvcc-cred-imposta"; ToolTip.SetTip(setMaster, "Protegge l'archivio portatile delle credenziali TVCC con una password principale.");
            var clearMaster = Ui.Btn("Togli password principale", () => MasterAction(false)); clearMaster.Name = "tvcc-cred-togli"; ToolTip.SetTip(clearMaster, "Rimuove la password principale mantenendo l'archivio cifrato in AES-256.");
            var unlock = Ui.Btn("Apri con la password principale", () =>
            {
                try { Store16().Load(MasterPass.Text ?? ""); RefreshCredList(); }
                catch (Exception ex) { CredInfo.Text = Core.SafeIo.Describe(ex); }
            });
            unlock.Name = "tvcc-cred-apri";
            var delAll = Ui.Btn("Elimina tutte", () => { var s = Store16(); if (s.Locked) return; s.DeleteAll(); RefreshCredList(); RefreshResults(); });
            delAll.Name = "tvcc-cred-elimina-tutte";
            var card = Ui.Card(new StackPanel
            {
                Children =
                {
                    Ui.TitleBox("Credenziali salvate"),
                    Plain("Le credenziali ricordate restano solo nella cartella dati portatile accanto al programma (TVCC/cctv-credentials.dat), cifrate con AES-256. Copiando tutta la cartella su un altro PC o su una chiavetta continuano a funzionare. Per proteggerle se la chiavetta viene persa puoi impostare una password principale facoltativa: senza di essa il file non si legge.", true),
                    CredInfo, CredList,
                    Ui.Row(delAll),
                    Ui.Row(Ui.Label("Password principale"), MasterPass, unlock, setMaster, clearMaster)
                }
            });
            RefreshCredList();
            return card;
        }

        void MasterAction(bool set)
        {
            var s = Store16();
            if (s.Locked) { CredInfo.Text = "Prima apri le credenziali con la password principale attuale."; return; }
            var p = MasterPass.Text ?? "";
            if (set && p.Length < 6) { CredInfo.Text = "La password principale deve avere almeno 6 caratteri."; return; }
            try { s.SetMasterPassword(set ? p : null); MasterPass.Text = ""; RefreshCredList(); }
            catch (Exception ex) { CredInfo.Text = Core.SafeIo.Describe(ex); }
        }

        internal void RefreshCredList()
        {
            if (CredList == null) return;
            var s = Store16();
            CredList.Children.Clear();
            if (s.Locked) { CredInfo.Text = "Credenziali protette da password principale: scrivila qui sotto e premi «Apri con la password principale»."; return; }
            CredInfo.Text = (s.Items.Count == 0 ? "Nessuna credenziale salvata. " : $"{s.Items.Count} credenziali salvate. ") + (s.HasMasterPassword ? "Protezione: password principale." : "Protezione: chiave portatile nella cartella dati.");
            foreach (var c in s.Items.OrderBy(x => CctvEngine.IpKey(x.Ip)).ToList())
            {
                var ip = Ui.Input(c.Ip, 120); var user = Ui.Input(c.User, 110); var pass = Ui.Input(c.Password, 120); pass.PasswordChar = '\u2022';
                var note = Ui.Input(c.Note, 160, "nota");
                var save = Ui.Btn("Salva", () =>
                {
                    var old = c.Ip; c.Ip = (ip.Text ?? "").Trim(); c.User = user.Text ?? ""; c.Password = pass.Text ?? ""; c.Note = note.Text ?? ""; c.Saved = DateTime.Now;
                    try { s.Save(); } catch (Exception ex) { CredInfo.Text = Core.SafeIo.Describe(ex); }
                    RefreshCredList(); RefreshResults();
                });
                var del = Ui.Btn("Elimina", () => { s.Delete(c.Ip); RefreshCredList(); RefreshResults(); });
                CredList.Children.Add(Ui.Row(Ui.Label("IP"), ip, Ui.Label("Utente"), user, Ui.Label("Password"), pass, note, Plain(c.Saved.ToString("dd/MM/yyyy HH:mm"), true), save, del));
            }
        }
    }
}
