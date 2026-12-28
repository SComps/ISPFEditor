# ISPFEditor

A cross-platform IBM z/OS **ISPF Editor** console TUI application written in **Visual Basic .NET (.NET 10)** using **Terminal.Gui v2**, compiling to standalone 64-bit **Native AOT** single-file executables for **Windows (x86_64)** and **Linux (x86_64 & ARM64 / aarch64)**.

## Highlights

- **Authentic 3270 ISPF Experience:** Deferred <kbd>Enter</kbd> execution, 6-character prefix line command area, `Command ===>` & `Scroll ===>` (`CSR`/`PAGE`/`HALF`/`DATA`/`MAX`/`n`), dynamic console resizing, PF1–PF12 keys + <kbd>PageUp</kbd>/<kbd>PageDown</kbd>, Overtype/Insert modes, and 100-level `UNDO`.
- **Full Line & Primary Command Set:** `I`/`TE`/`TS`/`TF` (including continuous `I` insert mode until blank line), `D`/`DD`, `C`/`CC`/`M`/`MM`/`R`/`RR`/`A`/`B`/`AK`/`BK`/`O`/`OO`, data & column shifts (`<`/`>` vs. `(`/`)`), `UC`/`LC`, `X`/`XX`/`S`/`F`/`L`, `HX`/`HXX`, `.labels`, `FIND`/`RFIND`, `CHANGE`/`RCHANGE`, `EXCLUDE`, `FLIP`, `HIDE`, `DELETE`, `SORT`, `CUT`/`PASTE`, `RESET`, `LOCATE`, `BOUNDS`, `COLS`, `MASK`, `TABS`, `RENUM`/`UNNUM`, `SOURCE`, and `MACRO`.
- **Unified Pattern Engine:** Case-insensitive Text, case-sensitive `C'...'`, Hex `X'...'`, Picture strings `P'...'` (including case-transforming replacements), and Regular Expressions `R'...'` / `RC'...'` with `WORD`/`PREFIX`/`SUFFIX`/`CHARS`, `X`/`NX`, column ranges, and label ranges.
- **UTF-8 / ASCII & IBM EBCDIC:** Auto-detects LF/CRLF UTF-8 files as well as IBM EBCDIC (`CP1047` & `CP037`, both `0x15` NEL / `0x25` LF delimited and `LRECL=80` fixed-record card images), displays as ASCII, edits true EBCDIC hex bytes in `HEX ON`/`HX`, and saves back as EBCDIC.
- **Syntax Highlighting (`HILITE`):** Auto-detects Bash/Shell, Windows Batch, PowerShell, COBOL, JCL, REXX, Assembler, VB.NET, C#, C/C++, Python, JavaScript/TypeScript, Java, SQL, XML/HTML, JSON, and YAML.
- **Option 3.4 Directory Browser (`DSLIST`):** Wildcard `Filter ===>`, direct path & path+wildcard navigation on `Command ===>`, Windows drive-letter browsing (`DRIVES` / `[..]`), auto-refresh on return, and multi-session `F2=Split` / `F9=Swap`.

## Documentation

See **[ISPFEditor_User_Manual.pdf](ISPFEditor_User_Manual.pdf)** for the complete user guide covering all commands, shortcuts, and power-user workflows.

## Building & Publishing (64-bit Native AOT)

```powershell
# Run tests
dotnet test ISPFEditor.slnx

# Windows x86_64 Native AOT single-file publish
.\publish.ps1
```

```bash
# Linux x86_64 / ARM64 (aarch64) Native AOT single-file publish
chmod +x ./publish.sh
./publish.sh
```
