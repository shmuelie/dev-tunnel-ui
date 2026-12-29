---
title: Tunnels, Ports & Access Control
description: Create and manage Microsoft Dev Tunnels, forward local ports, configure access control rules, mint scoped tokens, and supervise active host and client sessions.
---

# Tunnels, Ports & Access Control

## Managing Tunnels

On the **Tunnels** page you can:

- **Filter & search**: Switch between **Owned** and **All** tunnels, filter live by name, tunnel ID, cluster, or label, or use the global search box in the title bar.
- **Create tunnels**: Specify an optional global name, description, cluster, labels, initial ports, and access policy. Newly created tunnels are **private (owner-only)** by default.
- **Quick Host**: Create and immediately start hosting a tunnel for one or more local ports in a single step.
- **Pin to Tray & Auto-host on Startup**: Pin frequently used tunnels so you can launch them from the tray's **Quick Host (Pinned)** menu, and toggle **Auto-host on Startup** (from the **Tunnels** page or **Settings**) to automatically resume hosting designated tunnels whenever DevTunnel UI launches (with one-shot offline-reconnect retry).
- **Mint Scoped Tokens**: Generate a short-lived tunnel JWT (`connect`, `host`, or `manage`) and copy it to the clipboard.

<figure class="app-screenshot">
  <a href="../../store/screenshots/01-tunnels.png">
    <img src="../../store/screenshots/01-tunnels.png" alt="DevTunnel UI Tunnels dashboard showing forwarded HTTP/HTTPS ports, access control rules, pinned auto-host tunnels, and scoped tokens." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>Manage Dev Tunnels, forwarded HTTP/HTTPS ports, access control rules, pinned auto-host tunnels, and scoped tokens in a fast, keyboard-friendly Windows dashboard.</figcaption>
</figure>

## Port Forwarding

For any selected tunnel, you can add, edit, or remove forwarded ports with protocol selection (`auto`, `http`, `https`, `ssh`).

- When the tunnel is currently hosted locally, adding or removing a port automatically calls `RefreshPortsAsync` on the live `TunnelRelayTunnelHost` so changes take effect without restarting the session.
- Copy public forwarding URIs or open HTTP/HTTPS endpoints directly in your browser.

## Access Control Rules

Dev Tunnels restrict access to the tunnel owner unless you explicitly grant access:

- Add **Access Control** rules for specific users, Entra tenants/groups, or organizations with chosen scopes (`connect`, `host`, `manage`).
- Enabling **anonymous** access allows anyone with the tunnel URL to connect — avoid exposing unauthenticated admin consoles, databases, or sensitive development servers anonymously.

## Active Sessions & System Tray

The **Active Sessions** page and system tray icon supervise all in-process host (`TunnelRelayTunnelHost`) and client (`TunnelRelayTunnelClient`) sessions:

- **Status-aware indicators**: Live badges and tray icons distinguish `Connecting`, `Retrying` (with error details), `Connected` (`HOSTING` / `CONNECTED`), and `Disconnected` / `HOST FAILED`.
- **Automatic reconnect**: Controlled by **Auto-reconnect sessions** in **Settings**. Initial connection attempts stop promptly on non-transient errors or after the initial retry cap so failures surface immediately.
- **Clean shutdown**: Selecting **Quit DevTunnel UI** from the tray gracefully disposes all active host and client connections before exiting.

<figure class="app-screenshot">
  <a href="../../store/screenshots/02-active-sessions.png">
    <img src="../../store/screenshots/02-active-sessions.png" alt="DevTunnel UI Active Sessions page displaying concurrent Host and Client tunnel sessions with live status, Quick Host, and event logs." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>Run concurrent in-process Host and Client tunnel sessions with live status, Quick Host, automatic reconnect, and per-session event logs.</figcaption>
</figure>
