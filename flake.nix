{
  description = "Ephemeris — local-first project memory and planning engine";

  inputs.nixpkgs.url = "github:NixOS/nixpkgs/nixos-unstable";

  outputs =
    { self, nixpkgs }:
    let
      systems = [
        "x86_64-linux"
        "aarch64-linux"
        "x86_64-darwin"
        "aarch64-darwin"
      ];
      forAllSystems = nixpkgs.lib.genAttrs systems;
    in
    {
      packages = forAllSystems (
        system:
        let
          pkgs = import nixpkgs { inherit system; };
          frontend = pkgs.buildNpmPackage {
            pname = "ephemeris-frontend";
            version = "1.0.0";
            src = ./frontend;

            # Regenerate after changing package-lock.json:
            #   nix run nixpkgs#prefetch-npm-deps -- frontend/package-lock.json
            npmDepsHash = "sha256-VGCNs2IySuZ+Z0hN31U2lO8TZPxcU0QERsmc99075ZE=";

            # npm 11 treats optional peer deps from @napi-rs/wasm-runtime as
            # required, but package-lock.json omits @emnapi/core and
            # @emnapi/runtime. Keep `npm ci` in sync with the pinned lockfile.
            npmFlags = [ "--legacy-peer-deps" ];

            installPhase = ''
              runHook preInstall
              cp -r ../wwwroot $out
              runHook postInstall
            '';
          };
          backend = pkgs.buildDotnetModule {
            pname = "ephemeris";
            version = "1.0.0";
            src = ./.;
            projectFile = "Ephemeris.csproj";

            # Regenerate with:
            #   nix build .#default.passthru.fetch-deps -o fetch-deps
            #   ./fetch-deps deps.json
            nugetDeps = ./deps.json;
            dotnet-sdk = pkgs.dotnetCorePackages.sdk_10_0;
            dotnet-runtime = pkgs.dotnetCorePackages.aspnetcore_10_0;
            dotnetFlags = [ "-p:SkipFrontendBuild=true" ];
            executables = [ "Ephemeris" ];
            meta.mainProgram = "Ephemeris";

            postInstall = ''
              mkdir -p $out/lib/ephemeris/wwwroot
              cp -r ${frontend}/. $out/lib/ephemeris/wwwroot/
            '';
          };
        in
        {
          inherit frontend;
          default = backend;
        }
      );

      # Machine-level service. Use an existing user when vault/repository access
      # is required; otherwise the service runs as a contained DynamicUser.
      nixosModules.default =
        {
          config,
          lib,
          pkgs,
          ...
        }:
        let
          cfg = config.services.ephemeris;
          appDir = "${cfg.package}/lib/ephemeris";
        in
        {
          options.services.ephemeris = {
            enable = lib.mkEnableOption "Ephemeris project memory";
            package = lib.mkOption {
              type = lib.types.package;
              default = self.packages.${pkgs.stdenv.hostPlatform.system}.default;
              description = "Ephemeris package to run.";
            };
            port = lib.mkOption {
              type = lib.types.port;
              default = 5232;
              description = "Loopback HTTP port.";
            };
            user = lib.mkOption {
              type = lib.types.nullOr lib.types.str;
              default = null;
              description = "Existing user with vault/repository access; null uses DynamicUser.";
            };
            environmentFile = lib.mkOption {
              type = lib.types.nullOr lib.types.path;
              default = null;
              description = "Optional environment file containing source paths and provider secrets.";
            };
            readWritePaths = lib.mkOption {
              type = lib.types.listOf lib.types.str;
              default = [ ];
              description = "Additional paths allowed for approved Markdown write-back.";
            };
          };

          config = lib.mkIf cfg.enable {
            systemd.services.ephemeris = {
              description = "Ephemeris project memory and planning engine";
              wantedBy = [ "multi-user.target" ];
              wants = [ "network-online.target" ];
              after = [ "network-online.target" ];
              environment = {
                ASPNETCORE_URLS = "http://127.0.0.1:${toString cfg.port}";
                ASPNETCORE_ENVIRONMENT = "Production";
                Ephemeris__DataDirectory = "/var/lib/ephemeris";
                LocalApi__BaseUrl = "http://127.0.0.1:${toString cfg.port}";
              };
              serviceConfig = {
                ExecStart = "${cfg.package}/bin/Ephemeris --contentRoot ${appDir}";
                StateDirectory = "ephemeris";
                DynamicUser = cfg.user == null;
                Restart = "on-failure";
                RestartSec = 3;
                NoNewPrivileges = true;
                PrivateTmp = true;
                ProtectSystem = "strict";
                ProtectHome = "read-only";
                ReadWritePaths = cfg.readWritePaths;
              }
              // lib.optionalAttrs (cfg.user != null) { User = cfg.user; }
              // lib.optionalAttrs (cfg.environmentFile != null) {
                EnvironmentFile = cfg.environmentFile;
              };
            };
          };
        };

      # Recommended local deployment: an ordinary user service naturally sees
      # the user's Obsidian vault, Git repositories, and Celestial descriptor.
      homeManagerModules.default =
        {
          config,
          lib,
          pkgs,
          ...
        }:
        let
          cfg = config.services.ephemeris;
        in
        {
          options.services.ephemeris = {
            enable = lib.mkEnableOption "Ephemeris user service";
            package = lib.mkOption {
              type = lib.types.package;
              default = self.packages.${pkgs.stdenv.hostPlatform.system}.default;
            };
            port = lib.mkOption {
              type = lib.types.port;
              default = 5232;
            };
            dataDirectory = lib.mkOption {
              type = lib.types.str;
              default = "${config.xdg.dataHome}/ephemeris";
            };
            vaultRoot = lib.mkOption {
              type = lib.types.nullOr lib.types.str;
              default = "${config.home.homeDirectory}/Documents/knowledge-base";
            };
            environmentFile = lib.mkOption {
              type = lib.types.nullOr lib.types.path;
              default = null;
            };
          };
          config = lib.mkIf cfg.enable {
            systemd.user.services.ephemeris = {
              Unit = {
                Description = "Ephemeris project memory and planning engine";
                After = [ "network-online.target" ];
              };
              Install.WantedBy = [ "default.target" ];
              Service = {
                ExecStart = "${cfg.package}/bin/Ephemeris --contentRoot ${cfg.package}/lib/ephemeris";
                Restart = "on-failure";
                RestartSec = 3;
                Environment = [
                  "ASPNETCORE_URLS=http://127.0.0.1:${toString cfg.port}"
                  "ASPNETCORE_ENVIRONMENT=Production"
                  "Ephemeris__DataDirectory=${cfg.dataDirectory}"
                  "LocalApi__BaseUrl=http://127.0.0.1:${toString cfg.port}"
                ]
                ++ lib.optional (cfg.vaultRoot != null) "Sources__Vault__Root=${cfg.vaultRoot}";
              }
              // lib.optionalAttrs (cfg.environmentFile != null) {
                EnvironmentFile = cfg.environmentFile;
              };
            };
          };
        };

      devShells = forAllSystems (
        system:
        let
          pkgs = import nixpkgs { inherit system; };
        in
        {
          default = pkgs.mkShell {
            name = "ephemeris-dev";
            buildInputs = [
              pkgs.dotnetCorePackages.sdk_10_0
              pkgs.git
              pkgs.nuget
              pkgs.bun
              pkgs.nodejs_24
              pkgs.sqlite
              pkgs.mkcert
              pkgs.nssTools
            ];
            shellHook = ''
              echo "Entered Ephemeris development shell"
              dotnet --version
            '';
          };
        }
      );
    };
}
