# AppShelf

An app store for Windows. Find, install and update apps from one place, on top of [WinGet](https://github.com/microsoft/winget-cli) and eleven other package managers. Built with WinUI 3 (Windows App SDK 2.7) and .NET 10.

![The Discover page](docs/discover.png)

| Page | What it does |
| --- | --- |
| Discover | More than 180 hand-picked apps in eight groups, and what needs updating |
| All apps | The whole WinGet catalogue, about 18,000 apps, by letter or name |
| Search | One search across every source, desktop apps first |
| Details | Description, screenshots, version, licence and release notes |
| Updates | Update one app or all of them. Ignore the ones you want to leave alone. If an app is running, AppShelf offers to close it first |
| Installed | Everything on this PC, with a filter and uninstall |
| Activity | Live progress, cancel and retry |

![App details](docs/details.png)

Keyboard: Ctrl+F searches, F5 checks for updates, Alt+Left goes back.

## Install it

Download the `.msi` from the [latest release](https://github.com/aravind9643/appshelf-windows/releases/latest) and open it. It needs 64-bit Windows 10 (version 2004) or Windows 11, installs for your account only and needs no administrator rights. Some apps you install with it will ask for them.

- **Windows may warn you:** the installer is not code-signed. Choose More info > Run anyway only if you downloaded it from this page.
- **WinGet:** comes with Windows 11 and current Windows 10. If it is missing, install App Installer from the Microsoft Store.
- **Update:** AppShelf tells you when there is a new version, and installs it when you choose Update.
- **Uninstall:** Settings > Apps in Windows. Settings stay in `%LOCALAPPDATA%\AppShelf`; delete that folder to remove them too.

## Where apps come from

| Source | Finds | Notes |
| --- | --- | --- |
| WinGet | Desktop apps | Always on |
| Microsoft Store | Store apps | Off until you turn it on in Settings. Microsoft receives your region |
| Scoop | Portable apps and tools | Searches the buckets you have added |
| Chocolatey | Desktop apps and tools | Windows asks for permission for each install, update and uninstall |
| npm, Bun | Global command-line tools | Both use the npm registry |
| pip, uv | Python packages and tools | Search needs the exact name, because PyPI has no search service |
| Cargo | Rust programs | Built on your PC, so installs can take minutes and need the C++ build tools |
| .NET Tool | Global .NET tools | Needs the .NET SDK |
| PowerShell 7, Windows PowerShell | Modules from the PowerShell Gallery | Installed for your account only |
| vcpkg | C++ libraries | Built on your PC, so installs can take a long time |

Every source can install, update and uninstall. AppShelf uses the ones it finds on your PC; Settings shows the rest with a link to get them, and lets you turn any of them off.

AppShelf hosts nothing itself. Each package manager downloads from the publisher and does its own checks.

## Privacy

No telemetry. AppShelf goes online to:

- search and read package details, through the sources you have turned on
- check this GitHub project for a new version once a day. You can turn this off
- load icons and screenshots, using the list the [UniGetUI](https://github.com/Devolutions/UniGetUI) project maintains (MIT licence). The pictures come from the sites that host them, which can see your IP address. You can turn this off

## Build it

Needs the .NET 10 SDK. Visual Studio is optional. This runs the tests, then builds the app and the installer:

```powershell
.\build.ps1
```

`dotnet test tests/AppShelf.Tests --filter Category=Live` runs the tests that use the real WinGet. They change nothing on your PC unless you set `APPSHELF_ALLOW_INSTALL=1`, which installs and removes `jq`. GitHub Actions also installs, updates and removes a small package with every other manager.

For a new release, raise `Version` in `Directory.Build.props`, add `docs/releases/v<version>.md`, and push a tag with the same name. GitHub Actions tests it, installs and opens the `.msi`, and publishes it.

## How it is put together

- `src/AppShelf.Core`: package managers, the install queue, icons, settings and self-update. No UI.
  - `IPackageProvider` is the contract for a package manager. To add one, implement it and list it in `Services` in `App.xaml.cs`.
  - `WinGetProvider` uses WinGet's COM API, not its console output, so it works in every language and reports real progress.
- `src/AppShelf.App`: WinUI pages and view models (MVVM Toolkit). `LibraryViewModel` holds one shared item per app, so progress shows on every page at once.
- `installer`: the per-user Windows Installer package, built with WiX 5.
- `tests/AppShelf.Tests`: engine tests.

## Known limits

- Installs run one at a time, because Windows Installer does not allow two at once.
- Apps that WinGet cannot match to its catalogue show as "Other". They can be uninstalled, but not updated.
- App list backup is not supported.
- A Chocolatey task cannot be cancelled once it has permission, because it runs as administrator.
- An AppShelf update is installed only if its size and SHA-256 match what GitHub published. This guards against damaged downloads, not against someone taking over the GitHub account.

## Licence

[MIT](LICENSE)
