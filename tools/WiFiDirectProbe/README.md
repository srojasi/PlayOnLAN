# Reference probe: controlled experiment C1

Development-only, independently implemented diagnostic. It changes several variables relative to PlayOnLAN and cannot by itself identify which one caused a different result. It is not a product, distribution package, or validated access point.

Build with the existing SDK, without fetching dependencies:

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
dotnet build .\tools\WiFiDirectProbe\WiFiDirectProbe.csproj -c Release --no-restore
```

Do not start until the user separately authorizes the real AP experiment and confirms that previous cleanup is complete. Confirm the ASUS adapter is unplugged and Windows Settings > Network & internet > Mobile hotspot is off. Keep Wi-Fi enabled. Keep the regular connection as agreed for the experiment. Make this guide available offline; a real AP may interrupt connectivity. No administrator shell or internet download is required.

```powershell
& 'C:\Users\Santiago\source\repos\PlayOnLAN\tools\WiFiDirectProbe\bin\Release\net10.0-windows10.0.19041.0\WiFiDirectProbe.exe' start
```

The program shows state, numeric status/error, thread ID and apartment, and validates generated credentials without printing them. `Start returned` is not proof of success. If `Started` appears, type `reveal` to show the generated SSID and password intentionally, then try connecting the tablet. Do not use transcripts or screenshots containing the password. Record SSID discovery, security shown by the tablet, authentication, tablet IP and local endpoint evidence if available, marking unknown values as such. If the client reports an open network, abort. A lack of Internet on the tablet is expected and does not alone prove local connection failure.

Type `stop` or press Ctrl+C; the session is limited to five minutes. A `Stopped` event confirms publisher state only, not all OS cleanup. On `Aborted`, Stop exception, timeout, stalled process or uncertain cleanup, do not retry. Wait for the program to exit, check that the SSID disappears from the tablet, and confirm normal networking. If needed, reconnect to the existing Windows Wi-Fi profile through Settings > Network & internet > Wi-Fi > Show available networks. If it still fails, restart Windows only as a last resort; forced termination or restarting does not prove native cleanup. Do not reset networking, delete profiles, change firewall, drivers, registry or unrelated adapters. Record sanitized output and final recovery state; never record the passphrase.

If this generated-default baseline succeeds, a later reviewed C2 may vary only the SSID. If it fails, inspect the result before deciding whether a native reference experiment is justified. Neither C2 nor a native experiment is authorized by this guide.
