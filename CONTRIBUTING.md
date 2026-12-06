# Contributing

## Building

You need the .NET 11 SDK. Every project targets `net11.0`.

```bash
dotnet build ReevePluginDiscoveryHost.slnx -c Release
```

The Reeve SDK packages come from nuget.org. Their version is `<ReeveSdkVersion>` in `Directory.Build.props`.

To build the scanner image, run Docker with BuildKit from the repository root:

```bash
docker buildx build -f services/Reeve.Discovery.Host/Dockerfile --load -t discovery-host:dev .
```

## Testing

```bash
dotnet test tests/Reeve.Plugins.DiscoveryHost.Tests -c Release
dotnet test tests/Reeve.Discovery.Host.Tests -c Release
sh tools/third-party-notices/test-os-packages.sh
```

The tests need no Docker, no Reeve backend and no devices. Most provider tests read fake sysfs and `/dev` trees from
temporary directories. Two tests run the real SSDP and USB scans on the machine: one sends an SSDP M-SEARCH on the
local network, the other lists the machine's `/sys/bus/usb`. Both pass whatever they find.

## Things to keep in step

- `reeve-plugin.json` and the plugin agree on the plugin type id `discovery-host`, the permission `workloads.deploy`
  and `dllAssetName`, which is the plugin's `AssemblyName`. The plugin tests check this.
- Every scan toggle in `reeve-plugin.json` reaches the scanner as a `Discovery__Host__*` environment variable in the
  workload's `env` list, and that name must bind to `DiscoveryHostOptions`. The scanner tests check this, and that
  the bootstrap variables match the names the scanner reads.
- Host devices are mounted as read-only `hostPaths`, never as `devices`. A device entry stops the pod from starting
  on a node that lacks the device.
- The workload declares no `network.ports`. Under host networking a port is an exclusive node port and can collide
  with a service already listening on the node.
- The plugin compiles in constants from the SDK, such as the permission code. When you move `ReeveSdkVersion`, set
  `minBackendVersion` in `reeve-plugin.json` to the same version, and release again. `PLUGINDEV_VERSION` in the
  workflows moves on its own, with the `Reeve.PluginDev` release the plugin is packed with: `pack` writes the
  manifest's `declared` section, which Reeve 1.3.0 and later require.
- `<EnableDynamicLoading>true</EnableDynamicLoading>` stays on the plugin project. Without it the build emits no
  `.deps.json` and Reeve cannot resolve the plugin's dependencies.
- The scanner serializes through the source-generated `DiscoveryHostJson` context. When a provider puts a value of a
  new type into candidate metadata, add that type to the context, or serialization fails.
- Reeve keeps only the candidate metadata keys on its allowlist ([metadata allowlist](https://github.com/reeve-iot/reeve/blob/v1.1.0/docs/reference/discovery.md#metadata-allowlist)). A new key the
  scanner sends must be on that list, or Reeve drops it.

## Pull requests

Open pull requests against `main`. The CI workflow (`.github/workflows/ci.yml`) builds and tests every pull request
and every push to `main` on `linux/amd64` and `linux/arm64` runners, builds the scanner image for both architectures
and packs the plugin without a signature. Add a CHANGELOG entry for user-visible changes.

Renovate keeps NuGet packages, the Dockerfile base images and GitHub Actions up to date. The Reeve SDK version and
.NET major versions are bumped by hand.

## Releasing

1. Move the changes under a new version heading in `CHANGELOG.md`.
2. Merge to `main`, then push the tag `vX.Y.Z`. The tag sets the version of both artefacts.

The Release workflow (`.github/workflows/release.yml`) runs CI and, at the same time, builds the scanner image
natively on an amd64 and an arm64 runner. `tools/image-index.sh` joins the two images into an OCI image index, and the
workflow packs the plugin with `reeve-plugindev pack`, stamping the index digest into the manifest and signing the
build with the `REEVE_PLUGIN_SIGNING_KEY` secret of the GitHub Environment `release`, which the build job runs in,
under the `reeve` signer label. The signature covers a digest of
every file of the build (`reeve-build-v1`), which needs `reeve-plugindev` 1.1.0 or later: 1.0.x signed only the entry
DLL, and Reeve 1.1.0 treats such a multi-file build as unsigned. The secret must hold the Reeve publisher key; the
workflow checks its public half. The release job refuses a packed manifest without a `declared` section. Only when CI
and the build have both passed does it push each architecture's image by digest and the index as
`ghcr.io/reeve-iot/reeve-plugin-discovery-host/discovery-host:X.Y.Z`, so the registry holds no per-architecture tags,
then the plugin to
`ghcr.io/reeve-iot/reeve-plugin-discovery-host:X.Y.Z`, and then create the GitHub Release with that version's
`CHANGELOG.md` section as its notes. The plugin and the image always share a version. A version that is already on
ghcr is not pushed again, so do not move a published tag; to correct a bad release, publish the next version.

The signing key is an environment secret only, with no repository-level copy. A maintainer creates the `release`
environment once, with the secret and a deployment rule that admits only release tags (`v*`), as a tag rule rather than
a branch rule, so no other workflow or branch can read the key.
