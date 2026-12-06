Console Overlay for Playnite

A console-style overlay menu for Playnite. Press the controller's Guide/PS button (or a keyboard shortcut) while you play: the game is paused, a menu appears over it, and you can go back to the game, take a screenshot, check your achievements (Achievement Watcher Next, Playnite Achievements or Steam), leave to Playnite, close the game or power off the PC — all from the couch, with a controller.

> Español: [README.es.md](README.es.md)

[Demo video](https://github.com/user-attachments/assets/c1fa10e1-2e8a-4d91-9ffb-3c2d7784b276)

![Main menu](docs/screenshots/v140_menu.png)
![Achievements](docs/screenshots/v140_achievements.png)
![Achievement detail](docs/screenshots/v140_achievement_detail.png)
![Help for a pending achievement](docs/screenshots/v140_achievement_help.png)
![Video guide inside the menu](docs/screenshots/v140_video_guide.png)
![AI summary](docs/screenshots/v140_ai_summary.png)
![Downloads (Console Update Center)](docs/screenshots/v140_downloads.png)
![Confirmation screen](docs/screenshots/v140_confirm.png)
![Music card](docs/screenshots/music.png)
![Switch to](docs/screenshots/changeto.png)
![Captures gallery](docs/screenshots/captures.png)
![Captures gallery_2](docs/screenshots/captures_2.png)

Features
Opens in-game only, like a console. It does nothing on Playnite's home screen (unless you enable the power menu there).
Pauses the game while the menu is open and mutes only the game's audio. Games with anti-cheat (EasyAntiCheat, BattlEye, Vanguard...) are not paused, so you never lose an online match.
Menu: back to the game · screenshot · save clip · captures and clips gallery · achievements · go to Playnite (the game stays paused) · end game · power menu (suspend / restart / shut down).
Redesigned main menu (1.4.0): a "Now playing" card with the cover, play time and an achievements bar, the last frame of your game as a large thumbnail, and a background that keeps the colours of the game art.
Achievements, console style: metallic trophies (bronze, silver, gold, platinum), All / Unlocked / Pending tabs and a detail card with rarity, unlock date and the screenshot taken when you earned it. Sources: Achievement Watcher Next 3.x (live), Playnite Achievements or Steam's local files; "Automatic" picks whichever has data.
Help for pending achievements: press A on one to search a guide in a full-screen browser window driven with the controller, or, as optional and experimental extras, watch a video guide inside the menu (needs mpv and yt-dlp) or read a short AI summary.
Make it yours: the "Look" settings tab lets you turn rows on or off and reorder them, and choose row style (Minimalist or Cards), row colour (one per row, a single accent or the classic white), text size, list width and reduced motion.
Confirmation screen: shut down, restart, sleep, end game and switch game ask in a centered card that shows the game they affect; "Cancel" is focused by default.
Downloads: with [Console Update Center](https://github.com/galcn10/ConsoleUpdateCenter) installed, the Start button opens its Downloads panel on top of the menu, which stays frozen and blurred behind it.
New-version notice: when a newer version is published, a card offers to download and install it in one press (Playnite still asks before installing). It can be turned off.
Looks native: cover art from your library, live preview (last frame if the game is paused), session timer, clock, and controller battery for several controllers at once (DualSense, DualShock, Xbox, Switch Pro, 8BitDo and other SDL controllers).
Follows your Playnite theme: colors and font are read from the theme you use (or from the game's cover art), and the button icons follow the controller type configured in Playnite's fullscreen settings.
Works with games run as administrator: opens the menu without pausing and can remove the "run as administrator" flag if you ask it to.
Capture programs: it presses the keyboard shortcut of your capture tool (GameHQ, NVIDIA App, Steam, Xbox Game Bar...) and finds the files in the usual folders.
Steam achievements without extra plugins: reads Steam's local files (read-only) and shows progress, rarity and unlock dates; it re-reads them when they change.
Sharp captures: the gallery and viewer keep 4K screenshots crisp.
Music card: shows what is playing (Spotify, SimpMusic, YouTube Music in the browser, VLC...) through Windows' media controls and lets you pause and skip from the controller. No account or network needed.
Smooth: no continuous animations; effects only run on the selected row and during transitions.
15 languages: English, Spanish, French, German, Portuguese, Italian, Russian, Chinese (Simplified), Japanese, plus six beta translations (unreviewed): Polish, Turkish, Korean, Dutch, Ukrainian and Chinese (Traditional). Playnite's language is used by default, then Windows'. Spotted a mistake? Fix it in lang\xx.txt or open an issue.
Requirements
Windows 10 or 11 · Playnite 10. Developed and tested in Fullscreen mode; Desktop mode is untested.
A controller or a keyboard shortcut. The Guide/PS button needs the controller to be visible to Playnite (SDL).
Install
Download ConsoleOverlay_galcn10_x_y_z.pext from the [Releases page](https://github.com/galcn10/ConsoleOverlay/releases).
Double-click it (or drag it onto Playnite). Playnite asks to install and restart.
Open Add-ons → Extensions settings → Console Overlay.
Optional: in-menu clip player (mpv)

Clips can play inside the overlay using mpv, a free video player. It is not included in the plugin. To enable it, download an mpv build for Windows, and copy mpv.exe (with its DLLs, if any) into a folder named mpv inside the plugin folder (%AppData%\Playnite\Extensions\ConsoleOverlay_galcn10\mpv\). Since 1.4.0 you can also pick mpv.exe from the settings ("mpv player"), wherever it is, so it survives plugin updates. Video guides for achievements also need yt-dlp. Without mpv, selecting a clip opens it in the Windows player instead. mpv is GPL licensed and runs as a separate program; see THIRD-PARTY-NOTICES.txt.

Quick start
Controller: press the Guide/PS button (on by default) to open the menu or return to the game. Long press: power menu. If Steam or another program already uses that button, disable its action there, or turn on the alternative in Open the menu: hold Select + Start for 1 s (off by default). A notification explains this the first time.
Keyboard / JoyToKey / Steam Input: default shortcuts are Ctrl+Alt+F10 (menu) and Ctrl+Alt+F11 (end game). Map them to any button.
Capture program: pick yours in Captures and clips so the menu can trigger it.
What the plugin does on your system

Because it controls other programs, here is exactly what it does:

Action	How	Why
Pause / resume the game	NtSuspendProcess / NtResumeProcess on the game's processes	Freeze the game while the menu is open
Mute the game	Windows Core Audio sessions of the game's processes	Silence only the game, not the system
Read the controller	Playnite's own SDL2.dll and read-only HID access for the battery	Guide button and battery level
Send keystrokes	keybd_event for the shortcuts you configure	Trigger your capture program
Register hotkeys	RegisterHotKey (default Ctrl+Alt+F10/F11)	Open the menu / end the game
Move windows	Win32 SetWindowPos, SetForegroundWindow, DWM thumbnails	Show the menu, bring the game back, preview
End the game	Normal close, then force. For elevated games it asks Windows for administrator permission (UAC)	"End game"
Power commands	cmd /c <command> with the commands in settings (default shutdown /r /t 0, shutdown /s /t 0), and the standard suspend call	Restart, shut down, suspend
Remove "run as administrator"	Edits the current user's compatibility flag in HKCU\...\AppCompatFlags\Layers for that game's exe, only if you accept or enable the option	Let the game be paused
Read the player	Windows media controls (read what is playing; send play/pause, next, previous)	Show the music card and control it from the controller
Read achievements	Read-only access to the database of the Playnite Achievements plugin, to Steam's local stats files and to the local bridge of Achievement Watcher Next	Show achievements in the menu
Check for a new version	Reads installer.yaml of this repository on GitHub about once a day; downloads the package only when you press "Download and install"	New-version notice (can be turned off)
Achievement help (optional)	Opens a web search in its own browser window; the video guide searches YouTube through yt-dlp; the AI summary sends the game name, the achievement name and its description to a small service run by the author	Help for pending achievements
Playnite setting	While a game runs, "Guide button focuses Playnite" is limited to "only when no game is running", and restored when the game stops	Playnite would otherwise pop up when you press the button

It does not collect data, needs no account and does not modify game files. The network is used only for what the table lists: the new-version check and, if you use it, the achievement help. Everything it stores lives in the plugin's data folder.

Known limitations
Games in true exclusive fullscreen may show a black preview.
Some games minimize themselves when they lose focus; the plugin brings them back, but behavior varies.
A normal (non-elevated) Playnite cannot pause or close an elevated game: use the plugin's options, run Playnite as administrator, or remove the flag.
Anti-cheat games are never paused by default (setting Don't pause anti-cheat games).
Build from source

Requires the .NET SDK. From this folder:

dotnet build -c Release

The output (bin\Release\) contains ConsoleOverlay.dll, extension.yaml, icon.png, LICENSE and THIRD-PARTY-NOTICES.txt. Pack it with Playnite's Toolbox: Toolbox.exe pack "bin\Release" "out".

License and credits

MIT License — Copyright (c) 2026 galcn10. See LICENSE.

Thanks to the author of GameHQ for the tip that made 4K screenshots sharper.

Support

It is free and always will be. If it is useful to you and you want to say thanks, you can buy me a coffee:

Support me on Ko-fi 

<a href='https://ko-fi.com/P3A629E34D' target='_blank'><img height='36' style='border:0px;height:36px;' src='https://storage.ko-fi.com/cdn/kofi6.png?v=6' border='0' alt='Buy Me a Coffee at ko-fi.com' /></a>

Third-party components and notices are in THIRD-PARTY-NOTICES.txt: Lucide / Feather icons and PlayniteNextOverlay (the read-only queries for the Playnite Achievements database).

Trademarks

"PlayStation" and "DualSense" are trademarks of Sony Interactive Entertainment; "Xbox" is a trademark of Microsoft; "Steam" is a trademark of Valve; "Nintendo" and "Switch" are trademarks of Nintendo; GameHQ, NVIDIA and the other names are trademarks of their owners. They are mentioned only to say which hardware and programs are compatible. This project is not affiliated with, endorsed by or sponsored by any of them. It does not use their logos or artwork.

Requires the .NET SDK. From this folder:

```
dotnet build -c Release
```

The output (`bin\Release\`) contains `ConsoleOverlay.dll`, `extension.yaml`, `icon.png`, `LICENSE` and `THIRD-PARTY-NOTICES.txt`. Pack it with Playnite's Toolbox: `Toolbox.exe pack "bin\Release" "out"`.

## Support

Console Overlay is free and open source. If you enjoy it, you can support the project on [Ko-fi](https://ko-fi.com/galcn10). Bug reports and ideas in [Issues](https://github.com/galcn10/ConsoleOverlay/issues) are just as welcome.

## License and credits

MIT License — Copyright (c) 2026 galcn10. See [LICENSE](LICENSE).

Third-party components and notices are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt): [Lucide](https://lucide.dev) / Feather icons, [PlayniteNextOverlay](https://github.com/AleksejSg/PlayniteNextOverlay) (the read-only queries for the Playnite Achievements database), and the Inter and Nunito fonts (SIL Open Font License).

## Trademarks

"PlayStation" and "DualSense" are trademarks of Sony Interactive Entertainment; "Xbox" is a trademark of Microsoft; "Steam" is a trademark of Valve; "Nintendo" and "Switch" are trademarks of Nintendo; GameHQ, NVIDIA and the other names are trademarks of their owners. They are mentioned only to say which hardware and programs are compatible. This project is not affiliated with, endorsed by or sponsored by any of them. It does not use their logos or artwork.
