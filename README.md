# Stampede Renamer

Renames your movies, TV shows, music and audiobooks the way Plex likes them, by Buffalo Studios.

## Download

**[Download the latest Stampede Renamer for Windows](https://github.com/BuffaloWill83/stampede-releases/releases/latest)**: open the link and click `StampedeRenamer-Setup-x.y.z.exe` under **Assets**.

Windows may say "Windows protected your PC" because the installer isn't code-signed. Click **More info**, then **Run anyway**.

Installed copies check this page for updates on their own and install them when you restart the app.

## Stampede Companion (for the Plex computer)

If Plex runs on a different Windows PC, Stampede Companion lets **Transfer** send renamed files straight into the right show and season folder there. No shared folders, no Windows sign-in and no code to type.

**[Download Stampede Companion](https://github.com/BuffaloWill83/stampede-releases/raw/main/Stampede-Companion.exe)**, then on the Plex computer:

1. Open it. If Windows says "Windows protected your PC", click **More info**, then **Run anyway** (it isn't code-signed). Click **Yes** when Windows asks for permission.
2. It lists your Plex library folders. Untick any you don't want Stampede to use, then press **Set up**.

That's it. On your other PC, open **Transfer** in Stampede and it connects by itself. This needs Stampede **3.6 or newer**, signed in to Plex with the account that owns the server.

The Companion starts with Windows, and there's a desktop icon to open it again. If you had an older Companion, this replaces it.

**How it stays safe**

- It only answers devices on your home network, and only pairs with the owner of your Plex server.
- It only accepts video, audio, subtitle and artwork files, and only into the folders you ticked.
- It never overwrites a file. Undo only takes back files Stampede sent, and only if they haven't changed since.
- When you move a file, Stampede removes its copy only after every byte is checked on the Plex computer.
- **Remove Companion** takes it all away.
