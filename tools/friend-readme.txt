WTTG2 Multiplayer {VERSION} - how to join your friend's game
=============================================================

You need: Welcome to the Game II on Steam (let Steam update it), Steam running and signed in, and this zip.
The mod contains no game files. It never writes or deletes your own single-player save while you are a guest.

1. Install BepInEx 5 (once)
   - Download BepInEx_win_x64_5.4.23.5.zip from https://github.com/BepInEx/BepInEx/releases
     (any 5.4.x is fine, but it must be "win_x64" and version 5, NOT 6 and NOT x86).
   - Open the game folder: Steam > Library > right-click Welcome to the Game II > Manage > Browse local files.
   - Unzip BepInEx into that folder, so that winhttp.dll, doorstop_config.ini and the BepInEx folder sit next
     to WTTG2.exe.
   - Start the game once from Steam and quit it again (BepInEx creates its folders).

2. Install the mod
   - Unzip THIS zip into the same game folder (allow it to merge the BepInEx folder).
     You should now have BepInEx\plugins\WTTG2MP\WTTG2MP.dll in the game folder.

3. Join
   - Always start the game from Steam (Play button), not by double-clicking WTTG2.exe: Steam must be running for it.
   - Your friend hosts and invites you. Accept the invite in Steam (the chat message, or Shift+Tab in the game).
     If the game is not running, Steam starts it and you join by yourself once the title screen is up.
     If it is running, go to the title screen; you join by yourself.
   - Or: press F8 on the title screen, "Steam" tab, find your friend in the list and click Join.
   - Then wait on the title screen. When your friend starts a game, yours starts by itself.
   - F8 opens the multiplayer panel at any time (in the game also Esc). You cannot pause as the guest.
   - F6 (since 0.14.0) opens our own Assistant window: your keys with their hashes (and a copy button), the sites you visited
     (KEY where the key cue lit up), your wifi, the police trace and the passwords you cracked, and a notes box saved per run.
     Since 0.14.1 it also has a wifi helper (how to crack every network, its trace and where the signal is best), a list of all
     tenants (and which ones the doll maker takes), a threat guide and a trainer for Lucas's lock pick sound.
     Since 0.14.4 its Sites tab starts with the timed deep-web sites: which are open now and until when, and when the shut ones open.
     Its button "Open the web Assistant" (and the "Web Assistant" button in F8) opens the fan tool in your web browser.
   - Mode: over Steam you follow your friend's mode by yourself. On the Direct IP tab pick the same Mode as your
     friend (Ghost test, Operator, Guard, Director or Hacker vs Hacker) before you click Join.

   As the guard (mode Guard, "Hacker + Guard", since 0.11.0; both need 0.12.1): you walk the building with your own body while your
   friend hacks at the PC. Right click to get up from the desk. Doors, light switches and the breaker work as in the
   game, but your friend's game does them (a short moment later both of you see it; a locked door sounds locked).
   You can fetch the boxes the drone drops at the dead drop (what is inside goes into your friend's inventory), carry
   and place the motion sensors your friend bought, and carry the doll maker's marker to a tenant's door. You see the
   boxes and the sensors, not the remote VPNs, the police scanner or the floppy your friend gets from a box. The PC is
   your friend's: you cannot sit at it. At the top right the HACKER FEED shows what your friend does on the PC (the
   address in the browser, DOS coins, keys, wifi, the police trace, a hack, deliveries); F7 hides it.
   Your friend sees you as a man in a navy jacket and a light blue shirt with short dark brown hair; you see your
   friend in the burgundy jacket, both with name tags.
   Since 0.12.0 the threats can get you too: the cult may come for you instead of your friend (don't walk up to the
   figure; look away and it leaves), Lucas kills a guard he finds in the apartment while he searches it (hide in a
   wardrobe or the shower like the hacker, light off, don't look out too often, or stay out of the apartment), and
   during his visit he may wait behind the stairwell door of your floor. At the peephole you can hold him at the door
   a little longer, once per visit. The breather can wait for you at the dead drop (brace the door as in the game).
   A door that "something holds shut from the other side" is one Lucas is waiting behind for your friend: leave it.
   If you die you are "down": you watch the security cameras for 60 seconds, then your game reloads and you stand in
   the lobby again (about 40 s). Your friend's run goes on and no save is touched. (Your friend can switch on "a guard
   death ends the run" instead.) If your friend dies or is arrested, your game shows the same end.

   As the operator (mode Operator): you have no body. Your screen is a security console: the big picture is the
   selected camera's whole frame (the same picture as its small feed), the small ones along the bottom are one page of cameras (click one or press 1-9). There are
   24 cameras on three pages ("Main", "Floors", "Lobby & street"; since 0.9.4 there is no street camera, the
   dead drop alley cameras moved up by one number): the tabs above the strip, or PageUp/PageDown,
   switch pages. On the right: where your friend is, the light switches, lock/unlock or close the main door, cut the
   power / breaker on, knock on the main door, ping your friend (a warning on their screen), the motion sensors they
   placed and a log.
   During a blackout the cameras in the apartment and in its corridor (floor 8) show "no signal" (you still hear what
   happens); the rest of the building keeps its cameras. A camera whose area is dark switches to infrared ("IR"
   badge): grey-green and grainy, you see shapes and movement, not every detail.
   Your friend shows on the cameras as a man in a burgundy jacket (a model of the game, recoloured so he never looks
   like the hitman); his face is blurred on every camera picture, like real CCTV, and moves with his head.
   On the left (key M switches): "BUILDING MAP", the building from the side by floors with every camera (click one to
   watch it), your friend (H), the enemies the cameras could show (hitman, police, cult, doll maker, breather) and
   the motion sensors; and "HACKER'S PC": the site your friend has open (and the last ones), how long until the police
   trace on their wifi ends in a police roll (yellow at 60 s, orange at 30 s, red at 10 s), which of the timed
   deep-web sites are open now and when each opens or closes, keys found and DOS coins. Hover a "(?)" header for
   how the game does it; "hide" folds the panel. Since 0.13.3 two key numbers: "keys found" counts only keys the game
   really showed (the key sound of a click, a Key file on the desktop, and since 0.15.2 a key written on a page that was
   opened or one in the page's source after the code button), "key sites visited" counts sites holding a key
   that your friend opened once (the game counts those at the first visit, before the key is found).

   Operator + anomalies (when your friend switches it on in F8 before the game; you see it in your F8 panel):
   besides guarding, watch the feeds for anomalies - something wrong in the picture: a thing missing, moved, extra,
   in another colour, a door ajar, a lamp dead or odd, a camera fault (static, a frozen picture, another room), a
   dark figure, or something in an impossible pose. Only YOU see them; your friend's world never changes.
   - Press R (or the REPORT button), keep the camera that shows it (1-9, PgUp/PgDn or a click on a feed or a map
     icon; or click a room on the map), pick the type (Q W E / A S D / Z X C, as the grid), Enter sends.
   - Right: "ANOMALY CLEARED". Wrong: "NOTHING UNUSUAL THERE" and reporting is locked for 30 s (if your friend
     switched that on). Coins for your friend per correct report and a score card at the end are also switches.
   - The SIGNAL INTEGRITY bar at the top falls while anomalies stay unreported (old ones count more). At 0 the
     interference draws a real threat to your friend (a blackout, a hack, the cult or the hitman). Nothing appears
     while a real threat runs: then guard your friend.
   - Calm and Normal: hold Tab for a clean reference frame of the camera.
   - While your friend has the game paused, nothing ages and no threat comes; REPORT reads PAUSED.

   Cheats (only when your friend switches "Cheats for both players" on in F8 before the game; your F8 panel shows it):
   as the operator, the console's left panel gets a third tab, CHEATS (or press F9): DOS coins for your friend, send
   a threat now (hitman, cult, police trace at 60 s, scanner warning, blackout, breaker on, doll maker, breather,
   hacker attack, virus), skip 10 min / 1 h, free deliveries (motion sensor, police scanner, VPN, wifi dongles), the
   next key file, "No threats" (pauses the threat timers), and with anomalies: spawn one / clear all. Your friend's
   game runs each cheat and may refuse it (the reason shows under the buttons); both of you see every cheat in the log.
   In a ghost-test session the same cheats are in the F9 window.

   Director (B) (mode Director, since 0.13.0; both need 0.13.0): your friend plays a normal night as the hacker and you are
   the antagonist. You have the security console of the operator (cameras, building map, the hacker's PC), but instead of
   the helping buttons the right side shows the THREAT DECK: the game's own threats, bought with points.
   - BUDGET (top): you start with 3 points and get 1 more every 30 s of your friend's play time, at most 10 saved (your
     friend can pick Slow or Fast). Points do not grow while your friend pauses, while a threat is running, or while you
     are disconnected.
   - The cards: Knock 1, Message 0 (text on your friend's screen), False police alert 1 (needs their police scanner),
     Virus 2, Blackout 3, Hacker attack 3 (they must be online at the PC), Police trace 4 (the trace jumps to 60 s; going
     offline saves them), Breather 3 (waits for their next dead drop visit), Cult 5, Lucas 6 (only once the game itself has
     armed him, later in the night), Doll maker 8 (once, only after your friend visited his site: it brings him sooner;
     since 0.13.3), Wake the building 4 (starts the night's threats now, once).
   - Click a card or press Q W E R T Y U I O P (cards 1-10), pick the AIM ("Now", or a trap: at the PC, away from the PC,
     outside the apartment, in the bathroom, in the main room, online), then SEND (or Enter). Deadly cards need a second
     click within 3 s. A trap fires when your friend does that thing; at most two traps, one of them deadly; a trap
     expires after 4 minutes (half the points back). CANCEL (or Backspace) gives all points back.
   - Each card's line says why it cannot be played right now ("needs 5 points", "cooling 1:10", "respite 0:42", "the
     hacker is offline", ...). Fair-play rules: only scares in the first 2 minutes, one threat at a time, 90 s of rest
     after a deadly threat and 20 s after any threat. Your friend can always survive with correct play (hide, go
     offline, brace the door, place the marker) and gets a small "You feel watched..." 3 s before a deadly one.
   - The game's own random threats are paused for the night (every danger is yours); if you leave for good they come
     back for your friend.
   - At the end both of you see a summary: who won (your friend by reaching the end of the night, you if they die or
     time runs out at 4 AM), what you spent, the threats sent and survived, and a timeline. F8 shows the last one.
   - Since 0.13.3 your armed traps also show next to your friend's marker on the map; mode B needs 0.13.3 on both PCs.
   - AUTO (the AUTO button or the A key, since 0.13.2; both need 0.13.2): when you have to step away, a robot director
     plays the deck for you by exactly the same rules; your friend sees a small "ROBOT DIRECTOR IS PLAYING" tag and the
     summary marks the robot's cards. Switch it off and the deck is yours again at once.

   Hacker vs Hacker (mode D, since 0.15.0; both need 0.15.1): a race. You and your friend each play a full night in your OWN
   apartment (nothing is saved, your single-player save is safe), on the same deep web (the same keys and sites). Both games
   wait for each other, count 3-2-1 and start together; the first to reach the ending wins. A small panel at the top right
   shows how far your rival is (keys found, game clock, alive / knocked out / finished; F7 hides it). Esc pauses BOTH games;
   only the one who paused can go on. You see no cameras of the rival's apartment.
   - Attacks: F5 opens "Rival.exe", a small deck of the game's own threats (knock, message, false police alert, virus,
     blackout, hacker attack, police tip-off, breather, cult, Lucas, doll maker, wake the building). An attack costs DOS coins
     (your game's money, the same coins that buy gear), and your rival's game plays it in their apartment. Pick a card, the
     aim ("Now" or a trap that waits until your rival does something), then SEND (Enter); deadly cards need a second click
     within 3 s. Each card says why it cannot be played now; a refused attack costs nothing. The window locks your own
     controls and closes by itself when a threat starts in your apartment, so attacking costs attention.
   - Fair play: only scares in the first 2 minutes, one threat at a time, a rest after each threat, Lucas only once the game
     armed him. You always survive with correct play. A deadly attack is announced only by a faint sign (a quiet knob
     sound or a short flicker of the lights) 1-4 s before, and about one in four comes with no sign at all.
   - Police tip-off: it does not shorten your rival's police trace; it makes the roll at the trace's end more likely to
     bring the police. Going offline in time still saves them.
   - No coin trainers: coins that appear outside the game (WeMod, a memory editor) are taken back at once, and both of
     you see it (a message and a line on the end card).
   - The host picks "Death" in F8: "Death loses" (a death or TIMES UP at 4 AM loses at once) or "Knocked out" (a death puts
     you out for 60 s, then you go on but lose coins, notes and one found key). The game's own threats run at 70 % of their
     usual rate. At the end both of you see a card with the result and the numbers of both sides. If your friend's game
     closes in the race, it ends with "no result" (a crash never decides a race).

   The game's microphone (every mode, since 0.13.0): in a session the game no longer listens to your microphones, so
   Lucas cannot hear your voice chat. The host can switch "Game microphone (Lucas hears you)" on in F8.

4. If something goes wrong
   - The F8 panel shows the reason in red. Both players need the same game version (update in Steam) and the
     same mod version (this zip).
   - "Steam is not available": start the game from Steam with Steam signed in.
   - Steam does not work at all? The panel's "Direct IP / Tailscale" tab is the fallback (your friend tells you
     the address).
   - Logs for your friend: BepInEx\LogOutput.log and the BepInEx\wttg2mp folder in the game folder.

Credits: WTTG2 Assistant by FierceThundr (https://fiercethundr.github.io/wttg2-assistant/, licence GPL-3.0) is the inspiration for the
in-game Assistant window (F6), which is written from scratch. The mod only
links to it and opens it in your web browser; it is not included.

Uninstall: delete winhttp.dll, doorstop_config.ini and the BepInEx folder from the game folder.
