# Architecture

Discovery Host finds devices that Reeve's own mDNS discovery cannot see: UPnP devices that answer SSDP, USB devices
plugged into a node, and the node's GPU render nodes. It reports adoption candidates and a per-node hardware
inventory to the backend. It adopts nothing and registers no devices itself.

## Parts

| Part | Path | Role |
|---|---|---|
| Plugin | `src/Reeve.Plugins.DiscoveryHost/` | Registers the `discovery-host` plugin type. It has no configuration, opens no session and reports Healthy. |
| Manifest | `reeve-plugin.json` | The plugin's OCI manifest: the `workloads.deploy` permission, the one `scan-per-node` workload, its parameters and its environment. |
| Scanner | `services/Reeve.Discovery.Host/` | A .NET host that runs the scans once, reports the results and stops. |
| Scans | `services/Reeve.Discovery.Host/Providers/` | The SSDP, USB and GPU scans and the inventory record builders |

The plugin builds against `Reeve.PluginAbstractions` and the scanner against `Reeve.Discovery.Contracts`, which
holds the wire types `DiscoveryCandidateEnvelope` and `HardwareInventoryEnvelope`. Both packages come from nuget.org.

```text
                 install (OCI)              Scan, per node (Kubernetes Job)
  Reeve backend ──────────────► plugin ─────────────────────────────► scanner pod
        ▲                                                               │ SSDP / USB / GPU
        │                                                               │
        └── POST /api/workloads/self/{discovery-candidates,hardware-inventory} (Bearer workload token)
```

## Runtime

A scan pod runs to completion:

1. The scanner checks `REEVE_BACKEND_URL` and `REEVE_WORKLOAD_TOKEN` and fails at once if either is missing.
2. Every enabled scan starts at the same time under `GlobalDeadlineSeconds`.
3. The scanner waits for the scans or the deadline, whichever comes first. A scan that does not stop when it is
   cancelled, such as a stuck sysfs read, is abandoned. The log says whether the deadline or a shutdown ended the
   run.
4. The process exits 0, whether or not the deadline cut the run short.

The scanner binds no port and has no HTTP endpoint.

Each result is posted on its own, as a JSON array of one item. Reporting never throws after start. A candidate with
no type is dropped, and so is an inventory record with no node name or device path. A transport failure or a refused
POST is logged as a warning, and the scan carries on.

`NODE_NAME` is applied after configuration binding and only when `Discovery:Host:NodeName` is not set, so a
configured name wins.

## Scans

### SSDP

The SSDP scan sends `Rounds` M-SEARCH requests (`MX: 3`) for each search target and reads answers for
`ResponseTimeoutMs` after each, then reports every candidate the scan holds so far, so a report the backend missed is
sent again in the next round. A response without a USN is ignored. The candidate's identifier is the USN, and its
metadata holds the responder's address and source port, the search target and the `LOCATION` and `SERVER` headers when
present.

Any host on the network can answer, so the scan bounds what an answer can carry. It ignores a datagram over 8 KiB and
the lines after the blank line that ends the headers. It drops a header value over 512 characters or with control or
invisible formatting characters, and ignores a response left with no usable USN. Across all its rounds a scan holds at
most 256 candidates, and at most 64 from any one responding address; answers over either limit are counted and logged
as a warning when the scan ends. The first answer for a USN is the one kept. The per-address limit stops a single
address from filling the scan, not a host that answers from several addresses or forges them.

The scan keeps `LOCATION` only when it is an `http` or `https` URL without user info whose host is the IP address that
sent the response, and passes it on in canonical form, dropping it when that is over 512 characters. The host must not
be in 0.0.0.0/8, loopback, multicast or reserved (224.0.0.0/4 and 240.0.0.0/4, which includes 255.255.255.255), the
unspecified IPv6 address, or a cloud metadata or credential endpoint (169.254.169.0/24, 169.254.170.0/24,
`168.63.129.16`, `100.100.100.200`, `fd00:ec2::254`); the rest of 169.254.0.0/16 stays allowed for UPnP AutoIP. This
narrows where a host on the network can point a fetch of the device description. It does not make `LOCATION`
trustworthy: a UDP source address can be forged, so whatever fetches the URL must apply its own egress policy.

### USB

The USB scan reads `/sys/bus/usb/devices` on Linux; on any other OS it reports nothing. Every device with a vendor
and product id becomes a candidate, root hubs excepted. The identifier is `vendor:product:serial`, or
`vendor:product:<sysfs directory name>` when the device has no serial number. The metadata holds the vendor and
product ids, the sysfs directory name, and the manufacturer and product names when the device reports them. The
serial, manufacturer and product strings come from the device itself, so one with control or invisible formatting
characters or over 256 characters is treated as absent.

For a USB-serial device the inventory record uses the stable `/dev/serial/by-id` path, never the tty node, which can
change between boots. A by-id link names its tty, so the scan matches a device to its links through the tty nodes
under the device's interfaces: `<dev>:<cfg>.<if>/ttyUSB*` for USB-serial converters and
`<dev>:<cfg>.<if>/tty/ttyACM*` for CDC ACM devices. A device with several ports gets one inventory record per port.

### GPU

The GPU scan reads the render nodes from `/sys/class/drm` and stats `/dev/dri/renderD*`. Render nodes are inventory
only, never adoption candidates. The PCI id must be a full `vendor:device` pair, or both parts are left out. The
owning group comes from coreutils `stat`; a failed `stat` or a group id of 0 or less is left out rather than
reported as 0, which would name root's group. Intel, AMD and NVIDIA vendor ids get a name, others keep the raw id.
The display name leads with vendor, driver and PCI id, which is what tells an add-in card from an integrated GPU of
the same vendor.

## Rules

- Inventory is sent only when the node name is known. A USB candidate is sent with or without it.
- Raw identifiers (USN, serial numbers) appear in the scanner's log only at `Debug`. They are sent to Reeve as
  candidate identifiers.
- The scan needs no Linux capability. The image runs as UID 2000 in group `dialout` (GID 20), which can read USB
  serial devices.
- Host device trees are read-only `hostPaths`, never `devices`, so the scan starts on nodes that lack the device.
- The workload declares no ports and no metrics endpoint. Under host networking a port would be an exclusive node
  port.
