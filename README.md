# Charge Monitor

A Windows desktop battery monitor with a live charge rate, estimated time to full, battery health, and a ten-minute power history.

![Charge Monitor with example readings](docs/preview.png)

The preview uses sample data. Charge Monitor requests a new reading every second. The displayed watts measure power entering the battery. Wall or charger power may be higher while the laptop is running.

## Get the app

Download `ChargeMonitor.exe` from the repository's Releases page when a release is available. Double-click it on Windows 10 or 11. The app uses the .NET Framework included with these versions of Windows.

Some battery controllers do not report a live rate or full capacity. The app can estimate from measured battery gain after collecting enough readings. If Windows supplies insufficient information, the time or wattage remains unavailable. **Copy details** provides the current readings and their source for troubleshooting.

## Build from source

On Windows, open PowerShell in this folder and run

```powershell
.\build.ps1 -Test
```

The executable is written to `bin\ChargeMonitor.exe`. The build uses the C# compiler supplied with .NET Framework 4.x. The optional test run checks the estimate logic with sample readings and does not require a battery.

GitHub Actions also builds the app and runs the tests on Windows. The workflow uploads the executable as a build artifact. To publish a version, download that artifact and attach the executable to a GitHub Release.

## Project layout

- `src/BatteryReader.cs` reads Windows battery data and handles fallback sources.
- `src/EstimateEngine.cs` calculates time to full and tracks recent readings.
- `src/Program.cs` contains the Windows interface.
- `tests/EstimateTests.cs` checks calculations with sample data.

## Support the project

Maintainers can apply for [GitHub Sponsors](https://docs.github.com/en/sponsors/receiving-sponsorships-through-github-sponsors/setting-up-github-sponsors-for-your-personal-account). After approval, add your account to `.github/FUNDING.yml` to show a Sponsor button.

## License

Charge Monitor is available under the [MIT License](LICENSE).
