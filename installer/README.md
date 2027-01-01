# Windows setup EXE

This installer bundles the verified framework-dependent x64 app and Microsoft's .NET 11.0.1 x64 runtime installer. One download provides the setup wizard, runtime installation, shortcuts, and an uninstaller. Administrator permission is requested to install the runtime. The Windows App SDK is bundled with the app.

## Build

1. Install .NET 11 SDK, WinUI build tooling, and Inno Setup 7.
2. Build the working app using the README's `dotnet build` command.
3. Copy the complete `PostBridge/PostBridge/bin/Desktop` folder contents to `artifacts/installer-app`. Do not use `dotnet publish`: the tested publish layout had WinUI resource startup failures.
4. Obtain Microsoft's `dotnet-runtime-11.0.1-win-x64.exe` from its official .NET 11 release metadata, verify the SHA512 value, and place it in `artifacts`.
5. Run `ISCC.exe installer/PostBridge.iss`.

The result is `artifacts/setup/PostBridge-2.0.1-windows-x64-Setup.exe`. Generated payloads and executables are ignored by Git. User templates and settings are preserved on uninstall. The installer remains unsigned; packaging does not remove SmartScreen warnings. A trusted code-signing identity is required for a signed release.