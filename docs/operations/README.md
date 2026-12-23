# Operations

Discovery Host scans each Kubernetes node for devices Reeve can offer for adoption and reports them to the backend.
This guide covers what it needs, how to install and configure it, and how to troubleshoot it.

## Requirements

- A Reeve host with Reeve SDK 1.14.1 support. The plugin's `minSdkVersion` is 1.14.1.
- The Kubernetes workload provider. The Docker workload provider refuses per-node workloads when you install, so the
  scan does not run on a Docker-only installation.
- `linux/amd64` or `linux/arm64` nodes. The image is built for both.
- Multicast on the host network, for SSDP (M-SEARCH to `239.255.255.250:1900`).
- udev on nodes with USB-serial adapters, so `/dev/serial/by-id/*` exists.
- The `workloads.approve` permission for the user who installs it, because the workload uses host networking and
  host paths.

### What each scan finds

| Scan | Finds | Reads (read-only) |
|---|---|---|
| SSDP | UPnP devices such as media renderers, smart TVs, streaming boxes, speakers and lighting bridges. They announce over UPnP, not mDNS. A device that announces several unique service names (USNs) appears once per USN. | the host network |
| USB | every USB device on the node except root hubs: radio sticks (for example Zigbee coordinators), SDR receivers, USB-serial adapters and also hubs, keyboards or webcams. USB-serial adapters also get an inventory record. | `/sys/bus/usb`, `/dev/serial` |
| GPU | the node's DRM render nodes and their owning group, as inventory only, so another workload can later be given one | `/dev/dri`, `/sys/class/drm` |

Bluetooth devices are found by the [Bluetooth plugin](https://github.com/reeve-iot/reeve-plugin-bt), not here.

## Installation

1. Install **Discovery Host** from the plugin marketplace in Reeve, or add the OCI reference
   `ghcr.io/reeve-iot/reeve-plugin-discovery-host`. The install asks you to approve the plugin's one workload and
   its privileges: host networking, multicast on the local network, backend REST access and the three read-only host
   paths.
2. The plugin's `discovery-host` workload is a `scan-per-node` workload. Nothing runs until you start a scan.
3. Open **Plugins**, find the Discovery Host instance and press **Deployment**. Press **Scan** there, or call
   `POST /api/workloads/{id}/scan` (needs `integrations.manage`; it answers 409 while a scan is running).

Reeve then starts one Kubernetes Job on each Ready, schedulable node. It gives the scanner the backend URL and a per-workload
token, and sets `NODE_NAME` to the node's name. There is no secret for you to manage. A pod that fails is not
retried, Kubernetes stops a pod that runs longer than 300 seconds, and each Job and its pod are deleted 300 seconds
after they finish. To list the scan pods while they exist:

```bash
kubectl get pods -n <namespace> -l reeve-iot.dev/scan-node -L reeve-iot.dev/scan-node
```

`<namespace>` is the namespace Reeve deploys workloads into.

The plugin itself registers no devices and opens no session, so it reports Healthy. The workload's health mode is
`container`, so Reeve follows the scan containers.

Each scan pod runs every enabled scan once, at the same time, under a 90-second deadline, then exits 0. A scan that
has not finished by the deadline is abandoned. What it reported before the deadline stays; SSDP reports at the end
of each round, so a round cut short is lost.

## What Reeve does with the results

Reeve picks up the candidates in its next discovery pass, which runs every five minutes by default, or at once when
you start a discovery scan in Reeve. A candidate expires an hour after it was last seen. Because this plugin scans
only on demand, its candidates disappear an hour after each scan. The discovery list shows only candidates a plugin
claims by default; switch to all candidates to see the rest.

An SSDP candidate's identifier is the device's USN. A USB candidate's identifier is `vendor:product:serial`, or
`vendor:product:<bus-port>`, where the bus-port is the device's sysfs directory name such as `1-1.2`, when
the device has no serial number. Reeve stores these identifiers as sent.

Hardware inventory (USB-serial ports by their `/dev/serial/by-id` path, and GPU render nodes with their owning
group) is recorded per node and counts as present for seven days. Other workloads' device fields offer it in a
picker.

## Configuration

### Workload parameters

Set these on the workload in Reeve. Each scan toggle reaches the scanner as the environment variable shown.

| Parameter | Type | Default | Environment variable | Effect |
|---|---|---|---|---|
| `usbSysPath` | hostPath | `/sys/bus/usb` | mounted at `/sys/bus/usb` | Host USB sysfs tree for the USB scan |
| `serialDevicePath` | hostPath | `/dev/serial` | mounted at `/dev/serial` | Host serial device tree; a node without it still scans |
| `driDevicePath` | hostPath | `/dev/dri` | mounted at `/dev/dri` | Host DRM tree; the scan only stats `/dev/dri/renderD*` and never opens a render node |
| `ssdpEnabled` | boolean | `true` | `Discovery__Host__Ssdp__Enabled` | Run the SSDP scan |
| `usbEnabled` | boolean | `true` | `Discovery__Host__Usb__Enabled` | Run the USB scan |
| `gpuEnabled` | boolean | `true` | `Discovery__Host__Gpu__Enabled` | Run the GPU scan; a node without `/dev/dri` reports nothing |

Leave the three host paths at their defaults. The scanner reports device paths as it sees them inside the
container, and Reeve drops inventory whose path is outside the host paths you approved. All three are mounted
read-only.

### Scanner settings

The scanner reads the `Discovery:Host` configuration section, and environment variables override it with the `__`
separator, for example `Discovery__Host__Ssdp__Rounds=3`. Settings that are not workload parameters keep their
defaults under Reeve; you can change them when you run the scanner yourself.

| Setting | Default | Effect |
|---|---|---|
| `GlobalDeadlineSeconds` | `90` | Deadline for the whole scan, at least 1. A scan still running at the deadline is abandoned and the process exits 0. |
| `NodeName` | the `NODE_NAME` variable | Node name for hardware inventory. A configured value wins over `NODE_NAME`. With neither, no inventory is sent; candidates still are. |
| `Ssdp:Enabled` | `true` | See `ssdpEnabled` |
| `Ssdp:Rounds` | `2` | M-SEARCH rounds per search target. A second round catches devices that answer late. |
| `Ssdp:ResponseTimeoutMs` | `5000` | How long each round waits for answers |
| `Ssdp:ServiceTargets` | `ssdp:all` | UPnP search targets to query. `ssdp:all` finds every device; a narrower target such as `urn:schemas-upnp-org:device:MediaRenderer:1` (`Discovery__Host__Ssdp__ServiceTargets__0=...`) reduces noise. |
| `Usb:Enabled` | `true` | See `usbEnabled` |
| `Gpu:Enabled` | `true` | See `gpuEnabled` |

### Environment set by Reeve

| Variable | Effect |
|---|---|
| `REEVE_BACKEND_URL` | Backend base URL. Without it the scanner fails at start, and that node's scan fails. |
| `REEVE_WORKLOAD_TOKEN` | Bearer token for the workload's own `/api/workloads/self` endpoints. Without it the scanner fails at start. |
| `NODE_NAME` | The node's name, from the pod's `spec.nodeName` |

## Logs

These are the lines to look for in a scan pod's log:

| Line | Level | Meaning |
|---|---|---|
| `discovery.host.backend: reporting to <url>` | Information | The backend URL the scanner posts to |
| `discovery.host.started: SSDP=... USB=... GPU=... Deadline=...s` | Information | Which scans run, and the deadline |
| `SSDP scan starting. Rounds=... Targets=...` | Information | The SSDP rounds and search targets |
| `USB scan starting.`, `GPU scan starting.` | Information | The USB and GPU scans started |
| `discovery.gpu.render_nodes: <n> render node(s) under <path>` | Information | What the GPU scan found |
| `discovery.ssdp.limit: ignored ... SSDP answer(s) over the limit ...` | Warning | The SSDP scan reached its limit of 256 candidates, or 64 from one address; the answers over it were not reported |
| `discovery.host.deadline: ...` | Warning | The deadline cut the run short |
| `discovery.host.shutdown: ...` | Warning | The pod was stopped before the scans finished |
| `discovery.host.finished` | Information | The run ended |
| `discovery.host.stopped` | Information | The process is stopping |

A report the backend refused or could not receive is logged as a `Warning` with the HTTP status or the error. Raw
SSDP and USB descriptors (USN, serial numbers) are written to the log only at `Debug`. They are still sent to Reeve
as candidate identifiers.

Read the logs with `kubectl logs` while the pod exists; Kubernetes deletes it five minutes after the scan.

## Running the scanner by hand

For development you can run the image outside Reeve. Pass the backend URL and the token of an installed
`discovery-host` workload; **Rotate token** on its Deployment page issues one and replaces the workload's token
(needs `workloads.approve`). Without `NODE_NAME` no hardware inventory is sent:

```bash
docker run --rm --network host \
  -v /sys/bus/usb:/sys/bus/usb:ro -v /dev/serial:/dev/serial:ro -v /dev/dri:/dev/dri:ro \
  -e REEVE_BACKEND_URL=<backend-url> -e REEVE_WORKLOAD_TOKEN=<token> -e NODE_NAME=<node> \
  ghcr.io/reeve-iot/reeve-plugin-discovery-host/discovery-host:<version>
```

Inventory sent this way is still dropped unless its paths lie inside the host paths approved for the workload. The
image runs as UID 2000 in group `dialout` (GID 20).

## Upgrading

Install the new plugin version from the marketplace. The plugin pins the scanner image by digest, so the next scan
uses the new image. With Reeve's default compatibility enforcement, a version whose `minSdkVersion` is above
your Reeve SDK version, or in another major version, does not install.

## Troubleshooting

Start with the logs of a scan pod. Known problems with their causes and fixes are in the [FAQ](../faq.md).

- SSDP: check that the node's network passes multicast to `239.255.255.250:1900`.
- USB: check that `/sys/bus/usb/devices` on the node lists the device.
- Backend: the URL in the `discovery.host.backend` line must answer `/health/live` from a pod on the host network,
  for example:

```bash
kubectl run -n <namespace> --rm -it --restart=Never probe --image=curlimages/curl \
  --overrides='{"spec":{"hostNetwork":true,"dnsPolicy":"ClusterFirstWithHostNet"}}' \
  -- curl -s <backend-url>/health/live
```
