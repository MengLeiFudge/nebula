# Self-hosted relay

Install the same Nebula build on the Windows host and on each player's computer. For a manual install, extract both mod directories into `BepInEx/plugins` and use one copy of each Nebula plugin. The host needs the build that includes `frp/frpc.exe`. The relay server runs `frps` and forwards connections to the host. The game and its saves stay on the host's computer.

## Set up the public server

These commands assume an x86-64 Linux server with systemd, OpenSSL, and sudo. For other CPU architectures, download the matching `frps` archive from the same frp release. Run the commands from this directory on the server.

```sh
curl -fLO https://github.com/fatedier/frp/releases/download/v0.65.0/frp_0.65.0_linux_amd64.tar.gz
printf '%s\n' '52ced8c5fdf772f48a9909da4c10c7568c061861946ac9af7a86eeaf14b7e6d5  frp_0.65.0_linux_amd64.tar.gz' | sha256sum -c - &&
  tar -xzf frp_0.65.0_linux_amd64.tar.gz frp_0.65.0_linux_amd64/frps &&
  sudo install -m 0755 frp_0.65.0_linux_amd64/frps /usr/local/bin/frps
```

Create the service account once. Replace `203.0.113.10` with the server's public IPv4 address. If players use a DNS name, use that name as the common name and set the subject alternative name to `DNS:your-hostname`.

```sh
sudo useradd --system --user-group --no-create-home nebula-relay
sudo install -d -m 0750 -g nebula-relay /etc/nebula-relay
sudo openssl req -x509 -newkey rsa:2048 -sha256 -nodes -days 365 \
  -subj '/CN=203.0.113.10' -addext 'subjectAltName=IP:203.0.113.10' \
  -keyout /etc/nebula-relay/relay.key -out /etc/nebula-relay/relay-ca.pem
sudo chgrp nebula-relay /etc/nebula-relay/relay.key
sudo chmod 0640 /etc/nebula-relay/relay.key
sudo install -m 0640 -g nebula-relay frps.toml /etc/nebula-relay/frps.toml
openssl rand -hex 32
sudoedit /etc/nebula-relay/frps.toml
```

Set `auth.token` to the generated value. Allow inbound TCP `7000` and `8469` in the server firewall and cloud security group. TCP `7000` is for the host's relay connection and TCP `8469` is for players. If you change `bindPort`, set `RelayControlPort` in the host's `BepInEx/config/nebula.cfg`. If you change `allowPorts`, use the selected game port in the relay address.

```sh
sudo install -m 0644 nebula-relay.service /etc/systemd/system/nebula-relay.service
sudo systemctl daemon-reload
sudo systemctl enable --now nebula-relay
sudo systemctl status nebula-relay
```

## Host and join

1. On the host, copy the public certificate `/etc/nebula-relay/relay-ca.pem` into the `frp` directory beside `frpc.exe`. Add the value of `auth.token` from `frps.toml` as `RelayToken` under `[Nebula - Settings]` in `BepInEx/config/nebula.cfg` while the game is closed. Copy the certificate again when the server certificate is replaced.
2. In Nebula's multiplayer network settings, enable **Self-Hosted Relay** and enter the relay server's public address in **Relay Address**. Use `203.0.113.10` for the default game port `8469` or `203.0.113.10:18469` for a custom game port. Match the address in the server certificate and the port allowed by `frps`.
3. Host a game. Players enter the relay address in **Join Game** and use the room password if you set one.

For troubleshooting, check the host's Nebula log and `sudo journalctl -u nebula-relay -n 50` on the relay server.
