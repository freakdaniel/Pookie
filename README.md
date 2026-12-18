<p align="center">
  <img src="src/Pookie.App/Assets/Branding/app-icon-128.png" width="96" height="96" alt="Pookie app icon">
</p>

<h1 align="center">Pookie</h1>

<p align="center">An independent SoundCloud desktop client for Windows, Linux and macOS</p>

<p align="center">
  <a href="https://github.com/freakdaniel/Pookie/releases">Download Pookie</a> ·
  <a href="#build-from-source">Build from source</a> ·
  <a href="https://github.com/freakdaniel/Pookie/issues">Report an issue</a>
</p>

## Inside the player

| Feature | Description |
| --- | --- |
| **Native App** | Pookie runs as a native desktop app on Windows, Linux and macOS. Pause playback or skip a track from your system’s media controls while you work in another app |
| **Discovery** | Browse your feed and personal mixes. Search for tracks, people and playlists, or look up a lyric with [lrc.red](https://lrc.red) |
| **Playback** | Seek along the waveform, read timed comments and manage the queue. Open synced lyrics when a track has them |
| **Library** | Revisit your likes and listening history, edit playlists and change their covers |
| **Chats** | Share tracks and playlists in your SoundCloud conversations. With other Pookie users, you can send photos, videos and voice messages, reply to a specific message or react with an emoji. Search the conversation to find a track someone sent you |

### Regional playback

When fresh SoundCloud metadata indicates a regional block or a preview,
Pookie can ask anonymous proxy servers for a full stream. Listening still
requires a playable stream and any required license. A proxy may see the
destination host. The anonymous client uses HTTPS without your SoundCloud
cookies or account token. Playback traffic stays on the regular connection.

Automatic selection gives a recently successful exit a short head start.
The cache retains a timestamp and a fingerprint of the last verified proxy
for ten minutes. It contains no track history or stream URLs. After a
restart, Pookie only considers the saved exit if it appears in the current
catalog. Set `POOKIE_REGIONAL_PROXY=off` to disable these proxies or set
it to a trusted HTTP, HTTPS or SOCKS5 proxy URI to use that one exclusively.

### Fullscreen Canvas

When a public track starts playing, Pookie begins looking for a video
background even if the player is still compact. It looks up the track's
ISRC on ReccoBeats and can check Wallstream for other editions with the same code.
Without an ISRC it searches Wallstream by artist and title, checks the credits,
version and duration, and can look up the matched ISRC on ReccoBeats.
Pookie sends up to three distinct matching Spotify IDs to the unofficial AuraMusic Canvas
service and loads the silent MP4 from Spotify's CDN.

If Spotify supplies no usable clip, Pookie sends the public artist and title
to Yandex Music's anonymous track search. It checks the recording's credits,
version, duration and any available ISRC before following a track's
`backgroundVideoUri` to Yandex's video CDN. If a VPN or the current network
puts the listener outside [Yandex's supported regions](https://yandex.ru/support/music/ru/registration-and-login)
and search returns HTTP 451, Pookie retries the public search over HTTPS
through its regional proxy pool. The video
itself loads over the usual connection. Public proxies can be unreliable.
Set `POOKIE_REGIONAL_PROXY` to a trusted HTTP, HTTPS or SOCKS5 proxy URI to
choose a fixed exit, or to `off` to disable regional proxies for both Yandex
and SoundCloud. A network address change clears a regional refusal without
clearing rate limits or a server's explicit retry delay.

If neither service returns a clip, including when Yandex refuses the
lookup, Pookie searches the iTunes catalog by artist and title. For a
matching recording it checks up to two editions for Apple Music album
motion artwork. It selects a small H.264 rendition of the published
animation and loads a single MP4 from Apple's CDN. Several tracks on the
same album may share that animation. Music video previews are excluded.

These requests use no account cookies or authorization headers. Pookie
keeps only the current track's clip in memory and pauses the decoder after
the first frame while the player is compact. Changing tracks cancels the
previous download. Opening the player uses any download already in progress.
If the video arrives later, the usual background fades into the darkened,
blurred loop. The album cover and controls stay in place. Tracks without
a matching video keep their usual background.

## Download and run

Choose a package from the [Releases page](https://github.com/freakdaniel/Pookie/releases). Each download includes the .NET runtime. The commands below use version `0.0.1` as an example.

| Platform | Download | Install or run |
| --- | --- | --- |
| Debian / Ubuntu x64 | `.deb` | `sudo apt install ./Pookie-x.x.x-linux-x64.deb` |
| Fedora x64 | `.rpm` | `sudo dnf install ./Pookie-0.0.1-linux-x64.rpm` |
| Linux x64, standalone | `.AppImage` | `chmod +x Pookie-0.0.1-linux-x64.AppImage`, then `./Pookie-0.0.1-linux-x64.AppImage` |
| Linux x64, Flatpak | `.flatpak` | `flatpak install --user ./Pookie-0.0.1-linux-x64.flatpak`, then `flatpak run io.github.freakdaniel.Pookie` |
| Windows x64, installer | `win-x64.msi` | Open the installer, then launch Pookie from the Start menu |
| Windows x64, portable | `win-x64-portable.zip` | Extract the whole ZIP to a writable folder and open `win-x64/Pookie.exe` |
| macOS on Apple silicon | `osx-arm64.dmg` | Open the disk image and drag Pookie into Applications |
| macOS on Intel | `osx-x64.dmg` | Open the disk image and drag Pookie into Applications |

## Build from source

Pookie is written in C# with .NET 10 and MewUI. Install Git and the .NET 10 SDK. Restore downloads MewUI 0.23.0 from NuGet. The build [patches private copies](tools/mewui-patch/README.md) of the assemblies used by Pookie.

```sh
git clone https://github.com/freakdaniel/Pookie.git
cd Pookie
```

On Linux x64, first download the `libvlc-linux-x64` artifact from a successful **Build and package** run and extract its contents into `artifacts/libvlc-runtime/`. The build checks the archive and bundles libVLC with the player. [Linux runtime instructions](tools/libvlc-linux/README.md)

```sh
dotnet run --project src/Pookie.App
```

To run the .NET and JavaScript test suites, install Node.js 22 or newer and run `npm test`

## License

Pookie’s code is distributed under the BSD 3-Clause license. Bundled artwork, fonts and libraries have their own terms and credits. [License](LICENSE) · [Third-party notices](licenses/) · [Asset attributions](REUSE.toml)
