# Stampede Renamer

Renames your movies, TV shows, music and audiobooks the way Plex likes them, by Buffalo Studios.

## Download

**[Download the latest Stampede Renamer for Windows](https://github.com/BuffaloWill83/stampede-releases/releases/latest)**: open the link and click `StampedeRenamer-Setup-x.y.z.exe` under **Assets**.

Windows may say "Windows protected your PC" because the installer isn't code-signed. Click **More info**, then **Run anyway**.

Installed copies check this page for updates on their own and install them when you restart the app.

## Stampede Companion (for the Plex computer)

If Plex runs on a different computer, Stampede needs that computer's library folders shared on your home network so **Transfer** can put renamed files straight into the right show and season folder.

**[Download Stampede Companion](https://github.com/BuffaloWill83/stampede-releases/raw/main/Stampede-Companion.zip)**, then on the Plex computer:

1. Unzip it and double-click **Stampede Companion.cmd**. Click **Yes** when Windows asks.
2. It lists your Plex library folders. Untick any you don't want shared, then click **Share these folders**.
3. On your other PC, open the address it shows (like `\\PLEXPC`) once in File Explorer and sign in with the Plex computer's account if asked.
4. In Stampede: **Transfer › Find them automatically**.

It shares only those folders, sets the network to Private and turns on Windows file sharing. No files are moved or changed, and **Stop sharing (undo)** removes the shares it made.
