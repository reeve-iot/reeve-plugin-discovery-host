# Changelog

All notable changes to this project are documented in this file. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/).
The plugin and the scanner image are released together under one version.

## [1.1.0] - Unreleased

### Security

- The SSDP scan bounds what hosts on the local network can make it do. It ignores datagrams over 8 KiB, header values
  over 512 characters or with control characters, and lines after the end of the headers, and reports at most 256
  candidates per scan.
- The SSDP scan reports a device's `LOCATION` only when it is an `http` or `https` URL on the address that sent the
  response, so a host on the network cannot point Reeve at a different host, such as a cloud metadata endpoint or a
  service on the node. The candidate is still reported without it.
- The USB scan treats a serial, manufacturer or product string from a device descriptor as absent when it has control
  characters or is over 256 characters.
- The scanner image's base images are pinned by digest, and Renovate pins the base image digests and the GitHub
  Actions to commit SHAs.

## [1.0.0] - 2026-11-28

First release, built against the Reeve 1.0.0 SDK. It needs Reeve 1.0.0 or later with the Kubernetes workload
provider.

### Added

- The Discovery Host plugin, published as a signed OCI artifact at `ghcr.io/reeve-iot/reeve-plugin-discovery-host`.
- The scanner image `ghcr.io/reeve-iot/reeve-plugin-discovery-host/discovery-host` for `linux/amd64` and
  `linux/arm64`, run by Reeve on every node as the plugin's `discovery-host` workload each time you start a scan.
- SSDP discovery of UPnP devices, USB discovery of the devices plugged into each node, and an inventory of each
  node's USB-serial ports and GPU render nodes.

[1.1.0]: https://github.com/reeve-iot/reeve-plugin-discovery-host/releases/tag/v1.1.0
[1.0.0]: https://github.com/reeve-iot/reeve-plugin-discovery-host/releases/tag/v1.0.0
