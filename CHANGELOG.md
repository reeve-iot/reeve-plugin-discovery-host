# Changelog

All notable changes to this project are documented in this file. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/).
The plugin and the scanner image are released together under one version.

## [Unreleased]

## [1.4.0] - 2026-12-23

### Changed

- Built on Reeve SDK 1.14.1 and packed with `Reeve.PluginDev` 1.14.1. It needs a Reeve host with SDK 1.14.1 support.

## [1.3.0] - 2026-12-15

Built on Reeve SDK 1.9.0 and packed with `Reeve.PluginDev` 1.9.0. It needs a Reeve host with SDK 1.9.0 support.

### Changed

- The plugin is built against Reeve SDK 1.9.0 and packed with `Reeve.PluginDev` 1.9.0, and the manifest declares
  `minSdkVersion` 1.9.0.

## [1.2.1] - 2026-12-10

The scanner logs through source-generated log messages and records a symlink it cannot resolve while mapping the
serial devices. Its behaviour and its messages are unchanged.

### Changed

- The scanner image's final layer sets up the notices and the scanner user in one instruction.

## [1.2.0] - 2026-12-08

Built on Reeve SDK 1.4.0 and packed with `Reeve.PluginDev` 1.4.0. It needs a Reeve host with SDK 1.4.0 support.

### Changed

- The manifest declares `minSdkVersion` 1.4.0 in place of `minBackendVersion`.
- The release is signed with the new ML-DSA-65 publisher key, which a host that adopts SDK 1.4.0 verifies in place of
  the previous Ed25519 key.
- The release workflow refuses a packed manifest whose `minSdkVersion` differs from the committed one.

## [1.1.1] - 2026-12-06

The release is packed with `Reeve.PluginDev` 1.3.0, so its manifest carries the `declared` section that the
Reeve 1.3.0 platform requires. It still needs Reeve 1.1.0 or later.

### Changed

- `Reeve.PluginDev` moves to 1.3.0. The Reeve SDK and `minBackendVersion` stay at 1.1.0.
- The release workflow refuses a packed manifest that has no `declared` section.

## [1.1.0] - 2026-12-01

Built against the Reeve 1.1.0 SDK. It needs Reeve 1.1.0 or later.

### Changed

- The Reeve SDK (`Reeve.PluginAbstractions`, `Reeve.Discovery.Contracts`) and `Reeve.PluginDev` move to 1.1.0, and
  the plugin's `minBackendVersion` to 1.1.0.

### Security

- The release is signed with `Reeve.PluginDev` 1.1.0, whose signature covers a digest of every file of the build
  (`reeve-build-v1`), not only the entry DLL. Reeve 1.1.0 treats a multi-file build signed over the entry DLL alone,
  as 1.0.0 was, as unsigned.

- The SSDP scan bounds what hosts on the local network can make it do. It ignores datagrams over 8 KiB, header values
  over 512 characters or with control or invisible formatting characters, and lines after the end of the headers. It
  reports at most 256 candidates per scan, across all rounds, and at most 64 from any one address, so a single address
  cannot fill the scan.
- The SSDP scan reports a device's `LOCATION` only when it is an `http` or `https` URL on the address that sent the
  response, and never one on a loopback, unspecified, multicast or reserved address (which includes
  255.255.255.255) or in the link-local ranges of the cloud metadata and credential endpoints (169.254.169.0/24,
  169.254.170.0/24, 168.63.129.16, 100.100.100.200, fd00:ec2::254). It passes the URL on in canonical form, and drops
  it when that is over 512 characters. This narrows where a host on the network can point a fetch of the device description, but
  UDP source addresses can be forged, so whatever fetches it still needs its own egress policy. The candidate is still
  reported without `LOCATION`.
- The USB scan treats a serial, manufacturer or product string from a device descriptor as absent when it has control
  or invisible formatting characters or is over 256 characters. A device whose serial is dropped is identified by its
  sysfs path instead.

### Build

- The scanner image's base images and Dockerfile frontend are pinned by digest, and the workflows reference GitHub
  Actions by commit SHA. Renovate keeps both pins current.

## [1.0.0] - 2026-11-28

First release, built against the Reeve 1.0.0 SDK. It needs Reeve 1.0.0 or later with the Kubernetes workload
provider.

### Added

- The Discovery Host plugin, published as a signed OCI artifact at `ghcr.io/reeve-iot/reeve-plugin-discovery-host`.
- The scanner image `ghcr.io/reeve-iot/reeve-plugin-discovery-host/discovery-host` for `linux/amd64` and
  `linux/arm64`, run by Reeve on every node as the plugin's `discovery-host` workload each time you start a scan.
- SSDP discovery of UPnP devices, USB discovery of the devices plugged into each node, and an inventory of each
  node's USB-serial ports and GPU render nodes.

[1.3.0]: https://github.com/reeve-iot/reeve-plugin-discovery-host/releases/tag/v1.3.0
[1.2.1]: https://github.com/reeve-iot/reeve-plugin-discovery-host/releases/tag/v1.2.1
[1.2.0]: https://github.com/reeve-iot/reeve-plugin-discovery-host/releases/tag/v1.2.0
[1.1.1]: https://github.com/reeve-iot/reeve-plugin-discovery-host/releases/tag/v1.1.1
[1.1.0]: https://github.com/reeve-iot/reeve-plugin-discovery-host/releases/tag/v1.1.0
[1.0.0]: https://github.com/reeve-iot/reeve-plugin-discovery-host/releases/tag/v1.0.0
