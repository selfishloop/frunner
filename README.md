<div align="center">
  <img src="assets/brand/frunner-logo.svg" alt="Frunner Logo" width="96" height="96" />
  <h1>Frunner</h1>
  <p><strong>Instant file search and app launcher for Windows</strong><br />Native AOT · Rust search engine · NTFS Fast Mode · File contents and Outlook mail search</p>

  <p>
    <a href="https://github.com/selfishloop/frunner/releases/latest"><img src="https://img.shields.io/badge/version-0.5.1-0ea5e9?style=flat-square" alt="Version 0.5.1" /></a>
    <img src="https://img.shields.io/badge/platform-Windows%2010%2F11%20x64-1e293b?style=flat-square&logo=windows11&logoColor=38bdf8" alt="Windows x64" />
    <img src="https://img.shields.io/badge/built%20with-.NET%2010%20%C2%B7%20WinUI%203-512bd4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 10, WinUI 3" />
    <img src="https://img.shields.io/badge/engine-Rust-f97316?style=flat-square&logo=rust&logoColor=white" alt="Rust engine" />
    <img src="https://img.shields.io/badge/search-NTFS%20MFT%20%2B%20content-10b981?style=flat-square" alt="NTFS MFT and content search" />
    <img src="https://img.shields.io/badge/license-all%20rights%20reserved-6366f1?style=flat-square" alt="All rights reserved" />
  </p>

  <p><strong>English</strong> · <a href="#türkçe">Türkçe</a> · <a href="#install">Install</a> · <a href="#features">Features</a> · <a href="#fast-mode-optional">Fast Mode</a> · <a href="https://github.com/selfishloop/frunner/releases">Releases</a></p>
</div>

<br />

<div align="center">
  <img src="docs/screenshots/demo.webp" alt="Typing in Frunner: files, text inside files, system tools, calculator and exchange rates" width="806" />
  <p><sub>Real app, recorded as typed: files by name and by content, Windows tools, calculator, exchange rate.</sub></p>
</div>

<div align="center">
  <img src="docs/screenshots/gallery.png" alt="Files, file contents, mail, system tools, exchange rates and calculator" width="920" />
  <p><sub>Sample data only: the files and mails in these screenshots are made up.</sub></p>
</div>

---

Frunner is a rewrite (2026, .NET 10, WinUI 3, Native AOT) of a launcher I started in 2010 and never finished.
It is small, local-first and built for people who live in files and mail all day. Nothing you type leaves
your computer unless you ask for a web search.

## Features

- **Apps** – Start menu, Store apps, Control Panel applets, admin consoles and Settings pages, found by
  name, keyword or even a typo (`network adaptors`), with the icons Windows itself shows.
- **Files and folders** – every file on every local NTFS drive in well under a millisecond with optional
  [Fast Mode](#fast-mode-optional), or the folders you choose (with live change tracking) without it. Network
  folders work in folder mode.
- **File contents** (opt-in) – search inside `txt`, `md`, `docx`, `xlsx`, `pptx`, `pdf` and more
  (prefix a query with `content `). Index is built and stored locally.
- **Outlook mail** – `mail invoice` searches subject, sender and body start of classic Outlook mail (on when classic Outlook is there; can be turned off).
- **Calculator** – type `120*1.2` or words (`50 çarpı 3`); a VAT (KDV) helper is included.
- **Exchange rates** – Turkish Central Bank (TCMB) rates: `usd`, `100 usd eur`, `29 september usd`.
- **Smart search** – no prefixes needed. A small on-device classifier routes a sentence to rates, calculator,
  mail or apps. Turkish-trained; English app and file search work as usual.
- **Frecency** – what you open often rises. Recent items when the box is empty.
- **Shift+Enter** – run the selected program as administrator.
- **Themes** – glass (translucent), dark, light. UI in Türkçe, English, Deutsch, Français, Español, Italiano, Português or Русский, switchable live.
- **Updates itself** – the installed version fetches new releases in the background and installs them when you
  say so.
- **Light on memory** – idle window trims itself; the optional index service uses ~3 MB private memory.

## Built for speed

Numbers are measured on a development laptop (about 1.2 M files on C:, 1.7 M with D:), not promised minimums.

| | |
| --- | --- |
| **Hotkey to window** | about 25-45 ms (p95). Native AOT, no runtime start-up, window is pre-built and only shown. |
| **Keystroke to results** | about 30 ms (p95) end to end, including app, file and mail providers. |
| **File search, Fast Mode** | 0.1-0.3 ms per query on 1.2 M files. The index is memory-mapped, so the service holds about 3 MB of private memory; the OS pages the rest on demand. |
| **Index size** | about 38 bytes per file entry, full NTFS enumeration in well under a second, ready again about 1 s after a restart (snapshot). |
| **Folder mode** | live: a new, renamed or deleted file shows up in about 0.3 s. Build folders (`node_modules`, `.git`, `.venv`, ...) are skipped: on a real developer tree that cut 503 k files to 125 k. |
| **Content search** | queries in 0.1-6 ms. Default scope (documents only) indexed 13 k files in about a minute into a 73 MB index. |
| **Mail search** | 20-30 ms on 100 k mails. First sync of 63 k mails takes seconds, later syncs are incremental and touch nothing when nothing changed. |
| **Idle memory** | the window trims its working set when hidden (Task Manager shows tens of MB); no leak over 24 simulated hours of service soak. |

<p align="center"><img src="docs/charts/latency.svg" alt="Latency chart" width="760"></p>

How it stays fast:

- **Rust engine, .NET shell.** The file index and the content database are Rust, called through a C interface. The window never blocks on them.
- **Two-stage ranking.** The engine returns candidates, then Frunner re-ranks: executables and shortcuts first, folders after, build leftovers (`.pdb`, `.dll`, ...) last, recently modified copies ahead of old duplicates, and what you open often rises (frecency).
- **Work stays off the keystroke path.** Row icons load lazily, only visible rows are built, only 7 rows render at a time and the list scrolls the rest.
- **Isolated text extraction.** docx, xlsx, pptx and pdf are read by a separate worker process with a timeout and a memory cap, so a broken document cannot take Frunner down. It restarts itself if it crashes.
- **Cheap background work.** Content indexing skips unchanged files (size + modified time), writes in batches, ignores cloud-only and very large files, and runs in the background.
- **Own matching rules.** Turkish-aware, culture-independent case folding (`I/ı`, `İ/i`), typo tolerance (Damerau-Levenshtein) and a tiny on-device intent model (4 MB, loads in about 20 ms) instead of a cloud call.
- **Hang watchdog.** A separate thread watches the UI heartbeat and writes a minidump if the window ever freezes for 6 seconds.

<p align="center"><img src="docs/charts/architecture.svg" alt="Architecture" width="760"></p>

File contents are opt-in and you choose how much to index; documents only is the default:

<p align="center"><img src="docs/charts/content-scope.svg" alt="Content index size by scope" width="760"></p>

## Install

Download from the [Releases](https://github.com/selfishloop/frunner/releases) page:

| File | What it is |
| --- | --- |
| `FrunnerApp-win-Setup.exe` | Installer. Per-user, no admin rights needed. Start menu entry and uninstaller included. |
| `Frunner-<version>-portable-win-x64.zip` | Portable. Unzip anywhere and run `Frunner.exe`. |

Requirements: Windows 10 1809+ or Windows 11, x64. Frunner is self-contained; no .NET install is needed.

Updates: the installed version checks the releases here once a day, downloads a new one (usually only the
difference) and installs it when you say so, from the tray menu or *Settings → About*. The portable zip does not
update itself. Coming from 0.5.0, run the new installer once by hand.

First start: the default hotkey is <kbd>Ctrl</kbd>+<kbd>Space</kbd> (change it in Settings, <kbd>Ctrl</kbd>+<kbd>,</kbd>).
Frunner lives in the tray and can start with Windows.

## Fast Mode (optional)

Without it Frunner searches your selected folders. With it, every local NTFS drive is searchable instantly.
Fast Mode is a small Windows service that reads the NTFS master file table and USN journal. It needs
administrator rights **once**, to install; the Frunner window itself always runs as a normal user.

```powershell
# from the folder that contains Frunner.exe (portable: where you unzipped it;
# installer: %LOCALAPPDATA%\FrunnerApp\current), as Administrator
powershell -ExecutionPolicy Bypass -File .\install-fast-mode.ps1
# to remove it again
powershell -ExecutionPolicy Bypass -File .\uninstall-fast-mode.ps1
```

Then choose the fast service in *Settings → File search*. On a work PC without admin rights just leave it off.

Measured on a laptop with 1.2 M files: full scan 0.25 ms (warm), search 0.1–0.3 ms, service private memory ~3 MB.

## Privacy

- No telemetry. Settings live in `%LOCALAPPDATA%\Frunner`.
- File index, content index and mail index never leave the machine.
- Network use is limited to: TCMB exchange-rate lookups (EVDS), the daily update check on GitHub (can be turned off)
  and the web page you explicitly open (`gpt …`, web search).
- Outlook mail search is read-only (classic Outlook, COM) and can be turned off.

## Build from source

Source is published for reading. The app needs two native Rust components that are built from separate
repositories: the file-index engine and [Siftwake](https://github.com/selfishloop/siftwake) for content search
(`tools/build-siftwake.ps1` packages it). So a plain `dotnet build` cannot reproduce the release by itself.
The release is produced with
`tools/package-release.ps1` (.NET 10 SDK, Visual Studio Build Tools with C++, `vpk`).

## License

Copyright © 2026. All rights reserved. The source is visible but no license is granted to copy,
modify or redistribute it. Using the released binaries for personal and work use is fine.

---

## Türkçe

Frunner, Windows için anında dosya arama ve uygulama başlatıcıdır. <kbd>Ctrl</kbd>+<kbd>Space</kbd> ile açılır,
yazarsınız, <kbd>Enter</kbd> ile çalışır.

- Uygulama, klasör ve dosya adı arama (isteğe bağlı **Hızlı servis** ile tüm NTFS disklerde ~0,1 ms)
- Dosya **içeriğinde** arama (docx, xlsx, pptx, pdf, txt…) ve Outlook **mail** araması (içerik araması isteğe bağlı, mail araması kapatılabilir)
- Hesap makinesi, **TCMB döviz kuru** (`usd`, `100 usd eur`, `29 eylül usd`)
- Önek istemeyen **akıllı arama**, sık kullanılana öncelik, Shift+Enter ile yönetici olarak aç
- Cam / koyu / açık tema, 8 dilde arayüz (Türkçe, İngilizce, Almanca, Fransızca, İspanyolca, İtalyanca, Portekizce, Rusça)

**Kurulum:** [Releases](https://github.com/selfishloop/frunner/releases) sayfasından `FrunnerApp-win-Setup.exe`
(yönetici gerekmez) ya da taşınabilir zip. Hızlı servis için zip içindeki `install-fast-mode.ps1` dosyasını
yönetici olarak çalıştırın; işyeri bilgisayarında (yönetici yoksa) kapalı bırakın, Frunner seçili klasörleri arar.

**Güncelleme:** kurulum paketiyle kurulan sürüm yeni sürümü kendisi indirir, siz onaylayınca kurar (Ayarlar →
Hakkında ya da tepsi menüsü). 0.5.0'dan geçerken yeni Setup'ı bir kez elle çalıştırın. Taşınabilir zip kendini
güncellemez.

Hiçbir veri bilgisayarınızdan çıkmaz: indeksler yereldir, ağa yalnızca TCMB kur sorgusu, günlük güncelleme denetimi
(kapatılabilir) ve sizin açtığınız web sayfaları için çıkılır.
