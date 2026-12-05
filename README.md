<p align="center">
  <img src="ASSETS/Icon.png" alt="Proxwhy" width="128" height="128">
</p>

<h1 align="center">Proxwhy</h1>

<p align="center">
  Paste a URL and see, for each common program on this PC, whether the request would go through a proxy or go direct.
</p>

<p align="center">
  <a href="#download">Download</a>
  ·
  <a href="#how-to-use">How to use</a>
  ·
  <a href="#build">Build</a>
  ·
  <a href="#license">License</a>
    ·
  <a href="#disclaimer">Disclaimer</a>
</p>

---

## What it is

Proxwhy is a small Windows app for the case where a site works in the browser and fails in the terminal. Paste a URL. It shows, per program, whether that request would use a proxy, which proxy, and which setting caused it.

It reads WinINET (Windows Settings), the WinHTTP machine proxy, and `HTTP_PROXY` / `HTTPS_PROXY` / `ALL_PROXY` / `NO_PROXY` (and the lowercase names) at process, user, and machine scope. Empty values are shown as **not set**.

The app is **read-only**. It does not change a setting and does not need administrator rights. Suggested fixes are commands you copy and run yourself. Commands that need an elevated terminal are marked **Needs admin**.

Credentials inside proxy URLs are masked in the window. Reports mask them too, unless you clear **Mask credentials in reports**.

Nothing is sent anywhere except when you click **Test connection** or **View PAC file**. There is no telemetry, account, or server.

Logs go to `%LOCALAPPDATA%\ProxyWhy\logs`. Secrets are masked before they are written.

## Download

| Asset | What it is |
| --- | --- |
| `Proxwhy-v1.0.0-win-x64.exe` | Self-contained portable app for 64-bit Windows. No .NET install needed. |

Copy the exe and run it. There is no installer.

## How to use

1. Start Proxwhy. The **This PC** tab shows WinINET, WinHTTP, and environment variables as they are now.
2. Paste a URL (a missing scheme is treated as `https`) and click **Check**.
3. Open **Verdicts**. Each row is a program: verdict (`Proxy`, `Direct`, `Bypassed`, or `Unknown`), proxy used, and the setting that decided it.
4. Click a row for the explanation, an optional **Test connection**, and copyable fix commands.
5. Open **Conflicts** for mismatches between programs, and for whether the proxy endpoints were reachable.

Optional: **Choose project folder** so git and npm can use that folder's local config. **View PAC file** downloads the WinINET PAC URL, if one is set, and shows it read-only. **Copy report** / **Save report** write a text report of the last check.

### How each program decides

| Program | What it uses | What it ignores |
| --- | --- | --- |
| Chrome / Edge | WinINET: manual proxy, bypass list, PAC, and WPAD | `HTTP_PROXY` and the other environment variables, unless a shortcut passes `--proxy-server` or a related flag |
| Firefox | `network.proxy.type` in the default profile's `prefs.js` (and `user.js`). Type 5, or a missing type, follows WinINET | Environment variables |
| curl.exe | `http_proxy` / `https_proxy` / `all_proxy` / `NO_PROXY`, then a `proxy` line in `_curlrc` or `.curlrc` under `%APPDATA%` or the user profile. For https, `http_proxy` is not used | WinINET |
| git | `http.proxy` and `http.<url>.proxy` from git config (system, global, and local if you pick a folder). An empty value means direct. Otherwise the same environment variables as curl | WinINET. `https.proxy` is reported but git does not read it |
| npm | `npm_config_proxy` / `npm_config_https_proxy`, then `proxy` / `https-proxy` / `noproxy` in the project, user, and global `.npmrc`. Otherwise the environment | WinINET |
| pip | `PIP_PROXY`, then `proxy` in a project `pip.ini`, `%APPDATA%\pip\pip.ini`, and `%ProgramData%\pip\pip.ini`. Otherwise the environment | WinINET |
| .NET HttpClient | The real `HttpClient.DefaultProxy`: environment variables first, then WinINET (including PAC) | A set `HTTP_PROXY` does not apply to https URLs |
| PowerShell 7 | Same rules as .NET HttpClient | The Windows PowerShell 5.1 rules |
| Windows PowerShell 5.1 | WinINET | `HTTP_PROXY`, `HTTPS_PROXY`, and `ALL_PROXY` |
| WinHTTP services (Windows Update and many background services) | The WinHTTP machine proxy only | The user WinINET proxy, until someone imports it |

Bypass lists keep each program's own rules. WinINET uses globs, ports, schemes, and `<local>`. curl uses domain suffixes, a whole-list `*`, and CIDR for IP hosts, and does not treat `*.example.com` as a glob. .NET matches an exact host, or a leading-dot suffix, and splits `NO_PROXY` on commas only.

### Limits

- Programs with their own hidden settings are not covered. That includes Java system properties, Docker, Python code that sets a proxy itself, Electron apps that are not using the system proxy, and VS Code's `http.proxy` setting.
- A running Chrome or curl process can be given `--proxy-server` or `--proxy` on its command line. Proxwhy does not inspect other processes' command lines. The Chrome row says so.
- `git remote.<name>.proxy` applies only to that remote. This check does not pick a remote.
- Firefox enterprise policies and container settings are not read. The default profile's `prefs.js` and `user.js` are.
- `git config` includes are followed only when `git` is on PATH. Otherwise the user `.gitconfig` (and the system file under Program Files, if it can be read) is parsed directly.
- The live test sends one HTTP `HEAD` through an HTTP proxy or direct. It does not speak SOCKS.
- PAC results come from WinHTTP (`WinHttpGetProxyForUrl`). A browser can still disagree if its own flags or policies differ.
- On Windows, `HTTP_PROXY` and `http_proxy` are the same variable. A value set with `setx` is not visible to programs that are already running. The conflicts list calls that out.
- `setx NAME ""` stores an empty string, which still counts as set. The copyable PowerShell command deletes the variable instead. Proxwhy does not run it.

## Build

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```text
dotnet build ProxyWhy.sln -c Release
dotnet test ProxyWhy.sln -c Release
```

## Publish

Self-contained single-file `win-x64` executable:

```text
dotnet publish "src/ProxyWhy/ProxyWhy.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true
```

Output:

```text
src/ProxyWhy/bin/Release/net8.0-windows/win-x64/publish/Proxwhy.exe
```

The publish profile lives at `src/ProxyWhy/Properties/PublishProfiles/Portable.pubxml`.

## Project layout

```text
ASSETS/                 Branding (Icon.png, Icon.ico)
src/ProxyWhy/           WPF app (window, view model, theme, icon)
src/ProxyWhy.Core/      Resolvers, matchers, and models. No WPF reference
tests/ProxyWhy.Tests/   xUnit tests
LICENSE
README.md
ProxyWhy.sln
```

## License

MIT. See [LICENSE](LICENSE).

Inter is included under the SIL Open Font License. See [src/ProxyWhy/Fonts/LICENSE.txt](src/ProxyWhy/Fonts/LICENSE.txt).

## Disclaimer

**Use this software entirely at your own risk.**

The publisher of Proxwhy provides this software as-is, with no guarantees of any kind. By downloading, installing, copying, or using this software, you agree that you alone are fully responsible for everything that happens as a result—including, without limitation:

- incorrect, incomplete, outdated, or missing proxy verdicts, explanations, or suggested commands
- programs, flags, policies, PAC scripts, or settings that this software does not read
- any request sent when you click Test connection, and any download when you click View PAC file
- any command you copy from this software and run yourself, including commands that change proxy settings or require administrator rights
- network, firewall, permission, DNS, TLS, proxy, PAC, or configuration problems
- any damage to hardware, software, systems, backups, accounts, or other property
- any direct, indirect, incidental, special, consequential, punitive, or other damages, losses, costs, or claims of any kind

You are solely responsible for verifying proxy behavior on your own machines, for any change you make to proxy settings, and for deciding whether this software is suitable for your situation.

To the maximum extent permitted by applicable law, the publisher, author(s), and contributors shall have **no liability** whatsoever arising out of or related to this software or its use (or inability to use it), whether based in contract, tort (including negligence), strict liability, or any other legal theory—even if advised of the possibility of such damages.

If you do not agree to this disclaimer, do not use the software.

To view the licenses of the icons used in this project, [please click here](https://github.com/m1ixu/Proxywhy/blob/main/LUCIDE-LICENSE.md).
