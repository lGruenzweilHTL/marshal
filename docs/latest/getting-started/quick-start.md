---
icon: fa-solid fa-play
order: 30
description: "Install Marshal with one command, create the admin account and send a first message."
---

# Quick start

Install Marshal with one command, create the admin account and send a first message. You end with a working web interface on your network.

## Before you start

- A Linux host with Docker and the Compose plugin ([requirements](requirements.md)). You do not need git or the source code.
- About 26 GB of free disk space for the default local models, and patience: the download takes a while. Without an NVIDIA GPU these models answer slowly; the installer warns you and lets you pick a smaller model or a cloud provider.
- Run the installer as your own user (in the `docker` group), not as root.

## Steps

::: steps
1. **Run the installer**

   ```sh
   curl -fsSL https://github.com/lGruenzweilHTL/marshal/releases/latest/download/install.sh | sh
   ```

   It asks for an install folder (accept `./marshal`), then runs the setup wizard.

2. **Answer the questions**

   Every question has a default. For a first try press Enter, except for Home Assistant if you want to connect it now. The wizard tests your answers and warns about problems, but never blocks. Press `Esc` to go back. [All questions](../installation/installer-questions.md) explains what each one does.

   Say yes when it asks whether to start Marshal.

3. **Wait**

   The installer downloads the images and models, starts Marshal, waits until it is healthy, tests every link and runs a check of the models and services. It prints "Marshal is running." at the end, with links.

4. **Create the admin account**

   Open the first link of the summary. It already contains the one-time setup code. Your browser warns about the certificate once: Marshal made it itself (the [security notes](../concepts/security-model.md#the-installer-and-the-first-login) explain why that is safe on your network). Accept it, then enter a user name, a display name and a password of at least 12 characters.

   Lost the code? Run `docker compose exec marshal marshal setup-code` in the install folder.
:::

## Check that it works

Open **Chat** and send a message. A reply means the model works. If something does not work yet, the installer's last lines name it and the fix; it exits with `2` then.

```sh
cd marshal
docker compose exec marshal marshal check
```

## Troubleshooting

- The container exits: `docker compose logs marshal` lists every configuration problem with file and key. See [troubleshooting](../guides/troubleshooting.md).
- Replies fail or never come: the models may still be downloading. Run the installer again in the folder; it only downloads what is missing.
- The browser says Marshal must be opened over HTTPS: you used `http://...:8080`. Use the HTTPS link of the summary (port 8443).
- The wizard prints `Could not set the owner of secrets/...`: run the `sudo chown` command it prints.

## Next

::: cards
- [Connect Home Assistant](connect-home-assistant.md)
- [The installer's questions](../installation/installer-questions.md)
- [Next steps](next-steps.md)
:::
