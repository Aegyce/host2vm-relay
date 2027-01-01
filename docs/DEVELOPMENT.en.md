# Development

[English](DEVELOPMENT.en.md) · [简体中文](DEVELOPMENT.md)

The Windows app uses .NET 8 and WinForms. Look in `src/UI` for the desktop interface, `src/Integration` for both routing modes and `src/Networking` for connection management. Rust handles SSH in `native/relay-core` and UDP on the VM in `native/vm-agent`.

## Build and test on Windows x64

Run the commands from the repository root. Use the Rust version in `rust-toolchain.toml` on both systems.

1. In Linux or WSL, install Rust and binutils. Build the two Linux executables that ship with the Windows app.

   ```sh
   rustup target add x86_64-unknown-linux-musl aarch64-unknown-linux-musl
   bash scripts/build-native-linux.sh --with-core
   cargo test --manifest-path native/Cargo.toml --locked
   ```

2. On Windows, install the .NET 8 SDK, MSVC C++ build tools, the Windows SDK, Rust and Node.js. Run these commands in PowerShell.

   ```powershell
   rustup target add x86_64-pc-windows-msvc
   ./scripts/build-native.ps1 -Architectures x64
   ./build.ps1 -Test
   dotnet run --project tests/TransportHarness -c Release -- --local-check artifacts/checks/windows-transport.json
   ```

3. Find test results and screenshots in `artifacts/checks`. Start the app with `./build.ps1 -Run`.

## Releases

To build every package, install Inno Setup 7 and the MSVC tools for all three architectures. Add the Rust targets `i686-pc-windows-msvc` and `aarch64-pc-windows-msvc`. Run `./scripts/build-native.ps1`, then `./build.ps1 -Package`. The installers and portable ZIPs appear in `artifacts/release`.

Use an X.Y version in `src/Host2VMRelay.csproj` and `packaging/Host2VMRelay.iss`. Update `CHANGELOG.md` and [the release notes](RELEASE_NOTES.md). A push to `main` publishes a new version after the required checks pass. Existing stable releases are preserved.

See [UI design](UI_DESIGN.md) and [performance tests (中文)](PERFORMANCE_AUDIT.md) for details. Run tests that change network routes only in an isolated environment.
