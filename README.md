# Health Check Lite for VSPC

A plugin for **Veeam Service Provider Console (VSPC) 9.4** with the essential health checks of the Veeam Backup & Replication servers you manage: a score, findings with recommendations, and a full report for each server.

**What Lite means.** More than 30 checks of the things that go wrong most: configuration backup, license, servers and proxies, repositories, immutability, encryption, jobs and malware events. Next to them it shows the results of the *Security & Compliance Analyzer* that is part of VBR. It does not try to be a full audit.

It follows the idea of [VeeamHub/veeam-healthcheck](https://github.com/VeeamHub/veeam-healthcheck), without anything to install or run on the backup servers.

> This is a community project, not a Veeam product. Veeam does not support it. Try it in a lab first.

## Pages

| Page | What it does |
|---|---|
| **Getting started** | Explains the plugin, and chooses which pages also appear in the *Home* menu of VSPC. Only the dashboard does at first. |
| **Servers and schedule** | Which backup servers are analyzed, when, the thresholds, the alarms and the e-mail summary. |
| **Dashboard** | All analyzed servers: health, the checks they fail most, sessions, capacity, licenses, compliance. |
| **Tenant report** | A tenant, its backup server, and the full report. Exports to HTML, also anonymized, or sends the findings by e-mail. |

## Screenshots

They are from version 1.0, when the plugin was named Health Check.

**Dashboard**, from the *Home* menu of VSPC: the figures of all analyzed servers and the checks they fail most.

![Dashboard in the VSPC portal](docs/images/dashboard.webp)

The same page in the plugin's own window, with its four pages in the menu.

![Dashboard in the window of the plugin](docs/images/plugin-dashboard.webp)

**Tenant report**: the score, the findings and what to do about them, with the exports and the e-mail.

![Tenant report](docs/images/tenant-report.webp)

**Servers and schedule**: the schedule, the content of the reports, the thresholds and the alarms.

![Servers and schedule](docs/images/servers-and-schedule.png)

**Alarm**: a backup server with critical findings raises an alarm in VSPC.

![Alarm in VSPC](docs/images/alarm.webp)

## How it reads a backup server

VSPC forwards the requests to the VBR REST API through its management agent (*REST API Proxying*). The plugin only sends `GET`, holds no VBR credential, and opens no port on the backup server.

## Requirements

- VSPC 9.4, and a **Portal Administrator** who installs the plugin. Only Portal Administrators can use it.
- A VSPC management agent 9.4 or later on each backup server.
- Veeam Backup & Replication 12.2 or later (REST API 1.2 to 1.3-rev3). An older revision gives less data: the report lists what is missing.
- The policy of the organization allows REST API proxying.

## What a report does not cover

The VBR REST API has no data for tape, SureBackup labs, Cloud Connect, CPU and memory of the servers, and registry values. The immutability of deduplication appliances is not visible either. A check without data is shown as *Not evaluated*, never as passed.

## The score

100 points, less 20 for a critical finding, 7 for a warning and 1 for information. One category costs at most 35 points. The score helps to compare; the findings say what to do.

## Install

### With Plugin Manager

[Plugin Manager](https://github.com/VeeamHub/veeam-custom-plugins), by VeeamHub, installs and updates VSPC plugins from a catalog. Once Health Check Lite is in the catalog, find it in the list and choose **Install**.

### By hand

1. Download `BaptisteTellier.Plugin.HealthCheck.<version>.nupkg` from the **[latest release](https://github.com/BaptisteTellier/healthcheck-vspc/releases/latest)**.
2. In VSPC, open **Configuration > Plugin Library > Catalog > Upload Custom Plugin** and choose the file.

The requirements in detail, the checks and the troubleshooting are in **[docs/INSTALL.md](docs/INSTALL.md)**.

## License

- The code of this project is under the [MIT License](LICENSE), with the exceptions in [NOTICE.md](NOTICE.md).
- The Veeam UI Kit, which the released package includes, is **not** covered by the MIT License. It is Veeam's proprietary UI Kit, licensed under [LICENSE-VEEAM-SDK.txt](LICENSE-VEEAM-SDK.txt).
- Veeam's plugin SDK is not covered by the MIT License either, and this repository does not publish it. The parts of it that the released package needs to run stay the property of Veeam.

Veeam and Veeam Service Provider Console are trademarks of Veeam Software.
