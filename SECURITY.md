# Security policy

Violet Desk is a local Windows desktop utility. It listens on `127.0.0.1`
only by default and has no telemetry, accounts, or cloud service.

## Reporting a vulnerability

Please report security issues privately through the repository's GitHub
Security Advisory tab (or contact the maintainer directly if advisories are
not enabled yet). Include:

- affected version/commit,
- reproduction steps or a proof of concept,
- the impact you believe it has.

Please do not open a public issue for an unpatched vulnerability.

## Scope notes

- The installer, HUD, and Dock request administrator rights. Changes that
  widen those privileges or write outside `%LOCALAPPDATA%` need explicit
  review.
- `config.json` may contain a local proxy API secret; never commit a real
  configuration file.
- The optional Clash/mihomo integration reads a local named pipe and the
  local Clash Verge `config.yaml` secret. It stays disabled by default.
