# ChangeTime

A small Windows tray app that sets your time zone and clock from your IP location. It's handy when you travel or use a VPN and want Windows to match the location your connection appears to come from.

## What it does

- Looks up your public IPv4 address and its country and time zone (using [ipwho.is](https://ipwho.is), with [ip-api.com](https://ip-api.com) as a fallback)
- Sets the Windows time zone to match
- Syncs the system clock with an NTP server (`time.windows.com`, `pool.ntp.org` or `time.google.com`) and corrects it if it's more than 1 second off
- Syncs again every hour, when the network changes and when the PC wakes from sleep

The tray icon shows the current state:

| Icon  | Meaning           |
|-------|-------------------|
| Green | Synced            |
| Amber | Syncing           |
| Red   | Something failed (hover for the error) |

## Tray menu

- **Sync now**: sync right away (double-clicking the icon does the same)
- **Use capital city time zone** (on by default): for countries with several time zones (US, Canada, Russia, Brazil, Australia and others), use the capital's zone instead of the one the IP lookup returns. Turn it off to use the IP's own zone.
- **Run at startup**: start ChangeTime when you log in. It's turned on automatically the first time the app runs.
- **Exit**

## Requirements

- Windows 10 or 11
- [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
- Administrator rights, because changing the system clock and time zone needs them. The app asks for elevation when it starts.

## Build

dotnet publish changetime -c Release

This produces a single `ChangeTime.exe` in `changetime/bin/Release/net10.0-windows/win-x64/publish/`.

## Notes

- **Startup**: "Run at startup" creates a Task Scheduler task named `ChangeTime Tray`, set to run with highest privileges, so the app starts elevated at logon without a UAC prompt. It's set not to stop on battery power and has no time limit.
- **Settings**: stored in `%APPDATA%\ChangeTime`.
- **One instance**: only one copy runs at a time.
- **Privacy**: the location lookup sends your IP to a third-party service. The fallback service (ip-api.com) only supports plain HTTP on its free tier. The tray tooltip shows your public IP, so check screenshots before you share them.

## License

[MIT](LICENSE)
