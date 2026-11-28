# Security policy

The scanner runs on every node with host networking and read-only access to the node's USB sysfs tree, `/dev/serial`
and `/dev/dri`. It needs no Linux capability, opens no port and runs as an unprivileged user. It authenticates to
Reeve with the per-workload token Reeve gives it, which reaches only that workload's own `/api/workloads/self`
endpoints. The candidates it reports carry device identifiers such as UPnP USNs and USB serial numbers, and Reeve
stores them as sent.

## Reporting a vulnerability

Report privately through GitHub private vulnerability reporting: use **Report a vulnerability** on this repository's
**Security** tab. Do not open a public issue or pull request.

Include the affected version, the steps to reproduce the problem, and what an attacker gains. A problem in Reeve
itself belongs in the [Reeve repository](https://github.com/reeve-iot/reeve/security).

## Supported versions

Security fixes go into the newest release.
