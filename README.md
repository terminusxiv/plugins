# FFXIV Dalamud plugins

One folder per plugin. One flake. Nothing else.

```
plugins/
  flake.nix                devshell + one nix package per plugin
  TerminusLogger/
    TerminusLogger.csproj  9 lines
    TerminusLogger.json    plugin manifest
    *.cs
    deps.json              NuGet lock for the nix build
```

## Build

```bash
nix build .#TerminusLogger   # reproducible, pinned Dalamud
nix develop                  # then: dotnet build TerminusLogger
```

`nix build` works because [Dalamud.NET.Sdk](https://www.nuget.org/packages/Dalamud.NET.Sdk)
resolves Dalamud's reference assemblies through **`DALAMUD_HOME`**, which the
flake points at a pinned [dalamud-distrib](https://github.com/goatcorp/dalamud-distrib)
release rather than the live XIVLauncher install. The build depends on nothing
in `$HOME`.

Two first-run steps, both one-off:

1. `nix build` fails with the real hash for `latest.zip` — paste it over
   `pkgs.lib.fakeHash` in `flake.nix`. Repeat whenever Dalamud updates.
2. Generate the NuGet lock: `nix build .#TerminusLogger.fetch-deps && ./result`.

`dotnet build` inside `nix develop` uses your **live** Dalamud instead — the
version actually loading the plugin — which is what you want while iterating.

## Loading it in-game

Dalamud does not scan for plugins; it loads an explicit list. Register the build
output **once**:

`/xlsettings` → **Experimental** → **Dev Plugin Locations** → add
`~/scratch/ffxiv/plugins/TerminusLogger/bin/Debug/TerminusLogger.dll`

Enable **AutomaticReloading** on that entry and Dalamud reloads whenever the DLL
changes — so from then on `dotnet build` is the entire edit-test loop. Pointing
at `bin/Debug` directly is why there is no copy-to-`devPlugins` step.

> Dalamud's UI also accepts a **directory** as a location. If adding the repo
> root works, future plugins need no registration at all — untested, worth
> trying first.

### Or: publish a repo and skip dev plugins entirely

For something you want to *install and update* like any other plugin, serve a
[custom repository](https://dalamud.dev/plugin-publishing/custom-repositories/):
a static JSON file listing each plugin with a `DownloadLinkInstall` pointing at
its release zip. DalamudPackager — included in the SDK — emits that manifest and
`latest.zip` on a Release build. Add the JSON URL once under **Custom Plugin
Repositories**, and every plugin in this tree shows up in the Plugin Installer
with update notifications. Worth doing once there is more than one plugin here.

## Adding a plugin

A folder, a manifest, and this csproj:

```xml
<Project Sdk="Dalamud.NET.Sdk/15.0.0">
  <PropertyGroup>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
  </PropertyGroup>
</Project>
```

The SDK supplies the target framework, every Dalamud reference, and
DalamudPackager. The flake discovers `*/<Name>.csproj` by directory scan, so
`nix build .#NewPlugin` works with nothing registered anywhere.

## Environment

Verified 2026-08-24 on this install: Dalamud **15.0.3.2**, API level 15,
bundled runtime **.NET 10.0.0**, and installed plugins target
`.NETCoreApp,Version=v10.0` — hence `sdk_10_0` and `Dalamud.NET.Sdk/15.0.0`.
The release track publishes `AssemblyVersion 15.0.3.2`, matching exactly. Note
that dalamud-distrib's `apiN/` folders do **not** track Dalamud major versions
(`api15/version` reports `14.0.5.2`), so pin the release track, not `api15`.

## Plugins here

| Plugin | Status | What it does |
|---|---|---|
| [TerminusLogger](TerminusLogger/) | **loads in-game** | Exports character progression state — per-class levels and banked EXP, quest and hunting-log completion, currencies, duty state, chat — as append-only JSONL, one file per character per day. Design in `../progress_tracking/PLUGIN.md`. |
