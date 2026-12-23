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

## Release

Push a version tag. GitHub Actions publishes a self-contained `win-x64` exe (no .NET runtime on the target PC) and attaches it to the GitHub Release.

```bat
git tag v1.0.0
git push origin v1.0.0
```

The asset is `StartMenuTool-1.0.0.exe`. That is the file to drop on a tech PC or ship with Action1.

## Use the GUI

### Same PC — push this account's Start to everyone

1. Sign in as the user whose Start menu you want. Pin and arrange apps as usual.
2. Run `StartMenuTool.exe` as administrator.
3. On the **File** tab, click **Apply current Start to all users**.
4. That saves a copy (default `start2.bin` next to `StartMenuTool.exe`) and copies it into every profile, then restarts `StartMenuExperienceHost`.
5. Leave **Also apply to Default profile** checked so new accounts get the same layout.
6. Leave **Reapply this layout at every logon** unchecked unless you want the layout copied again at every sign-in (that overwrites user pins). **Remove enforcement** deletes that logon task without redeploying.

Without admin you can still **Export current Start** (defaults to `start2.bin` next to the exe).

To push a `start2.bin` you already have, **Browse** to it on the File tab and click **Deploy file**.

### Another PC — paste JSON

`start2.bin` is an encrypted JSON document. The **JSON** tab decrypts it so you can copy the text to another machine running this tool.

1. On the source PC, open the JSON tab (it loads this account's layout) and copy the text, or **Save as .bin**.
2. On the target PC, paste into the JSON tab (or **Load .bin...**).
3. **Save as .bin...** then **Deploy file**, or **Deploy JSON** as administrator.

This is the *inner* start2.bin JSON (`"id": "W~MSEdge"`, `"id": "P~AppId"`), **not** `Export-StartLayout` / Intune `ConfigureStartPins` JSON. Those are a different format and a different delivery channel.

You can drag a `.bin` or `.json` file onto the window.

## Use the CLI

| Command                                                               | Details                                                                                                        |
| --------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------- |
| `StartMenuTool.exe export`                                            | Save this account's Start to `start2.bin` in the current folder.                                               |
| `StartMenuTool.exe export "C:\StartMenuTool\"`                        | Save `start2.bin` in specified folder.                                                                         |
| `StartMenuTool.exe export "C:\StartMenuTool\start2.bin"`              | Save `start2.bin` in specified folder with specific file name.                                                 |
|                                                                       |                                                                                                                |
| `StartMenuTool.exe export --json`                                     | Save decrypted layout JSON in the current folder.                                                              |
| `StartMenuTool.exe export --json "C:\StartMenuTool\"`                 | Save decrypted layout JSON in specified folder.                                                                |
| `StartMenuTool.exe export --json "C:\StartMenuTool\startlayout.json"` | Save decrypted layout JSON in specified folder with a specific file name.                                      |
|                                                                       |                                                                                                                |
| `StartMenuTool.exe deploy "start2.bin"`                               | Deploy specified file to every profile.                                                                        |
| `StartMenuTool.exe deploy "start2.bin" --no-default`                  | Deploy specified file. Skip Default profile (new users won't get this start menu layout, just existing users). |
| `StartMenuTool.exe deploy "layout.json" --enforce --no-default`       | Deploy specified JSON. Skip Default profile. Reapply at every logon.                                           |
| `StartMenuTool.exe remove-enforcement`                                | Delete the logon task. Does not change anyone's current Start menu.                                            |

## RMM

Any RMM that can copy files and run a command as Administrator or SYSTEM (Action1, Intune Win32, PDQ, etc.).

JSON push (typical): on a reference PC run `StartMenuTool.exe export --json`, paste that object into `Deploy-StartLayout.ps1`, and run the script as SYSTEM. It pulls the latest release exe, writes `layout.json`, deploys, then deletes the exe unless `$Enforce` is on. The script will not run until you replace the empty `pinnedList`.

File push:

1. On a reference PC, arrange Start menu apps, shortcuts the way it should look in the start menu, then use `StartMenuTool.exe export` (or `export --json` if you prefer the layout in json format).
2. Copy the self-contained release exe plus that `start2.bin` (or `layout.json`) to a folder that stays on the endpoint.
3. Run as SYSTEM:

```bat
StartMenuTool.exe deploy "C:\StartMenuTool\start2.bin"
```

`--no-default` skips the Default profile (new accounts). `--enforce` recopies the layout at every logon — leave the exe and file on disk; the logon task points at those paths.

```bat
StartMenuTool.exe deploy "C:\StartMenuTool\start2.bin" --enforce --no-default
StartMenuTool.exe deploy "C:\StartMenuTool\layout.json" --enforce --no-default
StartMenuTool.exe remove-enforcement
```

Do not run `--enforce` from a temp extract the RMM deletes afterwards.

## Notes

- A one-time copy does not lock Start. Users can still pin and unpin until the next overwrite. Check **Reapply this layout at every logon** (or pass `--enforce`) to wipe those changes at sign-in. To truly block pinning, use Start Layout group policy / MDM as well.
- Deploy kills `StartMenuExperienceHost` so the current session reloads the new file.
- Keep a copy of `start2.bin` from a matching Windows 11 version. Do not mix 21H2 `start.bin` with 22H2+ `start2.bin`.
- JSON encode/decode is reverse-engineered. If a Windows update changes the container, decrypt will fail instead of writing garbage.
