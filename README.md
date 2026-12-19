<div align="center">

<img src="Assets/Images/icon.png" width="96" alt="Aquila logo" />

# Aquila

**A free, open-source Windows hardware monitor.**

Real-time CPU, GPU, RAM, network and storage metrics in widgets you design — on the app's Home, in windows of
their own and on your desktop.

[![Download](https://img.shields.io/github/v/release/JoaoCrv/Aquila?label=Download&style=for-the-badge)](https://github.com/JoaoCrv/Aquila/releases/latest)
[![License](https://img.shields.io/badge/license-MPL--2.0-blue?style=for-the-badge)](LICENSE)

[![CodeQL](https://img.shields.io/github/actions/workflow/status/JoaoCrv/Aquila/codeql.yml?label=CodeQL)](https://github.com/JoaoCrv/Aquila/actions/workflows/codeql.yml)
[![OpenSSF Scorecard](https://img.shields.io/ossf-scorecard/github.com/JoaoCrv/Aquila?label=OpenSSF%20Scorecard)](https://scorecard.dev/viewer/?uri=github.com/JoaoCrv/Aquila)
[![VirusTotal](https://img.shields.io/badge/VirusTotal-scanned%20every%20release-394EFF?logo=virustotal&logoColor=white)](https://github.com/JoaoCrv/Aquila/releases/latest#verifying-this-download)
[![FOSSA licence scan](https://app.fossa.com/api/projects/custom%2B64600%2Fgithub.com%2FJoaoCrv%2FAquila.svg?type=shield)](https://app.fossa.com/projects/custom%2B64600%2Fgithub.com%2FJoaoCrv%2FAquila?ref=badge_shield)

[![Sponsor](https://img.shields.io/badge/%E2%9D%A4%20Sponsor-GitHub-ea4aaa?style=for-the-badge)](https://github.com/sponsors/JoaoCrv)
[![PayPal](https://img.shields.io/badge/PayPal-Donate-0070ba?style=for-the-badge)](https://paypal.me/joaocrv)
[![Contact](https://img.shields.io/badge/Contact-Form-5e60ce?style=for-the-badge)](https://tally.so/r/gDzXEP)

</div>

<br />

<p align="center">
  <img src="Assets/Screenshots/home-aquila.png" width="720" alt="Aquila's Home in the Aquila theme: the processor, the graphics card, memory, drives, network, power, temperatures and fans, each drawn by widgets" />
</p>

## Download

Grab the latest release from the [**Releases page**](https://github.com/JoaoCrv/Aquila/releases/latest):

- **`Aquila-win-Setup.exe`** — installer with automatic updates (recommended)
- **`Aquila-win-Portable.zip`** — portable build, no installation required

Or install it with [winget](https://learn.microsoft.com/windows/package-manager/winget/), which also brings the
.NET Desktop Runtime and the PawnIO driver Aquila reads the motherboard through:

```powershell
winget install JoaoCrv.Aquila
```

Once installed, Aquila checks for updates silently on startup and notifies you before downloading anything —
click the notification and it opens straight on **Install update**.

Releases are not code-signed, so Windows SmartScreen may warn the first time the installer runs — choose
**More info**, then **Run anyway**. Instead, every release is built by GitHub Actions from a public commit
and carries a signed build attestation, and its notes link a VirusTotal scan. How to check a download is
in [SECURITY.md](SECURITY.md#verifying-a-download).

## Features

- **Desktop widgets** — put any reading on your desktop: charts of up to four readings, dials, bars (up to sixteen,
  lying down or standing up — an equaliser of your CPU cores), numbers, the busiest applications, text, a clock with
  rings, and backdrops to group them on. They sit above the wallpaper and behind your windows, and clicks pass
  straight through them.
- **Charts and bars drawn by Aquila itself** — write a chart's numbers in its title, at its line ends or in a
  legend, with names of your own; mark the limits, the peak and the scale. Bars can take the colour of every limit
  they pass, like a VU meter, hold their peak, glow as LED blocks or fade in as a gradient. Turn a dial's arc, a
  chart or a row of bars to any angle — set arcs around a clock — while their titles and legends stay upright.
- **Create and edit them in place** — start a widget from the reading you want to see, or pin any sensor
  straight from the Explorer. Edit mode keeps the widgets on your real desktop: click one to select it, drag it,
  pull a corner to resize it, and a panel beside it sets its content, its preset and the rest of how it is drawn
  and where — even which widget sits in front. A bar at the top adds widgets, finds them, previews the desktop in
  any state, and saves or discards: nothing is saved until you press Save, and Discard puts everything back.
- **Make it yours** — themes dress the app, presets dress the data: colour ramps, typefaces, dials, lines and bars
  (whole, in LED blocks or as a gradient), chosen per widget. Edit the built-in presets, make your own, and share
  them as files.
- **Tray flyout and menu** — click the tray icon for the machine at a glance: CPU, GPU, RAM and package
  temperature, the latest notice, and shortcuts to open Aquila, edit widgets or exit. Right-click for a menu
  in the app's own theme. Minimize to tray, start with Windows, start minimized.
- **Notices** — a bell in the title bar says what is true now (no administrator rights, a widget that cannot
  draw, an update that could not be installed) and keeps what happened while you were away.
- **Limits you set** — one place decides when a reading turns high or critical. Drives and memory that report
  their own limits are judged by them.
- **Pages and windows** — every screen, and every window you open, holds pages of widgets that turn by hand or on a
  timer. A window can drop its frame for a second monitor or a TV, and comes back where you left it. A page can
  start as a summary of your machine, made of widgets you can edit — the Home page's, which **Customize** copies
  into a window of its own.
- **Share pages** — export a page, or a single card from it, as one file that carries its presets and pictures.
  Imported on another PC, it shrinks to fit the screen and each widget finds the same reading on that machine's
  parts. Importing adds and never replaces: a pack is data only, and nothing in it can run.
- **Full sensor coverage** — CPU, GPU (multi-GPU), RAM, network, storage, fans, power and motherboard
  temperatures, plus a sensor explorer for raw access to everything. Turn off any kind of hardware you would
  rather Aquila left alone, and hard drives that have gone to sleep are left asleep.

## Screenshots

### Desktop widgets

Edit mode: the widgets stay on the real desktop, the one selected wears its handles, and the editor stands beside
them; nothing is saved until you press Save. The bar at the top turns between the screen's pages, adds widgets and
lists them — here with the GPU folder open: a backdrop and the five widgets drawn on it, a card of your own.

<img src="Assets/Screenshots/desktop-widgets-editor.png" alt="Desktop widgets in edit mode: a selected chart with a legend and handles, the busiest applications, bars of every CPU core, dials, numbers, a ringed clock and a GPU card made of a backdrop and five widgets; the edit bar at the top with three pages and the Widgets menu open on the GPU folder, and the editor panel docked on the left" />

### Themes

More than one look for the app itself: **Aquila**, its own dark theme, and **Fluent**, which takes your Windows
accent colour and comes in light and dark — or follows Windows as it switches between them. Each offers the preset
made for it: Ember for the dark ones, Paper for Fluent light.

<img src="Assets/Screenshots/themes.png" alt="Three windows overlapping: the Home in Fluent light with the Paper preset, in Fluent dark and in the Aquila theme" />

### Presets

A preset decides how readings are drawn — the colours a value moves through as it climbs, the typefaces, the
dials, lines and bars. Five come built in: **Ember**, **Classic**, **Signal** and **Sky**, and **Paper** for light
themes. Every one is editable, and the widgets wearing it change as you edit; a built-in is never overwritten, your
changes are kept as a copy of your own. Start a new preset from any other, and export or import them as files. The
Home wears one, and every widget can wear its own.

<img src="Assets/Screenshots/presets.png" alt="Four windows side by side: the same Home in the Ember, Classic, Signal and Sky presets" />

### Sensors and storage

<table>
  <tr>
    <td width="50%" valign="top">
      <strong>Explore your computer's sensors</strong> — every reading the hardware reports, grouped by component,
      live and searchable. Any of them can go straight to the desktop as a widget.
    </td>
    <td width="50%" valign="top">
      <strong>Analyze your storage</strong> — each drive's capacity, temperature, life left, data read and written
      and hours powered on, with its read and write rates live.
    </td>
  </tr>
  <tr>
    <td width="50%"><img src="Assets/Screenshots/explorer.png" alt="The Explorer: sensors grouped by component, with a motherboard's temperatures and fans expanded" /></td>
    <td width="50%"><img src="Assets/Screenshots/storage.png" alt="The Storage page: two drives with capacity, temperature, life, data read and written and power-on hours" /></td>
  </tr>
</table>

## Demos

**Create and edit widgets**

https://github.com/user-attachments/assets/f35192e8-bc7f-4774-9684-4f4d2947b4e5

## Project principles & privacy

- free to use, open source under `MPL-2.0`
- no ads
- no telemetry, analytics, accounts, or personal data collection
- the only network communication is the optional update check and download through `Velopack`, and — only if
  you agree — downloading PawnIO from its official release

## Support

Aquila is not sold as a commercial product by the maintainer. Optional donations may help support future development, but there are no paid features and no advertising in the app.

## Open-source dependencies

Aquila is built with and made possible by several open-source projects:

| Project                                                                              | Purpose                                       | License    |
| ------------------------------------------------------------------------------------ | --------------------------------------------- | ---------- |
| [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) | hardware sensors and monitoring data          | MPL-2.0    |
| [WPF-UI](https://github.com/lepoco/wpfui)                                            | Fluent-style WPF controls and navigation      | MIT        |
| [WPF-UI.DependencyInjection](https://github.com/lepoco/wpfui)                        | DI integration for WPF-UI                     | MIT        |
| [Velopack](https://github.com/velopack/velopack)                                     | packaging and in-app updates                  | MIT        |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)                  | MVVM helpers, source generators, commands     | MIT        |
| [Microsoft.Extensions.Hosting](https://github.com/dotnet/runtime)                    | dependency injection and app hosting          | MIT        |
| [Serilog.Extensions.Hosting](https://github.com/serilog/serilog-extensions-hosting)  | logging, wired into the app host              | Apache-2.0 |
| [Serilog.Sinks.File](https://github.com/serilog/serilog-sinks-file)                  | the log files in Documents\Aquila\logs        | Apache-2.0 |
| [TaskScheduler](https://github.com/dahall/TaskScheduler)                             | the task that starts Aquila elevated at logon | MIT        |
| [PawnIO](https://github.com/namazso/PawnIO)                                          | driver for motherboard and memory sensors     | GPL-2.0    |

Those are the packages Aquila asks for directly — except PawnIO, which it does not ship. PawnIO is a signed
kernel driver that LibreHardwareMonitor reads fans, the motherboard and the memory through. Aquila installs it
only if you agree: on first run, downloaded from its official release, after checking its signature.
Uninstalling Aquila leaves it in place, since other hardware tools use it too.

Every package Aquila ships — they bring others with them — is listed with its licence and copyright in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt), which is also installed with the app
(**About → Third-party licences**).

## Maintainer

- [@JoaoCrv](https://github.com/JoaoCrv)

## Development

Aquila is built and maintained by [@JoaoCrv](https://github.com/JoaoCrv), with parts of the development assisted by AI tooling.

## License

This project is licensed under the terms of the **Mozilla Public License 2.0 (MPL-2.0)**.

You can find the full text in the `LICENSE` file at the root of this repository, or read it online at https://www.mozilla.org/MPL/2.0/.
