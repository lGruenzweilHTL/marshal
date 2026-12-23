# local-https Specification

## Purpose

Lets Marshal serve HTTPS on a LAN without a domain or a reverse proxy, with a certificate it creates and renews itself.

## ADDED Requirements

### Requirement: Own certificate
When `http.localCertificate` is enabled, Marshal SHALL serve HTTPS on the configured port with a certificate for exactly the configured names and IP addresses. It SHALL create the certificate and its root on first start and keep them in `/data`, with private keys readable only by Marshal. It SHALL be off by default. Plain HTTP SHALL stay available.

#### Scenario: Login over the LAN address
- **WHEN** the certificate covers `10.0.0.35`, and a browser opens `https://10.0.0.35:8443/` and accepts the certificate
- **THEN** the setup page and the password login work

#### Scenario: Restart
- **WHEN** Marshal restarts with unchanged names
- **THEN** it serves the same certificate

### Requirement: Renewal
Marshal SHALL renew the certificate before it expires, from the same root and without a restart.

#### Scenario: Certificate about to expire
- **WHEN** the certificate ends in less than 30 days
- **THEN** new connections get a renewed certificate from the same root while Marshal keeps running

#### Scenario: Names changed
- **WHEN** a configured address changes and Marshal restarts
- **THEN** the served certificate covers the new address

### Requirement: Root export
`marshal tls export` SHALL print the root certificate without its private key.

#### Scenario: Installing the root
- **WHEN** a user installs the exported root on a device
- **THEN** that device opens Marshal without a certificate warning

### Requirement: No passkeys on IP addresses
The web UI SHALL NOT offer passkeys when Marshal is opened through an IP address.

#### Scenario: Setup by IP address
- **WHEN** the setup page is opened at `https://10.0.0.35:8443/`
- **THEN** it offers a password and explains that passkeys need a name
