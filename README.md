<div align="center">

<img src="tools/brand/froglock.svg" alt="FrogLock" width="128" height="128">

# FrogLock

**A free and open-source mod manager for Deadlock, by FrogSpace Studio.**

![Status](https://img.shields.io/badge/status-alpha-A2DFAB?style=flat-square&labelColor=111111)
![Platform](https://img.shields.io/badge/platform-Windows%2011%20x64-A2DFAB?style=flat-square&labelColor=111111)
![License](https://img.shields.io/badge/license-GPL--3.0--or--later-A2DFAB?style=flat-square&labelColor=111111)

</div>

---

> [!NOTE]
> **README in progress.** A proper README is on its way and will be written when there is time.
> Until then, thanks for your patience.

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

Windows shows SignPath Foundation as the publisher of the signed installer. FrogLock is developed by FrogSpace Studio.

Only the releases of this repository are signed, and only installers built by this repository's
[Release workflow](.github/workflows/release.yml) on GitHub from the tagged source code.

Team roles:

- **Committers and reviewers:** [FrogSpace Studio](https://github.com/ahkagez)
- **Approvers:** [FrogSpace Studio](https://github.com/ahkagez), who approves each signing request

## Privacy

FrogLock does not collect or send usage or error data, and it has no account.

Your library works without a network connection. FrogLock connects to GameBanana for mods, to YouTube for the videos
of a mod, to deadlock-api.com and Steam’s avatar server for statistics, and to GitHub for its own updates. These connections are on by default. You can turn off
each one in **Settings › Privacy and security**:

| What | Where | What is sent |
| --- | --- | --- |
| Browse the GameBanana catalog | `gamebanana.com` | When you open the window, the trending mods and the heroes for Home. After that, what you search for, the filters, the number of each mod page you open and the numbers of your GameBanana mods, to look for new versions |
| Download mods from GameBanana | `gamebanana.com`, `files.gamebanana.com`, `filecacheNN.gamebanana.com` | The number of the mod and of the file you choose to download |
| Request catalog images | `images.gamebanana.com` | The address of each image shown in Home, in Explore and on mod pages |
| Listen to sounds in Explore | `files.gamebanana.com` | The address of the sample of each sound you press Listen on |
| Show YouTube videos on mod pages | `i.ytimg.com`, `www.youtube-nocookie.com` | The address of the cover, when you open the page of a mod that has a video. When you press Play, YouTube’s own player opens inside FrogLock, in a private session that is deleted when you close it. YouTube learns that the app is FrogLock, and its player contacts other Google servers |
| Show statistics | `api.deadlock-api.com` | When you open the window, the list of heroes for Home, with no account. When you open Stats: the numbers of the Steam accounts on this PC that played Deadlock, the players you look up or open, the matches you open and the heroes you look at |
| Request statistics images | `assets-bucket.deadlock-api.com`, `avatars.steamstatic.com` | The address of each hero, item and player picture shown in Home and in Stats |
| Check for FrogLock updates | `github.com`, `release-assets.githubusercontent.com` | FrogLock’s version, when you open its window, when you press Check now and when you update |

FrogLock finds those Steam accounts by the names of their folders and never opens the files inside them. deadlock-api.com is a
community project that is not affiliated with Valve or with FrogLock.

Like any web request, these reach each of those services with your IP address. FrogLock will not transfer any other
information to other networked systems unless you specifically request it.

---

<div align="center">

Made by **FrogSpace Studio** · Licensed under [GPL-3.0-or-later](LICENSE) · See [NOTICE](NOTICE) and [THIRD-PARTY-LICENSES.md](THIRD-PARTY-LICENSES.md)

<sub>FrogLock is not affiliated with or endorsed by Valve. Deadlock is a trademark of Valve Corporation.</sub>

</div>
