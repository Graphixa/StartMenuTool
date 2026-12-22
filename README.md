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
4. That saves a copy (default `C:\StartMenuTool\start2.bin`) and copies it into every profile, then restarts `StartMenuExperienceHost`.
5. Leave **Also apply to Default profile** checked so new accounts get the same layout.
6. Leave **Reapply this layout at every logon** unchecked unless you want the layout copied again at every sign-in (that overwrites user pins). **Remove enforcement** deletes that logon task without redeploying.

Without admin you can still **Export current Start** (defaults to the Desktop).

### Another PC — paste JSON

`start2.bin` is an encrypted JSON document. The **JSON** tab decrypts it so you can copy the text to another machine running this tool.

1. On the source PC, open the JSON tab (it loads this account's layout) and copy the text, or **Save as .bin**.
2. On the target PC, paste into the JSON tab (or **Load .bin...**).
3. **Save as .bin...** then **Deploy file**, or **Deploy JSON** as administrator.

This is the *inner* start2.bin JSON (`"id": "W~MSEdge"`, `"id": "P~AppId"`), **not** `Export-StartLayout` / Intune `ConfigureStartPins` JSON. Those are a different format and a different delivery channel.

You can drag a `.bin` or `.json` file onto the window.

## Use the CLI

| Command | Details |
|---|---|
| `StartMenuTool.exe export` | Save this account's Start to `C:\StartMenuTool\start2.bin`. |
| `StartMenuTool.exe export C:\StartMenuTool\start2.bin` | Same, with an explicit path. |
| `StartMenuTool.exe export --json` | Save decrypted layout JSON to `C:\StartMenuTool\start.json`. |
| `StartMenuTool.exe export layout.json` | Save JSON to that file (`.json` selects JSON instead of `.bin`). |
| `StartMenuTool.exe deploy` | Copy `C:\StartMenuTool\start2.bin` to every profile (or `start.json` if that is what is there). |
| `StartMenuTool.exe deploy start2.bin --no-default` | Deploy that `.bin`; skip the Default profile (new accounts). |
| `StartMenuTool.exe deploy layout.json --enforce --no-default` | Encode the JSON to `C:\StartMenuTool\start2.bin`, deploy it, skip Default, and install a SYSTEM logon task that recopies the file at every sign-in. For Action1 / RMM, ship the file and run this. |
| `StartMenuTool.exe remove-enforcement` | Delete that logon task. Does not change anyone's current Start menu. Without `--enforce`, `deploy` leaves any existing task alone. |

## Notes

- A one-time copy does not lock Start. Users can still pin and unpin until the next overwrite. Check **Reapply this layout at every logon** (or pass `--enforce`) to wipe those changes at sign-in. To truly block pinning, use Start Layout group policy / MDM as well.
- Deploy kills `StartMenuExperienceHost` so the current session reloads the new file.
- Keep a copy of `start2.bin` from a matching Windows 11 version. Do not mix 21H2 `start.bin` with 22H2+ `start2.bin`.
- JSON encode/decode is reverse-engineered. If a Windows update changes the container, decrypt will fail instead of writing garbage.
