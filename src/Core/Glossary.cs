// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Generic;
using System.Text;

namespace ISinapsiNetworking.Core
{
    /// <summary>alpha16.10: glossario «I termini spiegati in modo semplice» per chi non è esperto (sezione Informazioni e docs/glossario.md).</summary>
    public static class Glossary
    {
        public const string Title = "Glossario";
        public const string Subtitle = "I termini spiegati in modo semplice";
        public const string Intro = "Qui trovi, spiegati con parole di tutti i giorni, i termini tecnici che incontri in iSINAPSi | networKING e nei suoi rapporti. Così è più facile capire che cosa è stato misurato e che cosa significa il risultato.";

        public static readonly (string term, string text)[] Entries =
        {
            ("Rete LAN", "La rete locale di un edificio o di un ufficio: i computer, le stampanti e gli altri apparecchi collegati fra loro con cavi o Wi-Fi. È come la rete di strade di un quartiere, separata dalle grandi strade di internet."),
            ("Cablaggio strutturato", "L'insieme ordinato dei cavi, delle prese e dei pannelli che collegano le stanze all'armadio di rete. Come l'impianto elettrico di casa, ma per i dati."),
            ("Cavo Cat 5e / 6 / 6A", "Le categorie dei cavi di rete in rame. Cat 5e arriva di solito a 1 Gbit/s, Cat 6 a 1 Gbit/s (fino a 10 Gbit/s su tratte brevi), Cat 6A a 10 Gbit/s. Più alta è la categoria, più il cavo è «largo» e resistente ai disturbi."),
            ("Presa / punto rete", "La presa a muro dove si collega il cavo del computer o del telefono. Ogni presa ha un nome o un numero, per esempio «Ufficio Tributi» o «1.03»."),
            ("Patch panel", "Il pannello nell'armadio di rete dove arrivano tutti i cavi delle prese. Da lì piccoli cavi (cordoni) portano il collegamento allo switch."),
            ("Switch", "L'apparecchio che collega fra loro i dispositivi della rete locale, come una ciabatta con tante prese di rete che smista i dati verso la porta giusta."),
            ("Router", "L'apparecchio che collega la rete locale a internet e decide la strada dei dati. Spesso è quello fornito dall'operatore, a volte con il Wi-Fi integrato."),
            ("Wi-Fi", "La rete senza fili. Comoda, ma la velocità dipende dalla distanza, dai muri e dai disturbi delle reti vicine."),
            ("Banda / velocità (Mbit/s e MB/s)", "Quanti dati passano in un secondo. I Mbit/s (megabit al secondo) sono l'unità delle connessioni; i MB/s (megabyte al secondo) dicono quanto ci mette a copiarsi un file. 1 MB/s = 8 Mbit/s: una linea da 800 Mbit/s copia circa 100 MB al secondo."),
            ("Download", "I dati che arrivano verso di te, per esempio quando scarichi un file o guardi un video. Nei rapporti è indicato con ↓ ed è colorato in verde."),
            ("Upload", "I dati che partono da te verso la rete o internet, per esempio quando invii un allegato o fai una videochiamata. Nei rapporti è indicato con ↑ ed è colorato in viola."),
            ("Latenza / ping", "Il tempo che un piccolo messaggio impiega per andare e tornare, misurato in millisecondi (ms). È come il tempo di risposta a una domanda: più è basso, più la rete è reattiva. Conta molto per chiamate e giochi online."),
            ("Jitter", "Quanto varia la latenza da un momento all'altro. Se il ping è di 10 ms una volta e di 80 ms quella dopo, il jitter è alto: la voce nelle chiamate può diventare a scatti."),
            ("Perdita di pacchetti", "La percentuale di dati che si perdono lungo il percorso e vanno rispediti. Anche una piccola perdita può rallentare molto la connessione."),
            ("TCP", "Il modo più comune di spedire dati in rete: controlla che tutto arrivi e rispedisce ciò che si perde, come una raccomandata con ricevuta di ritorno."),
            ("UDP", "Un modo di spedire dati più veloce ma senza conferme, usato per voce e video. Serve a misurare perdite e jitter, perché i pacchetti persi non vengono rispediti."),
            ("iperf3", "Un programma di misura che spedisce dati fra due computer della stessa rete e calcola la velocità reale del collegamento. iSINAPSi | networKING lo usa per provare i cavi."),
            ("Speed test", "La prova della velocità della connessione internet, in download e upload, verso un server esterno o della rete locale."),
            ("Taratura (calibrazione)", "Una prova fatta con un cordone corto e sicuramente buono fra il PC e il server di test. Misura il massimo che quella catena di apparecchi riesce a dare e diventa il riferimento: i cavi vengono giudicati in percentuale di questo valore."),
            ("Server di test", "L'apparecchio messo all'altro capo del cavo durante la prova (per esempio un Raspberry Pi o un router con iperf3, oppure un PC con networKING). Fa da «traguardo»: il PC gli manda e gli chiede dati per misurare il collegamento."),
            ("Conforme / non conforme", "Il giudizio della prova. CONFORME: il collegamento dà le prestazioni attese. NON CONFORME: le prestazioni sono sotto le soglie e il cavo o la presa vanno controllati. DA VERIFICARE: c'è qualcosa di anomalo da guardare. PROVA NON VALIDA: la prova non è attendibile e va ripetuta."),
            ("IP pubblico", "L'indirizzo con cui la tua connessione si presenta su internet, come l'indirizzo di casa visto dalla strada."),
            ("ISP", "Il fornitore di accesso a internet (Internet Service Provider), per esempio Starlink, TIM, Fastweb o Vodafone."),
            ("DNS", "La «rubrica» di internet: traduce i nomi dei siti (per esempio www.esempio.it) negli indirizzi numerici dei server. Se è lento o non funziona, i siti sembrano non aprirsi."),
            ("Gateway", "La «porta d'uscita» della rete locale, di solito il router: è il primo apparecchio a cui si rivolge un computer per raggiungere altre reti o internet."),
            ("VLAN", "Una rete «virtuale» separata dentro la stessa rete fisica. Per esempio uffici e telecamere possono usare gli stessi switch restando separati, come corsie diverse sulla stessa strada."),
            ("PoE", "Power over Ethernet: l'alimentazione elettrica che passa nello stesso cavo di rete. Serve per telefoni IP, telecamere e access point senza una presa di corrente vicina."),
            ("Lunghezza (m)", "La lunghezza del cavo in metri, letta sul tester esterno e scritta dal tecnico. Oltre 90 m (limite del collegamento fisso secondo TIA/ISO; 100 m contando i cordoni) compare una nota informativa, che non cambia l'esito."),
            ("Wiremap (mappa dei fili)", "Il controllo, fatto con un tester per cavi esterno, che verifica se gli otto fili del cavo sono collegati ai piedini giusti da un capo all'altro. Trova fili interrotti, invertiti o in corto. Si fa prima della prova di prestazione con iSINAPSi | networKING."),
            ("Cavo dritto / cavo cross", "Un cavo dritto ha i fili nello stesso ordine ai due capi ed è quello normale fra presa, PC e switch. Un cavo cross (incrociato) scambia le coppie di trasmissione e ricezione: si usava per collegare direttamente due computer vecchi. Oggi quasi tutti gli apparecchi riconoscono da soli il tipo di cavo."),
            ("MTU", "La dimensione massima di un pacchetto di dati. Di solito è 1500 byte: se è diversa lungo il percorso, alcuni collegamenti possono rallentare o bloccarsi."),
            ("Duplex", "Come viaggiano i dati sul cavo. In full duplex si trasmette e si riceve insieme; in half duplex a turno, e la velocità cala molto."),
        };

        /// <summary>Testo Markdown del glossario (docs/glossario.md).</summary>
        public static string Markdown()
        {
            var sb = new StringBuilder();
            sb.Append("# ").Append(Brand.Name).Append(" — ").Append(Title).Append("\n\n").Append(Subtitle).Append("\n\n").Append(Intro).Append("\n\n");
            foreach (var (t, x) in Entries) sb.Append("- **").Append(t).Append("**: ").Append(x).Append("\n");
            sb.Append("\n").Append(Brand.UiFooter).Append("\n");
            return sb.ToString();
        }
    }
}
