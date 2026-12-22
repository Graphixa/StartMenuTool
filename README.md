# StartMenuTool

Export the current Windows 11 Start menu layout and copy it to other user profiles on the same PC.

Windows 11 stores that layout as `start2.bin` under the Start Menu Experience Host package. Microsoft does not offer a supported full-layout export (Intune `ConfigureStartPins` only covers pinned apps). This tool uses the same `start2.bin` copy method most admins use. It is unofficial; a feature update can change the file format.

## Requirements

- Windows 11 22H2 or later (`start2.bin`)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build
- Administrator rights to deploy or install the logon task (export works as a standard user)

## Build

From the repo root:

```bat
dotnet build StartMenuTool\StartMenuTool.csproj -c Release
```

The exe is:

```
StartMenuTool\bin\Release\net10.0-windows\StartMenuTool.exe
```

Single-file publish (framework-dependent, needs the .NET 10 desktop runtime on the target PC):

```bat
dotnet publish StartMenuTool\StartMenuTool.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

That output is:

```
StartMenuTool\bin\Release\net10.0-windows\win-x64\publish\StartMenuTool.exe
```

Self-contained (larger, no runtime install):

```bat
dotnet publish StartMenuTool\StartMenuTool.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

## Use the GUI

1. Sign in as the user whose Start menu you want to copy. Pin and arrange apps as usual.
2. Run `StartMenuTool.exe` (no admin needed for this step).
3. **Export start2.bin** — as a standard user this defaults to your Desktop; after elevation it defaults to `C:\ProgramData\CustomStart\start2.bin`. **Run as administrator** keeps the path you already chose.
4. Click **Run as administrator** (or relaunch the exe elevated).
5. **Deploy now** copies the file into every user profile and restarts `StartMenuExperienceHost`. Check **Also apply to Default profile** so new accounts get the same layout.
6. Optional: **Install logon task** registers a SYSTEM task that re-applies the layout at every logon (existing profiles only, not Default). Use this when you want the layout enforced rather than a one-time template.

You can also drag a `.bin` file onto the window to set the deploy source.

## Use the CLI

Useful from scripts or the scheduled task:

```bat
StartMenuTool.exe export C:\ProgramData\CustomStart\start2.bin
StartMenuTool.exe deploy C:\ProgramData\CustomStart\start2.bin
StartMenuTool.exe deploy C:\ProgramData\CustomStart\start2.bin --no-default
StartMenuTool.exe install-task C:\ProgramData\CustomStart\start2.bin
StartMenuTool.exe uninstall-task
```

`install-task` always passes `--no-default` so logon enforcement does not keep rewriting the Default profile.

## Notes

- Users can still pin and unpin after a copy. This is a template/enforce-by-overwrite tool, not a lock-down policy. To block changes, use the Start Layout group policy / MDM setting as well.
- Deploy kills `StartMenuExperienceHost` so the current session reloads the new file.
- Keep a copy of `start2.bin` from a matching Windows 11 version. Do not mix 21H2 `start.bin` with 22H2+ `start2.bin`.
