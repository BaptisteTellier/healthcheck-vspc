# Installing Health Check Lite for VSPC

How to install the plugin **Health Check Lite** and check that it works.

## 1. Requirements

- Veeam Service Provider Console **9.4**, on Windows.
- A **Portal Administrator** account for the installation. The plugin's VSPC API key gets the rights of the account that installs it, and *REST API Proxying* needs a Portal Administrator.
- Local port **33301** free on the VSPC server. It accepts only connections that present VSPC's certificate, and needs no firewall rule.
- A VSPC management agent **9.4** or later on each backup server.
- Veeam Backup & Replication **12.2** or later.
- *REST API Proxying* allowed for the backup servers: *Configuration → Access Management*.

Nothing is installed on the backup servers.

---

## 2. Get the package

With [Plugin Manager](https://github.com/VeeamHub/veeam-custom-plugins), skip this section once the plugin is in its catalog: find **Health Check Lite** in the list and choose **Install**. Then go to [section 4](#4-check-the-installation).

To install by hand, download `BaptisteTellier.Plugin.HealthCheck.<version>.nupkg` from the [latest release](https://github.com/BaptisteTellier/healthcheck-vspc/releases/latest). Compare its checksum with the one GitHub shows for the file:

```powershell
Get-FileHash .\BaptisteTellier.Plugin.HealthCheck.1.0.0.nupkg
```

Every release is signed with the same certificate, `CN=Health Check for VSPC, O=Baptiste Tellier`. Its SHA-256 fingerprint is:

```
DDCA72903C39B99F1DD7C1E2BDA85DF82431087A0C17C2D1D544479DDE1F4AAA
```

To read the signer of a package, with the .NET SDK:

```powershell
dotnet nuget verify --all .\BaptisteTellier.Plugin.HealthCheck.1.0.0.nupkg -v n
```

The first *SHA256 hash* must be that fingerprint. The error `NU3018` is expected: the certificate is self-signed.

---

## 3. Install it in VSPC

1. Sign in to the VSPC portal as a **Portal Administrator**.
2. Open **Configuration**, then **Plugin Library > Catalog**.
3. Click **Upload Custom Plugin** and choose the package.
4. Follow the installation in the notification bell.
5. Open **Health Check Lite**. Its **Getting started** page explains the plugin, and chooses which pages also appear in the *Home* menu of the portal: only the dashboard does at first. Reload the portal to see its menu change.

**To update**, install the package with the higher version over the old one. VSPC refuses a lower version.

---

## 4. Check the installation

| Check | Expected |
|---|---|
| **Servers and schedule** page | It lists the backup servers that VSPC manages. |
| **Check all servers** | Each check ends as completed. A failed one says why. |
| **Dashboard** page | The score and the findings of the checked servers. |
| **Tenant report** page | The full report of the server you choose, and its HTML export. |
| Another role | Cannot use the plugin: a call to its API gets a 403. |

No schedule is set after the installation: choose a daily or weekly one in **Servers and schedule**. A new backup server is analyzed by default.

---

## 5. Troubleshooting

| Symptom | Likely cause | What to do |
|---|---|---|
| The installation fails on the signature | The package was changed after it was signed, or your VSPC refuses self-signed certificates | Download it again and compare its checksum. |
| The plugin stays "Disconnected" | The service did not start, or another program uses port 33301 | Read `logs` in `%ProgramData%\Veeam\Veeam Availability Console\Plugins\Health Check Lite`, then disable and enable the plugin. |
| "VSPC could not reach the backup server through its management agent" | The agent is offline or older than 9.4, or the policy does not allow *REST API Proxying* | Update the agent, or allow the proxying. |
| "VSPC or the backup server refused the request" | The plugin's API key is not a Portal Administrator's | Change the REST API key of the plugin in the catalog, as a Portal Administrator. |
| "The REST API of the backup server did not answer as expected" | Veeam Backup & Replication is older than 12.2 | Upgrade it. |
| A check shows *Not evaluated* | The REST API of that version has no data for it | Nothing: the report lists what is missing. |
