# FAQ

## Problems

### Nothing is discovered after installing the plugin

Cause: a `scan-per-node` workload runs only when a scan is started, and the discovery list shows only candidates a
plugin claims.

Fix: open **Plugins**, find the Discovery Host instance, press **Deployment** and then **Scan**. Candidates appear
after Reeve's next discovery pass (up to five minutes) and expire an hour after the scan. Switch the discovery list
to all candidates to see the ones no plugin claims. Scan again after you plug in a new device.

### The Deployment page says workload consent is needed

Cause: the consent recorded for the workload does not cover what it needs now.

Fix: on the Deployment page choose **Review and consent**. This needs the `workloads.approve` permission.

### Every report is refused with 401 or 403

Cause: the workload token is missing or expired, or the installed manifest does not set
`privileges.callsBackendRest`. The scanner logs a warning per refused report and carries on, and those results are
lost.

Fix: look in the backend log for refused `/api/workloads/self` requests, check that the installed manifest is the
released one, and run the scan again so it gets a fresh token.

### The pod fails with `REEVE_BACKEND_URL environment variable is required`

Cause: Reeve did not pass `REEVE_BACKEND_URL` or `REEVE_WORKLOAD_TOKEN`. The scanner stops at once and that node's
scan fails; it is not retried.

Fix: check the workload's environment in the installed manifest: `REEVE_BACKEND_URL` from `bootstrap:backendBaseUrl`
and `REEVE_WORKLOAD_TOKEN` from `bootstrap:workloadToken`.

### SSDP finds nothing

Cause: the node's network does not pass multicast to `239.255.255.250:1900`.

Fix: check that multicast works on the node's network. SSDP cannot work on a network that blocks it.

### USB finds nothing

Cause: the node has no `/sys/bus/usb` tree, or `usbSysPath` points somewhere else.

Fix: check that `/sys/bus/usb/devices` on the node lists the device, and that `usbSysPath` is `/sys/bus/usb`.

### No hardware inventory appears for a node

Cause: the scanner does not know the node's name, the record has no device path, or its path lies outside the host
paths approved for the workload. Reeve drops such records; candidates are still sent.

Fix: leave `serialDevicePath` and `driDevicePath` at their defaults. Under Reeve, `NODE_NAME` is always set; when
you run the image by hand, pass it.

### A USB-serial adapter has no inventory record

Cause: the node has no `/dev/serial/by-id` link for it. udev creates these links.

Fix: check that udev runs on the node and that `/dev/serial/by-id/` lists the adapter.

### A GPU shows a raw PCI vendor id instead of a name

Cause: only Intel, AMD and NVIDIA vendor ids have names. The scanner ships no PCI database.

Fix: none needed. The vendor id, driver and PCI id still identify the card.

### The log says the deadline cut the scan short

Cause: a scan did not finish within `GlobalDeadlineSeconds` (90 seconds) and was abandoned.

Fix: none needed; what was reported before the deadline stays.

### The scan pod and its log are gone

Cause: Kubernetes deletes each scan Job and its pod five minutes after it finishes.

Fix: read the logs with `kubectl logs` soon after the scan.

## Questions

### Does it run on Docker?

No. The Docker workload provider does not run per-node workloads. You can run the image by hand for development; see
[Running the scanner by hand](operations/README.md#running-the-scanner-by-hand).

### Does it find Bluetooth devices?

No. The [Bluetooth plugin](https://github.com/reeve-iot/reeve-plugin-bt) does that.

### Why does a USB hub or keyboard show up?

The USB scan reports every USB device on the node except root hubs. Reeve lists them as candidates; dismiss the ones
you do not need.
