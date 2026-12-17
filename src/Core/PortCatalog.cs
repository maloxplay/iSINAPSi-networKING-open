// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Generic;

namespace ISinapsiNetworking.Core
{
    /// <summary>Porte TCP note (registro IANA e documentazione dei produttori) per i profili di scansione.</summary>
    public static class PortCatalog
    {
        public static readonly Dictionary<int, string> Names = new Dictionary<int, string>
        {
            {20,"ftp-data"},{21,"FTP"},{22,"SSH"},{23,"Telnet"},{25,"SMTP"},{53,"DNS"},{80,"HTTP"},{81,"HTTP alt"},{88,"Kerberos"},
            {110,"POP3"},{111,"rpcbind"},{135,"MS RPC"},{139,"NetBIOS-SSN"},{143,"IMAP"},{179,"BGP"},{389,"LDAP"},{443,"HTTPS"},
            {445,"SMB"},{465,"SMTPS"},{514,"rsh/syslog-tcp"},{515,"LPD"},{554,"RTSP"},{587,"SMTP submission"},{636,"LDAPS"},
            {830,"NETCONF/SSH"},{873,"rsync"},{902,"VMware"},{993,"IMAPS"},{995,"POP3S"},{1433,"MS SQL"},{1723,"PPTP"},
            {1883,"MQTT"},{2000,"Cisco SCCP"},{2049,"NFS"},{2222,"SSH alt"},{3306,"MySQL"},{3389,"RDP"},{4433,"HTTPS alt"},
            {5000,"UPnP/Synology"},{5001,"Synology HTTPS"},{5060,"SIP"},{5061,"SIP TLS"},{5222,"XMPP"},{5432,"PostgreSQL"},
            {5900,"VNC"},{5985,"WinRM HTTP"},{5986,"WinRM HTTPS"},{6379,"Redis"},{7547,"TR-069 CWMP"},{8000,"HTTP alt"},
            {8008,"HTTP alt"},{8080,"HTTP proxy/alt"},{8081,"HTTP alt"},{8088,"HTTP alt"},{8291,"Gestione router"},
            {8443,"HTTPS alt"},{8728,"API router"},{8729,"API router TLS"},{8880,"HTTP alt"},{8883,"MQTT TLS"},
            {9000,"HTTP alt"},{9100,"Stampa di rete (RAW)"},{9443,"HTTPS alt"},{10000,"Webmin/NDMP"},{10443,"FortiGate SSL VPN"},
            {32400,"Plex"},{49152,"UPnP"},
        };

        public const string Quick = "21,22,23,25,53,80,81,135,139,443,445,554,830,1723,2000,3389,5060,5061,5900,5985,7547,8000,8080,8081,8291,8443,8728,8729,9100,10443";
        public const string Extended = "1-1024,1433,1723,1883,2000,2049,2222,3306,3389,4433,5000,5001,5060,5061,5222,5432,5900,5985,5986,6379,7547,8000,8008,8080,8081,8088,8291,8443,8728,8729,8880,8883,9000,9100,9443,10000,10443,32400,49152";

        public static string Name(int port) => Names.TryGetValue(port, out var n) ? n : "";
    }
}
