# PostBridge — Windows Thermal Printer App & ESC/POS Print Bridge

Design and print receipts, to-do lists, notes, and small tickets from a Windows PC. PostBridge combines a visual ticket designer, a live preview, and a local HTTP print API for thermal receipt printers.

![PostBridge ticket designer on Windows with a POS-58 printer selected, English editing tools, live receipt preview, and Print ticket button](images/postbridge-v2-thermal-printer-designer.png)

**Start here:** [Installation](#installation) · [How to use PostBridge](How%20To%20Use.md) · [Troubleshooting](#troubleshooting) · [Original project](https://github.com/jeffercbs/PostBridge)

## What can I print?

- Shopping lists, task lists, reminders, and workshop notes.
- Funny messages and miniature receipts.
- Tickets with text, logos, QR codes, barcodes, separators, and columns.
- Reusable templates with variables for dates, times, and other values.

Use the visual designer for everyday printing, or send jobs from your own software through the local print bridge.

## What this fork adds

- A **Printer** selector and **Print ticket** button above the live preview.
- **POS-58** selected by default when that Windows printer is available; otherwise the first available printer is selected.
- Visible print status and protection against repeated clicks while a job is being sent.
- English element labels, variable descriptions, and printer messages.
- A standalone Windows desktop build targeting **.NET 11**, with Windows App SDK 2.7.2 and storage suitable for an unpackaged app.

The standalone x64 build has been used successfully with a USB **58 mm POS-58 / HOP-E58** printer through its installed Windows driver. Other printers and connection types have not been verified in this fork.

## Installation

### Download and install on Windows

**[Download PostBridge v2.0.0 for Windows x64 (ZIP, approximately 120 MB)](https://github.com/GcodeGearHead/PostBridge/releases/download/v2.0.0/PostBridge-v2.0.0-windows-x64.zip)**

[Release notes and SHA256 checksum](https://github.com/GcodeGearHead/PostBridge/releases/tag/v2.0.0) · [All releases](https://github.com/GcodeGearHead/PostBridge/releases)

1. Install your thermal printer's normal **Windows driver**, connect the printer, and load paper. Check that it prints from another Windows application.
2. Install the **Microsoft .NET 11 runtime for Windows x64** from [Microsoft's .NET 11 download page](https://dotnet.microsoft.com/download/dotnet/11.0). Choose the runtime installer; the SDK is only needed to build from source.
3. Download the ZIP linked above. Right-click it in File Explorer and choose **Extract All**. Do not run the installer from inside the ZIP.
4. Open the extracted folder and double-click **Install.cmd**. Close any running PostBridge instance, including its tray icon, first.
5. The installer copies the app to `%LOCALAPPDATA%\Programs\PostBridge` and creates **Desktop** and **Start menu** shortcuts. Administrator rights are not required.
6. Launch PostBridge, open **Ticket designer**, choose **58 mm** for POS-58 paper, confirm the printer, and click **Print ticket**.

The Windows App SDK is bundled. The .NET 11 x64 runtime is required separately. This community release is **unsigned**, so Windows security or your organisation's application policies may warn about or block it. Follow the applicable policy; signing is planned for a future release.

For **portable use**, run `PostBridge\PostBridge.exe` from the extracted folder. Keep the entire `PostBridge` folder intact: copying only the executable will break the app.

To uninstall, close the app and remove `%LOCALAPPDATA%\Programs\PostBridge` and its shortcuts. Templates and settings are stored separately and are preserved by these steps.

### Build from source on Windows

Requirements:

- A Windows x64 PC. This fork was exercised on Windows 11.
- [.NET 11 SDK](https://dotnet.microsoft.com/download/dotnet/11.0).
- Visual Studio or Visual Studio Build Tools with Windows/WinUI build components and a Windows SDK. The working local setup uses Visual Studio Build Tools 2022.
- Internet access for the first NuGet package restore.

Open PowerShell at the repository root and run:

```powershell
dotnet build ".\PostBridge\PostBridge\PostBridge.csproj" -c Debug -p:Platform=x64 -p:WindowsAppSDKSelfContained=true -p:OutputPath=bin\Desktop\
```

Launch:

```powershell
& ".\PostBridge\PostBridge\bin\Desktop\PostBridge.exe"
```

Build the main `.csproj` for this standalone version. The legacy package project is not the installation route documented here. The .NET SDK alone may not supply all WinUI build tooling; install the Windows build components if the build reports missing XAML or packaging tasks.

The resulting `bin\Desktop` folder is the app folder. Build tools and `obj` directories are not required to run an already built app. Keep the application folder and .NET runtime.

## Print your first 58 mm ticket

1. Open **Ticket designer** and click **New**.
2. Set **Paper size** to **58 mm**.
3. Click **Add Text** and enter a short message or list.
4. Add a logo or QR code if you want one, then check **Live Preview**.
5. Confirm **POS-58** in the **Printer** selector.
6. Click **Print ticket** once.

A successful submission displays **Ticket sent to POS-58.** This confirms that the software accepted the job; check the actual paper output too.

For editing blocks, managing templates, and solving common problems, see [How To Use](How%20To%20Use.md).

## Local HTTP print API

Keep PostBridge running with its connector enabled. The local endpoint in the verified setup is `http://localhost:8080`; use the address displayed in your app if it differs.

List printers:

```powershell
Invoke-RestMethod "http://localhost:8080/printers"
```

Print the active saved ticket:

```powershell
$job = @{
    printerName = "POS-58"
    paperWidthMm = 58
    variables = @{}
} | ConvertTo-Json

Invoke-RestMethod "http://localhost:8080/print" `
    -Method Post -ContentType "application/json" -Body $job
```

The `printerName` must match the installed Windows printer name. This request prints a real ticket. The **Connector** page documents additional endpoints and integration options.

## Troubleshooting

| Problem | What to check |
| --- | --- |
| Printer missing | Turn it on, connect USB, install its Windows driver, and use **Printers → Refresh**. |
| Ticket is clipped or too wide | Select **58 mm** for POS-58 paper and check the printer's Windows paper settings. |
| App reports success but no paper appears | Check power, paper orientation, printer error lights, and the Windows print queue. |
| App will not start | Keep the complete app folder together and install the matching .NET 11 x64 runtime. |
| Normal Windows printing stopped after selecting WebUSB | Restore the native driver in **Printers**. Ordinary USB printing through Windows does not require WebUSB. |
| No new Print ticket button | Run this fork's current standalone build rather than an older upstream package. |

## Project and attribution

PostBridge was originally created by [jeffercbs](https://github.com/jeffercbs). This fork builds on [the original PostBridge repository](https://github.com/jeffercbs/PostBridge), with changes for straightforward desktop printing and English operation.

The source is organised into the WinUI desktop app, application use cases, domain entities, and infrastructure for printers, rendering, storage, and the HTTP bridge.

No new licence is assigned by this update. No standalone licence file was found in this checkout; check the upstream project's terms before redistributing source or binaries.