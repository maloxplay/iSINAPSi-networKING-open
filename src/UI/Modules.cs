// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using ISinapsiNetworking.Core;

namespace ISinapsiNetworking.UI
{
    /// <summary>
    /// Sistema a moduli (PROGETTO.md §3): ogni modulo implementa INkModule ed è scoperto per riflessione all'avvio; aggiungere
    /// un modulo = aggiungere una classe, senza toccare la finestra principale. Le voci del menu del tasto destro sulla tabella
    /// dei dispositivi sono IDeviceAction registrate dai moduli (es. il modulo SNMP aggiungerà "SNMP walk", il VoIP "SIP OPTIONS").
    /// In 0.1 i moduli sono interni all'exe; i moduli esterni (DLL) sono in roadmap, solo con impronta SHA-256 approvata.
    /// </summary>
    internal interface INkModule
    {
        string Id { get; }
        string Title { get; }
        /// <summary>Numero del modulo nella specifica (1-11) per l'ordine nella barra di navigazione; 99 = Info.</summary>
        int Order { get; }
        void Initialize(NkContext ctx);
        Control CreateView();
    }

    /// <summary>alpha16.1: modulo che vive DENTRO un'altra sezione (non ha una voce propria nel menu e non è scoperto da <see cref="NkContext.Discover"/>).</summary>
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class EmbeddedModuleAttribute : Attribute { }

    /// <summary>Modulo con lavoro da chiudere quando si esce (server temporanei, regole temporanee): chiamato dalla finestra principale.</summary>
    internal interface IClosingModule
    {
        System.Threading.Tasks.Task OnClosingAsync();
    }

    internal interface IDeviceAction
    {
        /// <summary>Gruppo nel menu: "Accesso", "Diagnostica", "Strumenti", "Copia".</summary>
        string Group { get; }
        string Text { get; }
        bool AppliesTo(HostResult h);
        void Execute(HostResult h);
    }

    internal sealed class DeviceAction : IDeviceAction
    {
        public string Group { get; set; } = "Strumenti";
        public string Text { get; set; } = "";
        public Func<HostResult, bool> When { get; set; } = _ => true;
        public Action<HostResult> Run { get; set; } = _ => { };
        public bool AppliesTo(HostResult h) => When(h);
        public void Execute(HostResult h) => Run(h);
    }

    /// <summary>Servizi condivisi tra i moduli.</summary>
    internal sealed class NkContext
    {
        public AppData Data { get; }
        public OuiDb Oui { get; }
        public Window MainWindow { get; }
        public List<IDeviceAction> DeviceActions { get; } = new List<IDeviceAction>();
        public List<INkModule> Modules { get; } = new List<INkModule>();
        public Action<string> Status { get; set; } = _ => { };
        /// <summary>Notifica evidente sulla barra di stato (simbolo + testo; warn = colore di avviso per qualche secondo).</summary>
        public Action<string, bool> Notify { get; set; } = (t, w) => { };
        public Action<string> Navigate { get; set; } = _ => { };
        /// <summary>alpha16.1: ricerca/scelta del server di test, stato unico per «Collaudo cavi/link» e «Collaudo prestazionale».</summary>
        public Platform.IPlatform Os => Platform.PlatformServices.Current;
        /// <summary>alpha14: lavorazione attiva GLOBALE (intestazione e cartella comuni a tutte le sezioni); null = nessuna.</summary>
        public JobInfo? Job { get; private set; }
        public event Action? JobChanged;
        /// <summary>Cartella base delle lavorazioni (accanto all'exe, o quella scelta volontariamente).</summary>
        public string JobsBase => ISinapsiNetworking.Net.CableSessionStore.PeekBase(Data.Cable?.SessionBase);
        public void SetJob(JobInfo? j)
        {
            if (ReferenceEquals(j, Job) || (j != null && Job != null && j.Folder == Job.Folder && j.Name == Job.Name)) { Job = j ?? Job; JobChanged?.Invoke(); return; }
            Job = j; Data.ActiveJob = j?.Folder ?? ""; Save();
            if (j != null) FileLog.Write("Lavorazione attiva: " + j.Short + " · " + j.Folder);
            JobChanged?.Invoke();
        }
        /// <summary>Cartella dove salvare gli export: quella della lavorazione attiva, altrimenti Esportazioni.</summary>
        public string ExportDir => Job != null && System.IO.Directory.Exists(Job.Folder) ? Job.Folder : AppPaths.ExportsPath;

        public NkContext(AppData data, OuiDb oui, Window main)
        {
            Data = data; Oui = oui; MainWindow = main;
            // se Windows blocca i Documenti (Accesso controllato alle cartelle) le lavorazioni vanno nella cartella dati
            // alpha13 (decisione finale): tutto SOLO nella cartella dati accanto all'exe, nessuna cartella di riserva automatica
            ISinapsiNetworking.Net.CableSessionStore.DataRoot ??= AppPaths.Data;
            ISinapsiNetworking.Report.ChartExport.Apply(Data.ExportChartLight);
        }

        public void Save()
        {
            try { JsonStore.Save(AppPaths.DataFile, Data); }
            catch (Exception ex) { _ = Dialogs.Show(MainWindow, "Impostazioni non salvate. " + SafeIo.Describe(ex, AppPaths.DataFile), Brand.Name, warning: true); }
        }

        public T Module<T>() where T : class, INkModule => Modules.OfType<T>().First();

        public static List<INkModule> Discover() =>
            typeof(NkContext).Assembly.GetTypes()
                .Where(t => typeof(INkModule).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface && t.GetConstructor(Type.EmptyTypes) != null && !t.IsDefined(typeof(EmbeddedModuleAttribute), false))
                .Select(t => (INkModule)Activator.CreateInstance(t)!)
                .OrderBy(m => m.Order).ToList();
    }
}
