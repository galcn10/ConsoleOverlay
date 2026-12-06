# Changelog

## 1.4.0

- Fixed: with a game running in exclusive full screen at a lower resolution than the desktop (for example 1080p on a 4K TV), opening «Downloads» from the menu showed the blurred menu only in the top-left corner and Playnite behind the rest. The backdrop now follows the current screen size.
- Fixed: opening or closing «Downloads» (Console Update Center) from the menu briefly showed the game; the transition now shows a still image of the menu (with the live game thumbnail in its place), and the menu comes back without the fade-in, so the return is seamless.
- «Switch to» panel: pressing left from «End game» now selects the first poster (the most recently played) and right from the last poster goes back to the list; smaller game title; smoother selection animation (soft bounce, white halo on the chosen poster, the others dimmed, title fades in).
- Achievement help reworked so it is reliable and controller-only:
  - **Video guide inside the menu**: the video now plays in the help panel itself with the embedded mpv (the one used for clips), not in a separate mpv window that had to fight the paused game for the screen. X enlarges it to almost full screen and back; A pauses, left/right skip 10 s, up/down switch between the (up to three) results, LB/RB jump chapters, RT/LT change the volume, B closes. While it loads you see the video thumbnail; if a video cannot be played the panel says so and you can try another result. mpv writes `mpv-guide.log` in the plugin data folder.
  - Fixed: the video guide never opened (mpv quit at once with code 1 because of a command-line option that many mpv builds do not have).
  - Video search: two wordings are searched at the same time (faster) and only videos whose title names the game are accepted, so guides of another game of the same series are no longer offered; if there is no video for that achievement, a general achievement guide of the game is offered.
  - **Browser**: the Playnite built-in browser stayed black, so the search now opens full screen in its own Edge or Chrome window (app mode, separate profile: none of your tabs or sessions; B closes it completely). The setting is now «Own window (Edge or Chrome)» / «PC browser». The search engine is DuckDuckGo (no consent wall on a clean profile).
  - **Controller as mouse** while the browser is in front: left stick moves the pointer, A clicks, right stick or D-pad up/down scroll, LB/RB go back/forward, B closes.
  - Fixed: with «PC browser» and a browser path, the menu came back at once when the browser was already open (its launcher process exits with code 0).
  - Help panel redrawn like the mock-up: on the right of the list (which stays visible), pill buttons with icons, and a line that explains how the focused option is handled.
- Achievement help in your language: the browser search now uses the menu language («guía logro» instead of «achievement guide»), and the video guide asks YouTube for subtitles in the menu language (including auto-translated ones). They are shown when the video is in another language and Y turns them on or off.
- With the help panel or the video open, the cover column of the achievements screen is hidden (the trophy counts showed under the panel).
- Language review of the achievement help (all 15 languages): the browser search also sets the search region for the menu language; the AI summary now receives a proper language code for Chinese (zh-CN / zh-TW instead of the internal «zht»); videos in languages with another script (Russian, Ukrainian, Chinese, Japanese, Korean) are accepted when they name the achievement even if the game title is written differently, and achievement names without spaces (Chinese, Japanese, Korean) are matched as a whole; two ambiguous words («come», «hoe») no longer count as Italian/Dutch.
- Main menu, left column: the game thumbnail is now as wide as the «Now playing» card (with its caption underneath) whenever nothing sits below it; when the music card or the «Switch to» panel appears it shrinks back with a smooth animation (280 ms, eased), and grows again when they leave. With reduced motion or animations off it just changes size. The game title is kept on one line (the font shrinks if needed; only very long titles use two lines) and the list starts level with the card.
- Same glass everywhere: the achievement help panel and the video panel now use the same translucent background and edge as the «Now playing» card and the rows (they were a dark opaque blue); unselected options inside a panel are a shade darker so they stand out.
- Music card: the player logo in the corner fades out in a circle, so the straight edge of square icons (Spotify's green tile) no longer shows as a band.
- Better aim for the achievement help: the achievement name is searched as an exact phrase (in quotes) in the browser and in two of the video searches; the internal name of the achievement (often its English name, e.g. «DIALOG_SKIPPER») is used for one more search and to recognise the right video when the game is translated; titles that mention achievements or trophies rank higher, and videos that do not look like a guide at all (they only share words with the achievement name) are pushed down.
- Opening and closing the browser (or an external player) no longer shows the Playnite screen for a moment: the curtain with the frozen game image stays behind the external window instead of being removed.
- Background like a console home screen: the game art is only slightly blurred and keeps most of its colour, under a dark veil that is denser behind the cards and the list and lighter in the middle; the accent colour (theme or game) only gives a hint of colour to the glass and the texts (it used to tint everything, so warm themes turned the menu brown).
- Fixed: the menu could stay as a blank white window when opened while the game was still loading («not responding»); the focus change no longer attaches to a window that does not respond.
- Help browser and external players now open on top of the menu, console-style: the menu stays on screen (it never hides) until the browser covers the whole screen and has painted, then sits right behind it; closing the browser reveals the menu directly. The curtain with the game image is never raised in between, so neither the game nor Playnite flashes when opening or closing.
- Video search: fixed a background error (reading yt-dlp's error output after the process was closed).
- Fixed: after coming back from Downloads (or Playnite) the game thumbnail could show black for a moment and then switch to «Last screenshot». When the game is paused, the menu now copies what is on screen once (at the moment the button is pressed, before any plugin window appears, and off the UI thread) and the thumbnail shows that copy for as long as the game stays paused, labelled «Last frame»: no black flash, no reload, no switch to «Last screenshot». Games whose image cannot be copied (it comes out black) still use the live Windows thumbnail.
- Coming back from Downloads is now seamless: the menu is drawn fully (no fade, no row entrance animation, thumbnail and battery already in place) before it replaces its still image.
- Fixed: on the focused row of the achievements list, the percentage, the icon and the trophy of a pending achievement were almost invisible (light on white). They now use darker tones.
- New row colour **“White (classic)”** (Look tab): the focused row is a white card with dark text, as in the first versions, while each icon keeps its own colour. Together with the “Cards” row style it brings back the original button look (requested in issue #3).
- **New confirmation screen**: questions (shut down, restart, sleep, end game, switch game) now appear in a centered glass card with the action icon, the question as the title, its consequence below, the affected game, and two side-by-side buttons — «Cancel» (focused by default) and the action in red.
- **Downloads opens over the menu**: the Console Update Center panel now appears on top of the overlay, which stays frozen and blurred behind it; closing it brings the menu back exactly as it was (the cursor stays on the row it was on when Downloads was opened with Start).
- **Downloads with the Start button**: with Console Update Center installed, Start (≡ / Options / +) opens Downloads from the main menu, with its hint in the footer. The «Downloads» row only appears when something is downloading, an update is pending or one has just finished («Always show Downloads» stays off by default). Without Console Update Center nothing changes: no row, no hint, Start does nothing.
- Opening the help browser or an external player: the menu stays on screen until the new window has painted, and on closing the menu comes back first, so neither Playnite nor the frozen game image flashes in between.
- Video guides: unboxings, trailers, reviews, reactions, live streams and soundtracks are discarded, and a result has to look like a guide (or talk about achievements/trophies); if none does, the panel says no guide was found instead of playing an unrelated video.
- Main menu: the «Last frame» caption no longer disappears after coming back from Achievements or Captures.
- Pending achievements show their trophy grade again (bronze, silver, gold, platinum), dimmed; only secret ones use the grey cup.
- Achievements tabs (All / Unlocked / Pending) are now pills, the active one highlighted like the focused row.
- Captures screen header matches Achievements: a large «Captures» title with the count next to it; the game name goes underneath.
- Video guide: the «Chapter» hint only appears when the video has chapters, and «Subtitles» only when the video is not in the menu language; the selected result shows its title on up to two lines.
- Long texts in the help panel (the AI summary) sit on a darker inset so they stay readable on any game background. If the text does not fit, it scrolls with the right stick (or the triggers); a small hint and a fade at the bottom show there is more.
- Consistent bottom bar: the button hints are now at the bottom right on every screen (main menu, achievements, gallery, video guide); the gallery counter («1 / 12») moved to the left. The audio output at the bottom left is now discreet: a speaker icon and the short device name («LG TV» instead of «3 - LG TV (AMD High Definition Audio Device)»).
- Captures from shared folders: capture programs put several games in the same folder (AMD's «unknown» when it does not recognise the game, «Playnite» or «Desktop» when the menu or the desktop is in front). Those folders are no longer given whole to one game: only the files saved while that game was open are shown (the plugin now records each play session in `sessions.txt`). This fixes captures of other games appearing in a game's gallery, and makes AMD captures of unrecognised games show up. Work folders (`replay_cache`, `thumb_cache`) are never shown or remembered. Sessions are recorded from this version on, so older files in shared folders are not attributed.
- Game switch: Playnite stays muted during the whole switch, so the theme's music no longer plays for a moment between the two games.
- Video guide: the panel height fits its content and the button hints use the same pills as the rest of the menu.
- Video guides in the menu language first: one more search with the word for «guide» in that language runs alongside the others, and videos whose title looks like that language rank ahead; English ones remain as fallback.
- New metallic trophies (bronze, silver, gold, platinum and a dark one for pending achievements): a slim chrome-finish cup with fine handles, an engraved band and a black stone base with a plate. They are images shipped in the `trophies` folder of the extension (own design); if a file is missing, the drawn cup is used. The count per type moved under the cover (it overlapped the tabs), and the screen title is now large with the «9 / 29» count next to it.
- Achievements screen closer to the mock-up: list on the left (800 px, lower rows, 7 visible instead of 6) and cover/progress on the right.
- Main menu: the header (controller, downloads, clock) no longer overlaps the first row; the «Switch to» panel is entered with **left** from «End game» (it is on the left now) and the arrows in the texts point left.
- Fixed: the audio output device was never shown at the bottom left (Playnite is a 32-bit process and the registry key was read from the wrong view). It now reads like Windows shows it, e.g. «Speakers (NVIDIA High Definition Audio)».
- «Now playing» card: a blue «Story ~X %» bar (play time against the main-story time from the HowLongToBeat plugin). It only appears if that plugin is installed and has main-story times for the game.
- Main menu layout redesigned to match the 1.4.0 mock-up: a «Now playing» card (cover, title, play time and a gold achievements bar) and the «Switch to» panel / music card in a left column with the live thumbnail between them, the list on the right, audio device bottom-left and button hints bottom-right. The list widths changed (narrow is now 734 px).
- Achievement help: if the first YouTube search returns nothing, other wordings are tried; mpv gets up to 30 s to open its window (it has to resolve the videos first) and its errors are logged; the yt-dlp setting now has a Browse… button and shows right away whether it was found.
- Fixes from the 1.3.6.x betas now also in 1.4.0: after choosing the running game in Playnite's library with A, the game is resumed only once A is released (1.3.6.4); screenshot / record / clip shortcuts from the menu wait 0.9 s after the game has the focus so the Xbox Game Bar does not open its panel instead of capturing, and the log shows the window in front one second later (1.3.6.5).
- Fixed a menu loop: some controllers (or programs that re-send the Guide button, like GameHQ) produce several Guide presses within half a second, so the menu closed as soon as it opened and opened again. Repeated Guide presses within 700 ms of an attended one are now ignored.
- Softer, more console-like navigation sounds: move, accept and back are now short glass-like notes with a smooth attack and a faint echo (no sharp click). The menu-open sound loses its noisy "whoosh" and its long tail, which sounded like a hum.
- Achievement detail: smaller icon and title, and it only opens when the achievement has a screenshot; otherwise A does nothing.
- Returning to the game after a long pause: when the game window is "not responding" (a Unity game after a minute suspended), the overlay now keeps trying for up to 8 s instead of 3 s before giving up.
- Opening a game from Playnite while another one is still open now asks, like a console: "«X» is still open. Close it and open «Y»?". Yes closes the old game and starts the new one; No cancels and leaves the old game as it was, so you no longer play both at once with the same controller. New switch "Ask before opening another game" (on by default). When a game is closed and another is still running, the overlay now switches to that one.
- The "clip not saved" notice no longer blames the Xbox Game Bar when another capture program is selected: it suggests checking that the program is open, that the shortcut matches and that no other program (e.g. the graphics card's) uses the same keys.
- Achievement detail panel: pressing A on an achievement opens a console-style card with a large icon in the trophy colour, name, description, rarity, unlock date and progress; up/down browse achievements, B closes. If Playnite Achievements saved a screenshot of the moment, it springs out of the icon below the text (the plugin only reads it; it looks in the capture folder from its settings and in its data folder, and logs what it found).
- Optional "Notice when unlocking an achievement" (off by default, needs Achievement Watcher Next): a gold pill with the trophy icon, its name and a new trophy chime appears over the game when you earn an achievement. Not shown while the menu is open (the achievement is highlighted in the list instead).
- Discreet notices over the game (top centre, no focus, click-through) when a recording starts or stops, a clip is saved or a screenshot is taken, or when nothing was detected. New switch "Notices when recording and capturing" (on by default). The menu row becomes "Stop recording" while a recording started from the overlay is active.
- Controller shortcuts for captures: Settings > Captures and clips now has one list per action ("Controller: save clip / record video / take screenshot") to choose Select + RB, LB, X or Y (hold 0.7 s), or none. The action runs without opening the menu or pausing the game, so the Game Bar keeps what just happened and recording starts sooner. The old "Select + RB" switch becomes "Save clip = Select + RB" automatically.
- With the Xbox Game Bar recorder, the "Save clip" row in the menu now says that, from the menu, the clip only contains what was recorded since you returned to the game (the Game Bar restarts its recording when the game loses focus), and points to your controller shortcut when one is set.
- mpv: the extension now also looks for mpv in its data folder (it survives updates, unlike the extension folder). New "Add mpv…" button in Settings copies the mpv folder there.
- "Go to Playnite": pressing A on the running game in Playnite (Resume) now resumes the game at that moment so Playnite does not freeze (if the game does not come to the front, it is paused again). The unresponsive-Playnite safety net now acts after 1.5 s (was 4 s).
- Screenshot / clip / record from the menu send their shortcut as soon as the game has the focus (was a fixed 0.9 s wait).
- New achievements source: **Achievement Watcher Next (AW Next 3.x)**. New "Achievements" tab in Settings with "Achievements source" = Automatic (default) / Achievement Watcher Next / Playnite Achievements / None, port (8082 by default), optional password and a status line ("Connected to AW Next" / "Not detected" / "Using Playnite Achievements").
  - Automatic: if AW Next is open and knows the game, its achievements are used; otherwise Playnite Achievements; if neither has data, the Achievements row is hidden, as before.
  - The connection (local WebSocket, 127.0.0.1) runs in the background with growing retries (5 s to 60 s) and a 5 s answer limit; opening the menu never waits for it and no errors are shown.
  - Live: when AW Next reports an unlock or progress for the running game, the list is read again; with the Achievements screen open, it refreshes and the cursor moves to the new achievement (gold highlight). Test notifications are ignored. Console Overlay shows no unlock notices of its own (AW Next does).
  - Hidden achievements stay blurred and without text until unlocked. Icons stored on the PC are downloaded once into the plugin's data folder.
  - Diagnostic mode logs the connection, each request, the found/not found result and the source used for every game.
  - Requires AW Next 3.x (Achievement Watcher 2.x does not work). If Playnite Achievements has unlock notifications on, turn them off there to avoid duplicate notices.
  - All new texts are translated into the 15 languages.
- New setting "mpv player" (Settings > Captures and clips): pick mpv.exe with a Browse button. If left empty, mpv is looked for in the extension folder (mpv\mpv.exe or next to the dll), in the PATH and in the usual places (Program Files, winget, Scoop, Chocolatey). A status line says whether it was found. No more copying mpv.exe by hand into the extension folder.
- **New-version notice with direct download** (setting "Notify about new versions", Advanced, on by default): checks the project's installer.yaml on GitHub shortly after Playnite starts and then once a day. If a newer version exists, a centered card (controller, keyboard or mouse) shows the new and installed versions and a short list of changes, with **Download and install** / **Later** / **Skip this version**. The .pext is downloaded to a temporary folder with a progress bar, checked (valid zip, same extension Id, announced version) and opened with Playnite, which shows its own install window — nothing is installed without that confirmation. The notice never appears inside a game or with the overlay menu open (it waits until you are back in Playnite), and stays silent when there is no network. If the download fails, the card offers to open the release page on GitHub. It sends none of your data.
- **New default look of the menu (applies to everyone, can be changed in Settings > Appearance):** "Minimalist" rows (only the focused row has the highlight pill), a narrower list and the description of the focused row shown by default. The old look is one click away: Row style = Cards, List width = Normal, Description on the focused row = off.
- New "Appearance" tab in Settings:
  - **Menu rows**: turn each row on or off and reorder it with the arrows ("Back to game" and "Power" cannot be hidden). Order and visibility are stored as a list of identifiers, so a row added by a future version appears at the end without undoing your order. Profiles: Full / Minimal / Custom (editing the rows switches to Custom).
  - **Row color**: one color per row (as before) or a single accent (blue, violet, green, orange, pink, teal, gray) for the highlight and the icons. "End game" is always red.
  - **Text size**: Normal / Large / Extra large (the menu scales itself down if the rows do not fit).
  - **List width**: Narrow (default) / Normal (the previous width) / Wide.
  - **Description on the focused row** (the row grows a little), **separators between groups** (game / information / system) and **Reduced motion** (only soft fades: no sliding, zoom or parallax).
- Menu animations: a single glass pill slides between rows, the focused row grows 3 %, rows enter one after another (24 ms apart, 18 px slide) and a new screen slides in from the right. They follow the existing "Menu animations" switch.
- The cursor wraps around at both ends of the list (it already did) and the list now keeps a free margin above the button hints at the bottom.
- Downloads (Console Update Center): an informational pill at the top right shows what is downloading, and the "Downloads" row only appears when something is downloading or pending.
- Gallery: you can now delete a screenshot or a clip (Y on the controller, Delete on the keyboard, also while viewing it). It asks for confirmation (the default choice is Cancel) and sends the file to the Recycle Bin.
- Includes everything fixed in 1.3.6.2.
- Fixed: the game could stay muted after closing the menu if the audio output changed while the menu was open (TV turned off, another output selected). The game is now muted and unmuted on every active audio output, not only the default one.
- The achievements progress bar is now gold.
- After returning to the game, the unmute is repeated a few times (1.5, 4 and 8 s), in case the audio output was disconnected while paused.
- Removed the moving light spot behind the list, and the light sweep around the selected row is shorter (0.65 s).
- The shadow under the selected row no longer fades in and out (it appears and disappears at once), which makes moving through the list lighter.
- New menu-opening sound: softer and more modern (a rising breath of air, two glass-like notes and a short echo).
- Menu sounds: the sound helper is now warmed up with a silent clip before it reports ready, so the first sounds after starting Playnite are no longer late.
- Opening the menu: when the game is slow to give up the focus (some fullscreen Unity games), the overlay now waits up to 2.5 s and retries once instead of failing and needing a second press.
- New setting "Always show Downloads": keeps the Downloads row in the menu even when nothing is downloading, to open Console Update Center at any time (needs Console Update Center). Off by default.
- A new clip is only recognised when the new file is a video (a Win+PrtScn screenshot is no longer taken for the clip).
- Achievement help (new): selecting an achievement you have not earned opens a panel with up to three options, all optional. "Watch video guide" (experimental, off by default; needs mpv and yt-dlp) searches for a guide, scores the results by title/duration and plays the best three full screen with mpv, ad-free. "Search for a guide in the browser" opens a web search. "Quick AI summary" (off by default) sends only the game name, the achievement name and its description to an AI service (address configurable) and shows a few guidance steps. Secret achievements are not offered help.
- New label "NOW PLAYING" above the game title in the menu.
- Main menu: the left column now shows the game's achievements bar (earned / total), and the footer shows the current audio output device.
- The "Switch to" panel is now also visible whenever no music is playing (before, only when "End game" was selected).
- Achievement help search now opens in Playnite's built-in browser window by default (closed completely with B or Guide); a setting lets you use your PC browser instead (optionally a specific browser path).
- Browser for the help search: Playnite's window now grows in with a short animation; with the PC browser, B minimizes it (so it does not sit behind Playnite) and Y closes the search tab (Ctrl+W).
- With the browser (or the external player) in front, the B button returns to the menu, like the Guide button. The browser is left open; the player is closed. If the browser is the only help option enabled, A on a pending achievement opens the search directly, with no panel.
- The achievement help panel sits to the right of the cover (the list stays behind it), with the rarity of the achievement and tags on the experimental/optional options.

## 1.3.6.2 (beta)

- Fixed: "Go to Playnite" could show a black screen in Fullscreen mode. The Playnite window is now made visible before it is brought to the front.
- Fixed: after "Go to Playnite", launching the running game from Playnite's library froze Playnite until the game was killed (the game is paused and cannot answer). If Playnite stops responding for 4 seconds while the game is paused, the game is now resumed and brought back to the front automatically.
- New (off by default): "Save clip: Select + RB (hold 0.7 s)" in Settings > Captures and clips. It sends the "Save clip" shortcut without opening the menu or pausing the game, so the Game Bar still has the footage of what just happened. A clip saved from the menu only contains what was recorded since the game was resumed, and the Game Bar may not save it at all.
- With Diagnostic mode on, the log now records how long a clip took to appear and its real duration.
- Fixed: closing the game with the X of the Alt+Tab switcher while the menu was open did nothing. The game is now resumed while the switcher is shown, and paused again if you go back to the menu.
- Fixed: the capture program selector (Settings > Captures and clips) showed "Ninguno" and "Personalizado" in Spanish in every language. Both are now translated. The saved value does not change.
- Fixed wording in Portuguese ("Pesquisar definições…").
- With Diagnostic mode on, the log now lists every text that is shown untranslated in the current language ("Falta traducción [xx]: …").

## 1.3.6

- Fixed: closing the game with the window's X while the menu was open did nothing, because the game is paused. Switching (Alt+Tab) to the game's own window now resumes it and closes the menu.
- The "Close the game: Start + LB (hold 1.5 s)" shortcut now also works with the menu open. It closes the game without confirmation and without the menu flickering, and LB no longer skips a music track while you hold it.
- Fixed: after closing the game from a paused state, the "could not bring the game to the front" notice no longer appears when the game is simply closing.
- New setting "Remember the last menu position" (off by default): the cursor opens on the row where you left it, however you closed the menu (A, B or the Guide button). It resets when a new game starts.
- Fixed: when a clip is opened in the system video player (no mpv installed), the menu no longer stays on top of it. The menu hides, the player comes to the front, and when you close it (or press Guide) the menu returns to the gallery.
- Renamed "Start/stop recording" to "Record video": Xbox Game Bar stops recording when the game is paused, so the second press started a new recording instead of stopping it.
- New notice when the Game Bar does not save a clip within 10 seconds ("Record what happened" is probably off), or when the game runs as administrator and the shortcut keys cannot reach it.
- Fixed: several settings texts (Menu animations, Menu sounds, Sound volume, Controller vibration, Start + LB) were shown in Spanish in every language. They are now translated in all 15 languages.
- Extra diagnostic logging for the "Go to Playnite" action (state of the Playnite window).

## 1.3.5

- Fixed: several texts were shown in Spanish in every language (the achievement tabs All / Unlocked / Locked, the "0 of 46" summary, the "Very rare" label, the descriptions under some menu rows and the "no audio track" message). They are now translated in all 15 languages.
- New "Start/stop recording" row in the menu, with its own shortcut setting (Settings > Screenshots & clips > Record video). The presets fill it in: Win+Alt+R for Xbox Game Bar and Alt+F9 for NVIDIA App; leave it empty to hide the row.
- Fixed: with the menu open, Alt+Tab (or clicking another window) could not bring another app to the front because the menu and its dark curtain stayed on top. They now step back when you switch to another window and come back when you return to the menu.
- Fixed: the same achievement could appear twice, once per language, when the achievements database stored both. Exact pairs (same icon, state, unlock date and percentage) are merged into one.

## 1.3.4

- New integration with **Console Update Center** (optional; nothing changes if it is not installed). It is found by its Id and used through its integration API (version 1), without referencing its dll.
  - New "Downloads" row in the menu: shows the download in progress ("Downloading <game> · 45 % · 3 min"), the number of pending updates, or a notice when the current game has an update pending or on hold. Selecting it opens the Console Update Center panel for the current game.
  - Closing the panel (B or Guide) returns to the overlay menu, with the cursor on "Downloads", instead of leaving you on the Playnite hub.
  - Updates that finish while you play appear in the menu as "Update completed · <game> · Ready to play" until you dismiss them.
  - While the Console Update Center panel is open the overlay ignores the controller completely.
  - Guide button split: inside a game and when returning to a game from Playnite it belongs to Console Overlay; over a game cover without a running game it belongs to Console Update Center (the optional "power menu outside a game" only opens with a long press when it is installed).
- The new texts are translated into all 15 languages.

## 1.3.3

- Fixed (Desktop mode): if Playnite is set to minimize to the system tray (or the taskbar) when a game starts, it now stays that way after the game closes or after you use the overlay, instead of popping up in the taskbar.

## 1.3.2

- Returning to a game that shows "Not responding" (it often happens right after resuming it): the plugin now retries for up to 3 seconds before giving up, instead of leaving you on Playnite.
- Safety net: errors that nothing else catches (background threads and tasks) are now written to the log instead of going unnoticed. It only logs; it does not change how Playnite behaves.
- New optional "Diagnostic mode" (Advanced): logs how long the menu takes to show, the gallery list to load and the return to the game. Handy to report slowness.
- New "Hidden players" box (Menu): hide the music players you never use from "Open music".
- Fixed: the gallery of a game could show captures of other games from the same series (e.g. "SILENT HILL: Townfall" showing "SILENT HILL f" captures). The short name before ":" is no longer used when another game in your library starts with it.
- Shutting down or restarting from the menu now shows a stable dark "Shutting down…" screen while the game closes, instead of flashing Playnite for a moment. If the computer has not shut down after 30 seconds (e.g. a custom script failed) the screen is removed.
- "End game" now shows a dark "Closing <game>…" screen with the cover while the game closes and Playnite redraws, instead of the frozen last frame; it fades out once Playnite is stable.
- Fixed: the controller button used to close the menu (e.g. B) could also reach the game. The game is now resumed only after all controller buttons are released.
- When a screenshot is requested from the menu and no new file shows up within 10 seconds, a Playnite notification points to the capture program, shortcut and folder settings.
- The new settings are translated into all 15 languages (the six beta ones are still unreviewed).

## 1.3.1

- Achievements for Steam games are completed from Steam's own local stats files (read-only, no network): unlocks and progress counters show up when you open the menu as soon as the game reports them to Steam, instead of waiting for Playnite Achievements to refresh.
- Achievement names and descriptions use Steam's translation for the plugin's language when available.
- Achievements are read again whenever the data changes, so the menu no longer shows an old state within the same session.
- The controller battery always shows in its coloured glass pill (with its number), also with a single controller.
- Menu layout: bigger game preview placed higher, "Switch to" in its own glass card with more room between covers, and a lighter secondary text colour tinted with the theme.
- Fixed: after leaving Achievements the cursor could jump to another row when the mouse pointer was resting over the menu; accepting in Achievements no longer plays a sound; the Achievements header (tabs and counters) stays in place when a filter shows fewer items; the Windows Media Player shows its proper name in the player list; the menu no longer flickers out for a moment when the music player opens or closes (it is kept in front while the player takes the focus); the capture counter in the gallery is aligned with the rest of the layout.
- Sharper screenshots on 4K displays: the viewer shows the original resolution (up to 3840 px wide) and gallery thumbnails are decoded at 720 px. Thanks to the GameHQ author for pointing this out.
- Six new languages (beta, machine-translated and not yet reviewed by native speakers): Polish, Turkish, Korean, Dutch, Ukrainian and Traditional Chinese. They are marked "(beta)" in the language list, and Steam achievement texts follow the same language. Corrections are welcome (a lang\xx.txt file or a GitHub issue).
- Note: many games only report counters (e.g. "break 666 objects") to Steam when you save or quit, so those can still lag behind what you see in-game.

## 1.3.0

(Includes everything prepared as 1.2.1, which was never released on its own.)

**New**
- Settings redesigned: tabs on top, switches with a short help line under each option, and a search box.
- "Switch to": with "End game" selected in the menu, press right to see your last 3 played games under the preview. Pick one and the current game closes and the new one opens behind a transition screen (no desktop or Playnite flashing in between). Optional ("Switch games from the menu" in the Menu tab).
- Music card: shows what is playing (Spotify, SimpMusic, YouTube Music in the browser, VLC...) through Windows' media controls. Accept pauses, left/right change track, L2/R2 or the right stick change the volume (the bar appears only while you touch it), Y toggles shuffle and R3 cycles repeat (when the player supports it). The card takes the colour and icon of the player.
- Music: when nothing is playing, the row becomes "Open music" and launches your player (Spotify by default if installed; add more in "Players to open", one per line as `Name|path`). It opens minimized and you stay in the game. A player can also be closed from the menu.
- Achievements: trophy by rarity on every row (bronze, silver, gold, platinum), trophy counters in the header, progress bar for partial ones, gold highlight for unlocked, and a platinum trophy on the main menu row when you have them all.
- New setting "Pause the game when the menu opens" (on by default), "No pausar" / "NoPause" tag per game.
- Skip the overlay per game with the "Sin overlay" / "NoOverlay" tag, or in every emulator game with "Don't open the menu in emulator games".
- New glass look and numbered controllers (1 blue, 2 red, 3 green, 4 yellow) with battery level colour.
- Button legends in the music card follow the controller style chosen in Playnite (Xbox, PlayStation, Nintendo).
- Translated into all 9 languages.

**Improved**
- Faster opening and closing of the menu, also when calling it repeatedly.
- Music apps opened from the menu are minimized only while the menu is open and no longer touch windows while you play.

**Fixed**
- Menu could disappear after closing a music player.
- Possible freeze when returning to the game after closing a player: if the game is still suspended, it is now resumed automatically and the log records the state.

## 1.2.0

- New menu design: list with colored icons, a short description under the selected option and a curved accent bar. Lighter on the GPU (no zoom, minimal animation).
- Captures gallery: clips play inside the overlay (optional mpv player, see README), with progress bar, duration on thumbnails and a "no audio" indicator. Without mpv, a clip opens in the Windows player.
- Achievements: duplicates removed, unlocked first, filters (all / unlocked / locked), rarity highlight (rare / very rare) and locked ones in grayscale.
- Controller icon in the status area is colored by battery level.
- Faster opening: no fixed waits when bringing Playnite to the front.
- Fixed: first menu sounds played all at once; Playnite could stop responding after calling the menu several times in a row; a freeze after playing a clip.

## 1.1.0

- Menu sounds for opening, moving, accepting and going back, synthesized (no files), with volume control.
- Controller vibration when the menu opens (XInput controllers).
- Optional Start + LB held for 1.5 s to close the game (off by default, in Abrir el menú).
- New toggles in General: menu animations, menu sounds and volume, controller vibration.

## 1.0.0 — first public release

- In-game overlay menu for Playnite, opened with the controller's Guide/PS button (on by default), optionally Select + Start held for 1 s (off by default), or a keyboard shortcut.
- One-time notification explaining how to open the menu.
- Cleaner settings: short labels in groups, details in tooltips, advanced options collapsed.
- Pauses the game while the menu is open and mutes only the game's audio. Games with anti-cheat are not paused.
- Menu: return to the game, take a screenshot, save a clip, captures and clips gallery, achievements, go to Playnite (game stays paused), end the game, power menu (suspend, restart, shut down).
- Cover art, live or last-frame preview, session timer, clock and controller battery (DualSense, DualShock, Xbox, Switch Pro, 8BitDo and other SDL controllers).
- Colors and font follow the Playnite theme in use; button icons follow the controller type configured in Playnite's fullscreen settings.
- Handles games running as administrator (menu without pause, optional removal of the "run as administrator" flag).
- Console-style transitions: fade in, staggered rows, focus ring with a light sweep, no flashes of Playnite when returning to the game.
- Languages: English, Spanish, French, German, Portuguese, Italian, Russian, Chinese, Japanese (follows Playnite's language, then Windows'; overridable).
