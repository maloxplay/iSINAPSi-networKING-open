// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace ISinapsiNetworking.Core
{
    public enum SessionKind { Ssh, Serial, Telnet }

    /// <summary>
    /// Sessione salvata. NON contiene segreti: password e passphrase stanno solo in Gestione credenziali di Windows
    /// (destinazione "iSINAPSi-networKING:sessione:&lt;Id&gt;"). Folder = percorso "Cliente/Sito" per l'albero.
    /// LegacySsh (alpha7) è l'opzione «apparati vecchi».
    /// </summary>
    [DataContract]
    public sealed class SessionInfo
    {
        [OnDeserializing] private void NkDefaults(StreamingContext c) => DataDefaults.Apply(this); // campi assenti nei dati delle versioni precedenti
        [DataMember(Order = 1)] public string Id { get; set; } = Guid.NewGuid().ToString("N");
        [DataMember(Order = 2)] public string Name { get; set; } = "";
        [DataMember(Order = 3)] public string Folder { get; set; } = "";
        [DataMember(Order = 4)] public SessionKind Kind { get; set; } = SessionKind.Ssh;
        [DataMember(Order = 5)] public string Host { get; set; } = "";
        [DataMember(Order = 6)] public int Port { get; set; } = 22;
        [DataMember(Order = 7)] public string User { get; set; } = "";
        /// <summary>Percorso della chiave privata (OpenSSH/PEM). Vuoto = autenticazione con password.</summary>
        [DataMember(Order = 8)] public string KeyFile { get; set; } = "";
        [DataMember(Order = 9)] public string ComPort { get; set; } = "COM1";
        [DataMember(Order = 10)] public int Baud { get; set; } = 9600;
        [DataMember(Order = 11)] public int DataBits { get; set; } = 8;
        [DataMember(Order = 12)] public string Parity { get; set; } = "None";
        [DataMember(Order = 13)] public string StopBits { get; set; } = "One";
        [DataMember(Order = 14)] public string Flow { get; set; } = "None";
        [DataMember(Order = 15)] public string NewLine { get; set; } = "CR";
        [DataMember(Order = 16)] public bool LocalEcho { get; set; }
        [DataMember(Order = 17)] public bool Log { get; set; }
        [DataMember(Order = 18)] public string Encoding { get; set; } = "utf-8";
        [DataMember(Order = 19)] public string Notes { get; set; } = "";
        [DataMember(Order = 20)] public int KeepAliveSeconds { get; set; } = 30;
        /// <summary>alpha7: se true, la sessione offre anche algoritmi deboli (SHA-1, CBC, 3DES, group1) per apparati vecchi. Di default è disattivato.</summary>
        [DataMember(Order = 21)] public bool LegacySsh { get; set; }

        public string CredentialName => "sessione:" + Id;

        public string Describe() => Kind switch
        {
            SessionKind.Serial => $"{ComPort} {Baud} {DataBits}{ParityLetter}{StopLetter} flusso {Flow}",
            SessionKind.Telnet => $"telnet {Host}:{Port}",
            _ => $"ssh {(User.Length > 0 ? User + "@" : "")}{Host}:{Port}{(KeyFile.Length > 0 ? " (chiave)" : "")}{(LegacySsh ? " (apparati vecchi)" : "")}"
        };

        private string ParityLetter => Parity switch { "Even" => "E", "Odd" => "O", "Mark" => "M", "Space" => "S", _ => "N" };
        private string StopLetter => StopBits switch { "Two" => "2", "OnePointFive" => "1.5", _ => "1" };

        public SessionInfo Clone()
        {
            var c = (SessionInfo)MemberwiseClone();
            c.Id = Guid.NewGuid().ToString("N");
            return c;
        }
    }

    /// <summary>Predefiniti di console seriale per produttore (da verificare sul manuale del singolo modello).</summary>
    /// <summary>alpha14: nomi leggibili delle porte COM da WMI Win32_PnPEntity («USB-SERIAL CH340 (COM5)», produttore) e voce per l'elenco.</summary>
    public static class SerialNames
    {
        public static readonly int[] Bauds = { 9600, 19200, 38400, 57600, 115200, 1200, 2400, 4800, 230400, 460800, 921600 };
        public static Dictionary<string, string> FromPnp(IEnumerable<(string name, string manufacturer)> entities)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, man) in entities)
            {
                var m = System.Text.RegularExpressions.Regex.Match(name ?? "", @"\((COM\d+)\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (!m.Success) continue;
                var label = (name ?? "").Trim(); var mf = (man ?? "").Trim();
                if (mf.Length > 0 && !mf.StartsWith("(") && label.IndexOf(mf, StringComparison.OrdinalIgnoreCase) < 0) label += " · " + mf;
                d[m.Groups[1].Value.ToUpperInvariant()] = label;
            }
            return d;
        }
        public static string Item(string port, string description) => description.Length == 0 ? port : description.Contains("(" + port + ")", StringComparison.OrdinalIgnoreCase) ? port + " — " + description.Replace("(" + port + ")", "").Replace("  ", " ").Trim() : port + " — " + description;
        public static string PortOf(string item) => (item ?? "").Split(new[] { " — ", " - ", " " }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "";
    }

    public sealed class SerialPreset
    {
        public string Name = ""; public int Baud; public int DataBits = 8; public string Parity = "None"; public string StopBits = "One"; public string Flow = "None"; public string Note = "";
        public override string ToString() => Name;

        public static readonly SerialPreset[] All =
        {
            new SerialPreset { Name = "Cisco IOS / IOS-XE / ASA (9600 8N1)", Baud = 9600, Note = "Cavo rollover RJ45 o porta USB console" },
            new SerialPreset { Name = "MikroTik RouterOS (115200 8N1)", Baud = 115200 },
            new SerialPreset { Name = "HP/Aruba ProCurve, ArubaOS-Switch (9600 8N1)", Baud = 9600 },
            new SerialPreset { Name = "Aruba CX, AOS-CX (115200 8N1)", Baud = 115200 },
            new SerialPreset { Name = "Ubiquiti EdgeRouter/EdgeSwitch/UniFi (115200 8N1)", Baud = 115200 },
            new SerialPreset { Name = "Huawei VRP (9600 8N1)", Baud = 9600 },
            new SerialPreset { Name = "Fortinet FortiGate (9600 8N1)", Baud = 9600 },
            new SerialPreset { Name = "Juniper Junos (9600 8N1)", Baud = 9600 },
            new SerialPreset { Name = "Generico 38400 8N1", Baud = 38400 },
            new SerialPreset { Name = "Generico 57600 8N1", Baud = 57600 },
        };
    }

    [DataContract]
    public sealed class AppData
    {
        [OnDeserializing] private void NkDefaults(StreamingContext c) => DataDefaults.Apply(this); // campi assenti nei dati delle versioni precedenti
        [DataMember(Order = 1)] public List<SessionInfo> Sessions { get; set; } = new List<SessionInfo>();
        [DataMember(Order = 2)] public List<NicProfile> NicProfiles { get; set; } = new List<NicProfile>();
        [DataMember(Order = 3)] public int Version { get; set; } = 1;
        [DataMember(Order = 4)] public List<KnownDevice> KnownDevices { get; set; } = new List<KnownDevice>();
        [DataMember(Order = 5)] public string LastScanRange { get; set; } = "";
        /// <summary>Preset di scansione salvati dall'utente (senza community SNMP: quella sta nell'archivio credenziali).</summary>
        [DataMember(Order = 6)] public List<ScanProfile> ScanPresets { get; set; } = new List<ScanProfile>();
        [DataMember(Order = 7)] public string LastScanPreset { get; set; } = "Rapida";
        /// <summary>Timbro del tecnico su PDF/HTML/CSV (alpha4). Nei dati delle versioni precedenti manca: DataDefaults lo ricrea.</summary>
        [DataMember(Order = 8)] public TechStamp Stamp { get; set; } = new TechStamp();
        /// <summary>Ultimi parametri dello speed test LAN (nessun token salvato: il token vale solo per la sessione del server).</summary>
        [DataMember(Order = 9)] public string LanSpeedServer { get; set; } = "";
        [DataMember(Order = 10)] public int LanSpeedPort { get; set; } = 5299;
        /// <summary>Server LibreSpeed personalizzato (URL base), facoltativo.</summary>
        [DataMember(Order = 11)] public string LibreSpeedCustom { get; set; } = "";
        /// <summary>Ultime scelte del modulo «Collaudo cavi/link» (alpha9-test). Nessun token salvato.</summary>
        [DataMember(Order = 12)] public CablePrefs Cable { get; set; } = new CablePrefs();
        /// <summary>alpha10: cartella dello storico speed test (vuota = «Storico» nella cartella dati, accanto all'exe se portable).</summary>
        [DataMember(Order = 13)] public string SpeedHistoryFolder { get; set; } = "";
        [DataMember(Order = 14)] public string SpeedLabel { get; set; } = "";
        /// <summary>alpha13: ultime scelte del test «Qualità rete».</summary>
        [DataMember(Order = 15)] public int QualityMinutes { get; set; } = 15;
        [DataMember(Order = 16)] public string QualityLabel { get; set; } = "";
        /// <summary>alpha14: schede escluse dai test (nome o GUID): mai scelte in automatico; Windows non viene modificato.</summary>
        [DataMember(Order = 17)] public List<string> ExcludedNics { get; set; } = new List<string>();
        /// <summary>alpha14: scheda scelta per sezione («sezione|nome»; vuoto = automatica consigliata).</summary>
        [DataMember(Order = 18)] public List<string> NicChoices { get; set; } = new List<string>();
        /// <summary>alpha14: lavorazione attiva globale (cartella), comune a tutte le sezioni.</summary>
        [DataMember(Order = 19)] public string ActiveJob { get; set; } = "";
        /// <summary>alpha14.2: ultimo server dello speed test Internet (URL base): sondato per primo la volta successiva.</summary>
        [DataMember(Order = 20)] public string SpeedLastServer { get; set; } = "";
        /// <summary>alpha15 (t708u): sfondo dei grafici negli export HTML/PDF. true = bianco (predefinito, adatto alla stampa); false = nero come a schermo. Il CSV non ha grafici.</summary>
        [DataMember(Order = 21)] public bool ExportChartLight { get; set; } = true;
        /// <summary>alpha15 v7: sfondo di stampa, PDF, PNG e SVG della mappa di rete. false = bianco (predefinito, risparmia inchiostro); true = nero (Matrix). Vale per le nuove mappe; ogni mappa salvata conserva la propria scelta.</summary>
        [DataMember(Order = 22)] public bool MapPrintDark { get; set; }
        /// <summary>alpha16: collaudo prestazionale con il server di test (soglie, tarature, server di test noti, motore iperf3).</summary>
        /// <summary>alpha16.7: «Personalizzazione report» (logo, azienda, contatti) sui file generati. Vuota = file predefiniti.</summary>
        [DataMember(Order = 24)] public ReportBrandingData Branding { get; set; } = new ReportBrandingData();
    }

    [DataContract]
    public sealed class CablePrefs
    {
        [OnDeserializing] private void NkDefaults(StreamingContext c) => DataDefaults.Apply(this);
        [DataMember(Order = 1)] public int Category { get; set; } = 2;
        [DataMember(Order = 2)] public int Terminator { get; set; } = 1;
        [DataMember(Order = 3)] public string Host { get; set; } = "";
        [DataMember(Order = 4)] public int Port { get; set; } = 5201;
        [DataMember(Order = 5)] public string Model { get; set; } = "";
        [DataMember(Order = 6)] public int Seconds { get; set; } = 10;
        [DataMember(Order = 7)] public int Streams { get; set; } = 4;
        [DataMember(Order = 8)] public bool Bidir { get; set; } = true;
        [DataMember(Order = 9)] public bool Udp { get; set; } = true;
        [DataMember(Order = 10)] public int UdpMbps { get; set; }
        [DataMember(Order = 11)] public int LinkOnlySeconds { get; set; } = 60;
        [DataMember(Order = 12)] public string Location { get; set; } = "";
        [DataMember(Order = 13)] public string Customer { get; set; } = "";
        /// <summary>alpha10: cartella base delle lavorazioni (vuota = Documenti\iSINAPSi networKING\Lavorazioni).</summary>
        [DataMember(Order = 14)] public string SessionBase { get; set; } = "";
        [DataMember(Order = 15)] public string LastSession { get; set; } = "";
        [DataMember(Order = 16)] public bool ShowAllAdapters { get; set; }
        /// <summary>alpha16.5: archivio globale delle tarature valide (riusabili in altre lavorazioni), salvato con i dati dell'app.</summary>
        [DataMember(Order = 17)] public System.Collections.Generic.List<ISinapsiNetworking.Net.CableCalRecord> CalStore { get; set; } = new System.Collections.Generic.List<ISinapsiNetworking.Net.CableCalRecord>();
        /// <summary>Giorni di validità di una taratura riusata (predefinito 30) e riuso automatico.</summary>
        [DataMember(Order = 18)] public int CalMaxDays { get; set; } = 30;
        [DataMember(Order = 19)] public bool CalAutoReuse { get; set; } = true;
        /// <summary>alpha16.7: soglie di conformità della prova cavo/link (pagina «Soglie», sezione «Prova cavo/link»): throughput con e senza taratura, UDP e ping. Predefinite = valori storici.</summary>
        /// <summary>alpha16.7: «Sospendi Wi-Fi durante prova e taratura» (spento di default).</summary>
        [DataMember(Order = 21)] public bool SuspendWifi { get; set; } = true;
        /// <summary>alpha16.8: «Massime prestazioni durante prova e taratura» (acceso di default).</summary>
        [DataMember(Order = 22)] public bool MaxPerformance { get; set; } = true;
        [DataMember(Order = 20)] public ISinapsiNetworking.Net.CableThresholds Thr { get; set; } = new ISinapsiNetworking.Net.CableThresholds();
    }

    public static class JsonStore
    {
        public static T Load<T>(string path) where T : class, new()
        {
            if (!File.Exists(path)) return new T();
            using (var fs = File.OpenRead(path))
            {
                var ser = new DataContractJsonSerializer(typeof(T));
                return DataDefaults.Sanitize((ser.ReadObject(fs) as T) ?? new T());
            }
        }

        /// <summary>Salvataggio atomico: file temporaneo e sostituzione, con copia .bak della versione precedente.</summary>
        public static void Save<T>(string path, T data)
        {
            SafeIo.EnsureDir(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var tmp = path + ".tmp";
            try
            {
                using (var fs = File.Create(tmp))
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(fs, new UTF8Encoding(false), true, true, "  "))
                {
                    new DataContractJsonSerializer(typeof(T)).WriteObject(w, data);
                }
                if (File.Exists(path)) File.Copy(path, path + ".bak", true);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { throw SafeIo.Wrap(ex, path, false); }
        }

        public static IEnumerable<string> Folders(IEnumerable<SessionInfo> s) =>
            s.Select(x => x.Folder.Trim('/', ' ')).Where(f => f.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase);
    }
}
