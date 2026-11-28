# Changelog

All notable changes to this project are documented in this file. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/).
The plugin and the scanner image are released together under one version.

## [1.0.0] - 2026-11-28

First release, built against the Reeve 1.0.0 SDK. It needs Reeve 1.0.0 or later with the Kubernetes workload
provider.

### Added

- The Discovery Host plugin, published as a signed OCI artifact at `ghcr.io/reeve-iot/reeve-plugin-discovery-host`.
- The scanner image `ghcr.io/reeve-iot/reeve-plugin-discovery-host/discovery-host` for `linux/amd64` and
  `linux/arm64`, run by Reeve on every node as the plugin's `discovery-host` workload each time you start a scan.
- SSDP discovery of UPnP devices, USB discovery of the devices plugged into each node, and an inventory of each
  node's USB-serial ports and GPU render nodes.

[1.0.0]: https://github.com/reeve-iot/reeve-plugin-discovery-host/releases/tag/v1.0.0
