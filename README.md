# Cofiteria

Cofiteria is a Windows x86 browser built with WinForms and .NET Framework 4.0. It supports Gemini, Gopher, Spartan, Finger, Text, Nex, and Scroll. Each tab has its own navigation history. Click **+** after the last tab to open a new tab, or click **×** on a tab to close it. Ctrl-click or middle-click a link to open it in a new tab. Ctrl+L focuses the address bar, Ctrl+T opens a tab, and Ctrl+W closes it.

Click the star to add or remove a bookmark for the current session. Click the folder button to open the bookmarks window. Select a bookmark and click **Add to bar** to pin it to the bar below the tabs. Click **Remove from bar** to remove it from the bar while keeping it in the list.

From the cup menu, choose **Browsing history** to see and reopen visited addresses. Browsing history is saved between sessions. Click **Clear history** to delete entries for the selected time range after confirming.

From the cup menu, open **Settings** and go to the **Interface language** tab. Select a language and click **Save**. Your choice takes effect the next time Cofiteria starts. Available languages are Russian, English, Ukrainian, Belarusian, and Kazakh. On first launch, the browser uses the Windows display language if supported and falls back to English otherwise.

On the **Appearance** tab, you can choose the font, colors, and how images are displayed, and preview a sample page.

On the **Cache** tab, you can disable caching or set how long pages and images are kept, from 1 minute to 24 hours. By default, the cache is kept in memory until the browser closes. **Clear pages**, **Clear media**, and **Clear all** take effect immediately. Click **Save** to apply a new retention period.

From the cup menu, choose **Help** or press **F1**. In the settings window, **F1** opens the settings help topic. Help opens in Windows HTML Help in the selected interface language. The **Protocols** section describes supported addresses, default ports, and how TLS certificates are handled.

## Running on Windows XP

Browser icons by [Yusuke Kamiyamane](https://p.yusukekamiyamane.com/).

**zoon62** created the **TangoXP** theme. The window frame uses graphics from the Blue variant. The embedded PNGs were extracted from `TangoXP.msstyles`. The theme metadata lists “Creative commons”.

Extract `Cofiteria-xp-x86-help.zip` into a single folder and run `Cofiteria.exe`. You need **.NET Framework 4.0** installed. The TLS libraries `libssl-3.dll` and `libcrypto-3.dll` are in the same folder as the executable. Help files are in the `help` subfolder.

### Example addresses

- `gemini://geminiprotocol.net/`
- `gopher://gopher.floodgap.com/`
- `spartan://spartan.mozz.us/`
- `finger://mozz.us/michael` or `finger://michael@mozz.us`
- `text://txt.textprotocol.org/`
- `nex://nightfall.city/`

For Scroll, enter an address beginning with `scroll://`. The browser requests the document in the interface language with English as a fallback, shows response metadata, and renders basic Scrolltext elements.

For HTTP and HTTPS links, Cofiteria offers to open the system browser. Use **Save file…** to save files. Download limits are 1 MiB for text and 16 MiB for files. If a Gemini or Scroll resource requires a client certificate, the browser displays that status.

## TLS and certificates

Gemini and Scroll use TLS. Text uses TCP on port 1961 by default and TLS when port 1965 is specified.

For DNS hostnames, the browser sends the server name via SNI. It negotiates TLS 1.3 or 1.2 through OpenSSL, checks the certificate name and validity period, and stores the SHA-256 fingerprint on the first connection to each host and port. This allows the browser to open capsules with self-signed certificates.

If the certificate changes, the browser blocks the request and shows both fingerprints and the path to the trust file. After independently verifying the new fingerprint, delete the indicated file and reopen the address. These files are stored in `SmallWebBrowser\certificates` under the user's local application data folder.

## Building

Interface translations are stored in `src/lang`. The build copies them into the `lang` subfolder next to `Cofiteria.exe`. To change a translation in an existing build, edit the corresponding language file and restart the browser.

Open `src/Cofiteria.csproj` in Visual Studio with .NET Framework 4.0 support, or build the project with MSBuild.

```bat
msbuild src\Cofiteria.csproj /p:Configuration=Release
```

The build output goes to `src\bin\Release`. TLS requires two x86 OpenSSL 3.5.9 libraries. You can copy them from the browser archive or build them yourself. The SHA-256 hash of `openssl-3.5.9.tar.gz` is `603f5602e2eef00d77fbd429d34dcd5822bb301757a1bc9cdb24c670f1eb859a`. [OpenSSL 3.5.9 source code](https://github.com/openssl/openssl/releases/tag/openssl-3.5.9)

The build copies the precompiled `Cofiteria.*.chm` files into the `help` subfolder next to `Cofiteria.exe`. After editing the help, compile the corresponding `Cofiteria.<language>.hhp` project from `src/help` in HTML Help Workshop. If you have Free Pascal with `chmcmd` installed, you can run a command such as `chmcmd Cofiteria.uk.hhp` from the same directory. Help pages use UTF-8. The English table of contents uses Windows-1252, and the others use Windows-1251. In the Kazakh project, the language code `0x419` sets the table of contents encoding to Windows-1251. [Microsoft HTML Help Compiler](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/htmlhelp/about-the-html-help-compiler)

On Linux, use the MinGW-w64 **i686 cross-compiler with MSVCRT**, Perl, and GNU Make. The Windows XP build used GCC 12 with MinGW-w64 10 from Debian 12.

```sh
tools/build-openssl-xp.sh /path/to/openssl-3.5.9 src/bin/Release
```

Protocol specifications. [Gemini](https://geminiprotocol.net/docs/protocol-specification.gmi) · [Gopher](https://www.rfc-editor.org/rfc/rfc1436) · [Spartan](https://github.com/michael-lazar/spartan/blob/main/public/specification.gmi) · [Finger](https://www.rfc-editor.org/rfc/rfc1288) · [Text](https://textprotocol.org/) · [Nex](https://nightfall.city/nex/info/specification.txt) · [Scroll](https://github.com/michael-lazar/smolnet-portal/blob/main/docs/scroll_spec.txt)
