{
  description = "FFXIV Dalamud plugins";

  inputs.nixpkgs.url = "github:NixOS/nixpkgs/nixos-unstable";

  outputs = { self, nixpkgs }:
    let
      system = "x86_64-linux";
      pkgs = nixpkgs.legacyPackages.${system};
      dotnet = pkgs.dotnetCorePackages.sdk_10_0;

      # Dalamud's reference assemblies ship with XIVLauncher rather than NuGet,
      # so a reproducible build pins the published distribution instead of
      # reading whatever version happens to be installed. Dalamud.NET.Sdk picks
      # this up via DALAMUD_HOME. Bump the hash when Dalamud updates -- a failing
      # `nix build` prints the correct one.
      dalamud = pkgs.fetchzip {
        url = "https://goatcorp.github.io/dalamud-distrib/latest.zip";
        hash = "sha256-HDarTeonwOduedsZexpIx/n4W9eA6sVB1WgoNz6Kgfw=";
        stripRoot = false;
      };

      plugin = name: pkgs.buildDotnetModule {
        pname = name;
        version = "0.1.0";
        src = ./.;
        projectFile = "${name}/${name}.csproj";
        nugetDeps = ./. + "/${name}/deps.json";
        dotnet-sdk = dotnet;
        dotnet-runtime = dotnet;
        executables = [ ];
        env.DALAMUD_HOME = "${dalamud}";
      };

      # One package per plugin directory -- discovered, not listed, so adding a
      # plugin is adding a folder.
      names = builtins.attrNames (pkgs.lib.filterAttrs
        (n: t: t == "directory" && builtins.pathExists (./. + "/${n}/${n}.csproj"))
        (builtins.readDir ./.));

      built = pkgs.lib.genAttrs names plugin;
    in
    {
      # `nix build` with no argument builds every plugin, each under its own
      # subdirectory of ./result. `nix build .#<Name>` builds just one.
      packages.${system} = built // {
        default = pkgs.linkFarm "xiv-plugins"
          (pkgs.lib.mapAttrsToList (name: path: { inherit name path; }) built);
      };

      devShells.${system}.default = pkgs.mkShell {
        packages = [ dotnet ];
        env.DOTNET_ROOT = "${dotnet}/share/dotnet";
        shellHook = ''
          export PATH="$DOTNET_ROOT:$PATH"
          echo "dotnet $(dotnet --version) — build with: dotnet build <Name>"
        '';
      };

      formatter.${system} = pkgs.nixpkgs-fmt;
    };
}
