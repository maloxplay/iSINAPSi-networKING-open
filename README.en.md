<p align="center"><img src="docs/img/banner.png" alt="iSINAPSi | networKING 16.21 · The ULTIMATE Swiss army knife for network technicians, system administrators and ICT professionals" width="100%"></p>

<p align="center"><img src="docs/img/badges.png" alt="Windows x64 · Portable · .NET 10 · Avalonia · 16.21"></p>

<p align="center"><a href="README.md">🇮🇹 Italiano</a> · <b>🇬🇧 English</b></p>

# iSINAPSi | networKING 16.21

## The ULTIMATE Swiss army knife for network technicians, system administrators and ICT professionals

<div align="justify">

**Software that increases the speed and quality of every network technician's or engineer's work, in a single app.** Device scanning, network map, line quality, speed test, Wi-Fi, IP conflicts, VLANs, terminal and reports: every tool of the trade, in one window.

</div>

<div align="justify">

> **Origin.** iSINAPSi | networKING is among **the first software created in the small town of Sigillo (Perugia, Italy)**, coming from years of hand-written scripts going back to the beginnings of **EXTREME Computer** in 2000, Manuele Cesarini's first computer shop. With the help and collaboration of **Simone Gubinelli**.

</div>

<p align="center"><b>Open source · GPL-3.0</b></p>

<div align="justify">

> **Field-tested.** Manuele Cesarini tested version 16.21 in the field: it works.

</div>

---

## Why networKING

<div align="justify">

How many hours are lost working out whether the problem is in the local network, at the provider or further away? How often does an IP conflict stay invisible, or a scan stop right on the port that mattered? networKING is built for the field: it opens the right tools at the right moment and shows straight away where to act.

</div>

| Question in the field | The tool |
|---|---|
| What is on the network, and which ports are open? | 🔍 Device scan |
| How are the devices connected? | 🗺️ Network map |
| Is the problem in the local network, at the ISP or on the Internet? | 🚦 Network quality |
| How fast is the line, really? | ⚡ Speed test |
| Which Wi-Fi channel is free? | 📶 Wi-Fi chart |
| Are two devices using the same IP? | ⚠️ IP conflicts and VLANs |
| Which IP cameras are on the network and which streams work? | 📹 CCTV (ONVIF & RTSP) |

---

## The tools in the knife

### 🔍 Device scan

<div align="justify">

- **Lampo** (flash), **Rapida** (quick) and **Approfondita** (deep): from simply detecting devices to a full analysis of ports, services, versions and TLS certificates.
- Scan **presets** and timing presets **Prudente** (cautious), **Normale** (normal) and **Aggressivo** (aggressive), with automatic slowdown on devices that drop connections and a final retry of ports that did not answer.
- Vendor from the MAC address, device type, operating system estimate, open ports, RTT and TTL.
- **«Resta in ascolto»** (keep listening): after the scan the app keeps watching the network and flags new devices as they appear.
- **«Esporta XML (nmap)»**: the scan as nmap-compatible XML, for professional tools in the field.

</div>

<p align="center"><img src="docs/img/02-scansione-approfondita.png" alt="Deep device scan" width="100%"></p>

### 🗺️ Network map

<div align="justify">

Draws the network devices and their links, with icons for routers, switches, firewalls, servers, printers, phones and other devices. Links can be added, edited or removed by hand, and the map can be exported as an image for customer documentation.

</div>

<p align="center"><img src="docs/img/03-mappa-rete.png" alt="Network map" width="100%"></p>

### 🚦 Network quality: three indices, a verdict, a traffic light

<div align="justify">

Measures in the background, segment by segment, how well the network supports calls and video calls. Version 16.21 sums up the test with:

- **three indices from 0 to 100**: local network, ISP and Internet;
- a **verdict** that says where the problem is;
- a **traffic light**: **green** if the test is OK, **orange** if there are some reservations, **red** if the problems are real.

Indices, verdict and traffic light are also included in the PDF and HTML reports and in the history.

</div>

<p align="center"><img src="docs/img/01-qualita-rete.png" alt="Network quality with three indices, verdict and traffic light" width="80%"></p>

### ⚡ Speed test up to the 10 Gbit/s scale

<div align="justify">

Internet speed test, LAN test between two hosts, and results history. The gauge goes up to the **10 Gbit/s scale**, with **ping** and **jitter** charts for every sample. Export to CSV, HTML and PDF.

</div>

<p align="center"><img src="docs/img/04-speed-test-10gbit.png" alt="Speed test on the 10 Gbit/s scale with ping and jitter charts" width="85%"></p>

<div align="justify">

*The 9412 and 9288 Mbit/s values in the screenshot are example data, not a real measurement.*

</div>

### 📶 Wi-Fi: channel usage and site survey

<div align="justify">

List of visible networks with signal, channel, band, security and standard. The **channel chart** shows usage on **2.4 GHz, 5 GHz and 6 GHz** and suggests the least crowded channel. The **survey** («Rilievo») saves scans per room or floor and compares them over time, like a site survey.

</div>

<p align="center"><img src="docs/img/05-grafico-wifi.png" alt="Wi-Fi chart of channel usage on 2.4, 5 and 6 GHz" width="80%"></p>

### ⚠️ IP conflicts and visible VLANs

<div align="justify">

- **IP conflicts**: finds the same IP used by different MAC addresses. Conflicts already seen stay in the list with status **OK** (green dot) or **no response** (red dot), rechecked every 10 seconds.
- **Visible VLANs**: lists the VLANs the PC can see, from network adapters, LLDP/CDP and 802.1Q frames, with name and source.

</div>

<p align="center"><img src="docs/img/06-conflitti-ip.png" alt="IP conflicts with OK or no-response status" width="90%"></p>
<p align="center"><img src="docs/img/07-vlan-visibili.png" alt="VLANs visible from this PC" width="90%"></p>

### 🧮 IP calculator and DHCP pool plan

<div align="justify">

- **IP calculator**: network, broadcast, mask, wildcard, first and last host, binary form, membership check and subnet splitting, with a «Copia» (copy) button for every value.
- **DHCP pool plan**: the subnet map in blocks of 10 addresses, with used, free, gateway and PC, and a suggested pool in the longest free stretch.
- **DHCP check**: which server answers and which gateway and DNS servers it offers.

</div>

<p align="center"><img src="docs/img/08-calcolatore-ip.png" alt="IP calculator" width="75%"></p>
<p align="center"><img src="docs/img/09-piano-dhcp.png" alt="DHCP pool plan in blocks of 10" width="75%"></p>

### 🔌 Network adapters

<div align="justify">

All the PC's adapters, including virtual and VLAN adapters, with large icons like Windows «Network Connections», plus status, speed, type and VLAN. Quick configuration with presets, command preview, apply with UAC confirmation and restore; **«Proprietà IPv4 (stile Windows)»** window.

</div>

<p align="center"><img src="docs/img/10-schede-di-rete.png" alt="Network adapter panel" width="85%"></p>

### 💻 SSH, Telnet and serial terminal

<div align="justify">

Saved sessions organised by customer, tabs for **SSH**, **Telnet** and **serial console**, direct connection from the right-click menu on a discovered device. Session export to **TXT, HTML and PDF**, with text identical to the terminal.

</div>

<p align="center"><img src="docs/img/11-terminale.png" alt="Terminal and sessions" width="100%"></p>

### 🩺 Diagnostics

<div align="justify">

Continuous ping with chart, statistics and jitter, traceroute (MTR), DNS, port and HTTP/TLS checks, DNS and DNSSEC.

</div>

<p align="center"><img src="docs/img/12-diagnostica.png" alt="Diagnostics: continuous ping" width="100%"></p>

### 🧵 Cable/link test

<div align="justify">

Cable and link testing with throughput measurements and a verdict, organised in jobs per customer, with calibration, thresholds, comparison and reports.

</div>

<p align="center"><img src="docs/img/13-collaudo-cavi.png" alt="Cable/link test, Simple and Expert modes" width="100%"></p>

### 🧰 And more…

<div align="justify">

- **Simple and Expert modes**: the app always starts in Simple mode.
- **Portable app, no installation**: networKING lives in a single folder, which can also be copied to a USB stick. **Portable data folder**: at startup the app creates, next to the executable, the `iSINAPSi-networKING-Dati` folder holding configuration, reports, sessions and logs; if that folder is not writable it uses Documents. Updates never overwrite it.
- **Collapsible menu** for more workspace.
- Other tools: **Manutenzione rete** (network maintenance), **Subnet, VLAN e WoL**, **Strumenti di rete** (network tools), **Diagnostica avanzata** (advanced diagnostics).

</div>

---

## Reports and exports

<div align="justify">

Export to **CSV**, **HTML** and **PDF** from the main sections, and to **nmap-compatible XML** from the device scan, to work with other professional tools in the field. Sessions can be saved and reopened.

</div>

<p align="center"><img src="docs/img/14-rapporto-pdf.png" alt="Network quality PDF report with the indices" width="45%"></p>

<div align="justify">

> **Note on the images.** All screenshots use **example data**.

</div>

---

## System requirements

<div align="justify">

- **Windows 11 x64** (including ARM64 emulation) or **Windows 10 x64** 1607 or later.
- The **.NET 10** runtime is included in the executable.
- At startup the program asks for administrator rights (a single UAC prompt). Some features, such as capturing IP conflicts and VLANs, need these rights.
- **Portable app**: no installation, a single folder, data kept next to the executable.

</div>

## Open source and licence

<div align="justify">

**Open source · GPL-3.0.** The networKING code is released under the **GPL-3.0** licence. It is built from years of hand-written scripts since 2000, and contributions are welcome: reports, ideas, fixes and improvements.

</div>

<div align="justify">

The name **“iSINAPSi | networKING”** and the logo are **reserved trademarks of Manuele Cesarini overnext** and are not covered by the GPL-3.0 licence.

The open-source edition does not include the remote-control features, which remain reserved.

Full texts: [LICENSE](LICENSE) (GPL-3.0) · [TRADEMARKS.md](TRADEMARKS.md) (trademarks) · [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) (third-party components).

</div>

### Contributing and CLA

<div align="justify">

**Every pull request requires accepting the [Contributor License Agreement](CLA.md).** Contributors keep the copyright in their code and grant Manuele Cesarini overnext a perpetual, irrevocable licence to use, modify, sublicense and relicense it, including under other licences or commercially. You accept it by adding the line `Signed-off-by: Your Name <email>` to every commit (`git commit -s`) or by writing “I have read and agree to the CLA in CLA.md.” in the pull request. Build instructions and rules: [CONTRIBUTING.md](CONTRIBUTING.md).

</div>

## Download

<div align="justify">

**Portable version for Windows x64 (GPL-3.0):** [download the v0.1.0-alpha16.21-gpl release zip](https://github.com/maloxplay/iSINAPSi-networKING-open/releases/download/v0.1.0-alpha16.21-gpl/iSINAPSi-networKING-0.1.0-alpha16.21-gpl-win-x64-portable.zip) · [release page and SHA-256](https://github.com/maloxplay/iSINAPSi-networKING-open/releases/tag/v0.1.0-alpha16.21-gpl) · [source code](https://github.com/maloxplay/iSINAPSi-networKING-open). To build the portable version yourself: [CONTRIBUTING.md](CONTRIBUTING.md).

</div>

---

<div align="justify">

Development: [CONTRIBUTING.md](CONTRIBUTING.md) · [RIEPILOGO.md](RIEPILOGO.md) (Italian) · [CHANGELOG](CHANGELOG.md)

</div>

<p align="center"><b>iSINAPSi · developed by Manuele Cesarini overnext</b></p>
