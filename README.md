# Reeve Discovery Host

A [Reeve](https://github.com/reeve-iot/reeve) plugin that scans each Kubernetes node for devices Reeve can offer for
adoption: UPnP devices found with SSDP, and USB devices plugged into the node, such as radio sticks and USB-serial
adapters. It also lists each node's USB-serial ports and GPU render nodes, so other workloads can be given one.
Reeve's own mDNS discovery does not see any of these.

Documentation and the product overview: [reeve-iot.dev](https://reeve-iot.dev).

It has two parts:

| Part | What it is |
|---|---|
| `src/Reeve.Plugins.DiscoveryHost` | The plugin. Reeve loads it in-process. It registers no devices and only declares the scan workload. Published as an OCI artifact. |
| `services/Reeve.Discovery.Host` | The scanner. A .NET container that Reeve runs on every node when you start a scan. It scans, posts what it found to Reeve and exits. |

## How it works

The plugin declares the scanner as a `scan-per-node` workload. Each time you press **Scan** on the plugin's
Deployment page in Reeve, Reeve starts one short-lived pod on each node, on the host network, with the node's USB sysfs tree, `/dev/serial` and
`/dev/dri` mounted read-only. The scanner runs each enabled scan once under a 90-second deadline and posts the results
to the backend with the workload token Reeve gives it:

- adoption candidates (UPnP devices and USB devices) to `/api/workloads/self/discovery-candidates`;
- hardware inventory (USB-serial ports and GPU render nodes, per node) to `/api/workloads/self/hardware-inventory`.

Candidates show up in Reeve's discovery list, and inventory in the device pickers of other workloads. The scanner
needs no Linux capability and opens no port.

## Requirements

- A Reeve host with Reeve SDK 1.14.1 support, with the Kubernetes workload provider. The Docker workload provider does
  not run per-node workloads.
- `linux/amd64` or `linux/arm64` nodes.
- Multicast on the host network for SSDP, and udev for the `/dev/serial/by-id` links of USB-serial adapters.
- The `workloads.approve` permission to install it.

## Installation

Install **Discovery Host** from the plugin marketplace in Reeve and approve the workload. Then open **Plugins**, press
**Deployment** on the Discovery Host instance and press **Scan**. To add it by hand, use the
OCI reference `ghcr.io/reeve-iot/reeve-plugin-discovery-host`. The scanner image is
`ghcr.io/reeve-iot/reeve-plugin-discovery-host/discovery-host`; the plugin manifest pins it by digest, so you never
deploy it yourself.

## Documentation

- [Operations](docs/operations/README.md): requirements, installation, configuration, upgrades, troubleshooting.
- [Architecture](docs/architecture/README.md): how the plugin and the scanner work.
- [FAQ](docs/faq.md): known problems and common questions.
- [Contributing](CONTRIBUTING.md): building, testing and releasing.

## Licence

MIT, see [LICENSE](LICENSE). The released artefacts carry the notices of the third-party packages they ship, see
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
