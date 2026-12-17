# Windows 7 compatibility assessment

## Target

The desktop target is Windows 7 SP1 on x86 and x64, using WPF and .NET Framework 4.8. The cloud backend and Android client are separate products and must not be required to run on the shop PC.

## Development host findings (2026-12-06)

- .NET Framework 4.8 runtime is installed (Release key `533509`; runtime version `4.8.09221`), and the .NET Framework 4.8 Developer Pack/reference assemblies are installed.
- Legacy MSBuild 4.8.9221 builds the WPF desktop and SQLite smoke projects for x86 and x64. Isolated x86/x64 database and business smoke suites pass on this development host.
- `System.Data.SQLite` 2.0.4 and architecture-matched SQLite 3.54.1 native libraries are staged in the desktop builds. They load and pass isolated database tests on this host; Windows 7 loading and runtime compatibility have **not** been verified.
- No Windows 7 machine was available. Application compatibility on Windows 7 remains **NOT VERIFIED**.

## Dependency research

- Microsoft lists .NET Framework 4.8 as installable on Windows 7 SP1 in both 32-bit and 64-bit editions; Microsoft also lists Windows 7 as out of support. This establishes framework OS eligibility, not application or driver validation. [Microsoft system requirements](https://learn.microsoft.com/dotnet/framework/get-started/system-requirements)
- The SQLite provider is pinned to `System.Data.SQLite` 2.0.4. Its NuGet metadata lists .NET Framework 4.7.1 as the included target and .NET Framework 4.8 as compatible. The 2.x package does not bundle the SQLite native engine; architecture-matched x86/x64 SQLite 3.54.1 libraries are included in the candidate desktop packages and pass database tests on the development host. This does not establish Windows 7 compatibility. Treat the archives as test candidates and do not deploy them to the shop until Windows 7 loading and database checks pass. [NuGet package metadata](https://www.nuget.org/packages/System.Data.SQLite/2.0.4), [upstream SQLite project clarification](https://system.data.sqlite.org/home/info/bf423b8b42ef370f7938b269e942d3310856bccb?t=h).
- The prior 1.0.x package line was not retained because upstream marks those packages deprecated for critical bugs. Windows 7 native loading and database behavior remain a release blocker until tested on the shop PC. [NuGet package versions](https://www.nuget.org/packages/System.Data.SQLite)

## Windows 7 SP1 prerequisites to verify on the shop PC

1. Windows 7 Service Pack 1, with current servicing and SHA-2 signing updates appropriate to the organization’s patch policy.
2. A .NET Framework 4.8 runtime installation supported by that Windows 7 SP1 image.
3. Current root certificates and a TLS configuration capable of validating the service’s HTTPS certificates. Never disable certificate validation or weaken TLS to force sync; offline local billing must continue if secure sync is unavailable.
4. x86 and x64 install smoke tests, including SQLite native provider loading, printer driver loading, database access, and application updates.
5. Official vendor drivers for the iBall WBS-650MV and TSC TE244 that support the installed Windows 7 edition and architecture.

Windows 7 runtime support, prerequisite status on the shop PC, vendor driver support, SQLite native runtime behavior, and cloud endpoint TLS behavior still require verification before release. Do not infer runtime compatibility from successful compilation on a newer Windows host.

## Diagnostics

Run `tools\collect-system-info.cmd` on the shop PC. It writes `tools\system-info.txt` with Windows edition/version/service pack, architecture, CPU, RAM, free disk, .NET Framework v4 Full `Version` and `Release` registry values (including the 32-bit registry view where present), and installed printer/driver information. Review the report locally before sharing it; it can include device and printer names.

## Verification status

| Item | Status |
|---|---|
| Development host .NET Framework runtime | DETECTED |
| .NET Framework 4.8 developer pack/build tools | DETECTED; x86/x64 builds pass |
| Windows 7 SP1 runtime execution | PHYSICAL TEST REQUIRED |
| x86 deployment | PHYSICAL TEST REQUIRED |
| x64 deployment | PHYSICAL TEST REQUIRED |
| Managed SQLite provider compatibility | BUILT AND TESTED ON DEVELOPMENT HOST; WINDOWS 7 NOT VERIFIED |
| Native SQLite engine selection/loading | ARCHITECTURE-MATCHED DLLS STAGED; HOST TEST PASS; WINDOWS 7 PHYSICAL TEST REQUIRED |
| Cloud HTTPS/TLS on target OS | PHYSICAL TEST REQUIRED |
| Scanner and printer drivers | PHYSICAL TEST REQUIRED |
