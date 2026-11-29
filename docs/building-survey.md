# Building survey (11 Oct 2026)

What the game world really contains, measured in the running game by the `survey` smoke
(`tools/smoke.ps1 -Scenario survey`, one instance, a fresh isolated New Game; full dump in
`BepInEx/wttg2mp/building-survey.txt`, renders in `BepInEx/wttg2mp/survey/` and `survey-cams/`). Coordinates are Unity
world units (metres) of the game's `apartment` scene; x runs along the corridors (west = -x, the stairwell is at the east
end), y is up, z goes from the street front (lobby, -z) to the back (apartment, balcony, +z). The operator cameras
(`CameraTable`, `wttg2mp.cameras.cfg`) are only placed where the survey found geometry and light.

## Scenes

Three scenes are loaded in a live game: `PreLoadBox` (build index 2, managers), `loadBox` (3, the player, UI, hooks)
and `apartment` (4, the whole building, the street and every enemy). Everything the operator sees
is in `apartment`; its roots include `ApartmentStructure`, `CityExterior`, `DeadDrop`, `Lighting`, `DistanceLODS`,
`LocationVolumes`, `EnemyPool`.

## Rendering facts that matter for cameras

| Fact | Value | Consequence |
|---|---|---|
| Ambient light | mode Skybox, intensity **0** | a room without a lit lamp is black, not dim |
| Lightmaps / light probes | **0 / 0**, all 922 renderers realtime | switching a lamp off really darkens the area |
| Rendering | deferred (UBER), HDR, linear colour space, Post Processing Stack v2 on the main camera | a mod camera has no post effects; colour maths happens in linear light |
| `DistanceLOD` | 12 groups (corridors, stairwell, lobby, rooms) switch renderers and lights off by distance to `Camera.main` | a feed camera switches the groups near it on for its render (R19) |
| `LightFadeLOD` | 24 lights fade to intensity 0 by distance to `Camera.main` (the 21 stairwell lamps, the balcony) | a feed gives them the intensity they would have if the main camera stood at the feed (new in R38), otherwise the stairwell is black |
| Image-effect shaders in the build | Colorful `Analog TV`, `Brightness Contrast Gamma`, `TV Vignette`, `Double Vision`, `Glitch`, `Led`, `LensDistortionBlur`; `UI/Default`, `Sprites/Default`, `Unlit/*`, PPv2 | the IR look is built from these (R40) |

## Floors

Storey height **5.655 m**; floor n's corridor floor is at y = (n - 1) x 5.655. A ray down along each storey's corridor line
(z -6.2, x -22..22) finds a floor on 1, 3, 5, 6, 8 and 10 and **nothing on 2, 4, 7, 9 and 11**: those floors were never
built. The stairwell passes them without doors.

| Floor | Corridor (game location) | y of the floor | Corridor volume x / z | Lights |
|---|---|---|---|---|
| 10 | `HALL_WAY10` | 50.89 | -26.8..24.8 / -7.96..-4.37 | 5 hall lights, DistanceLOD |
| 8 | `HALL_WAY8` (outside the apartment) | 39.58 | -26.5..24.7 / -7.96..-5.08 | 5 hall lights + elevator light, **on the apartment's breaker** |
| 6 | `HALL_WAY6` | 28.27 | -26.8..24.8 / -7.96..-4.37 | 5 hall lights |
| 5 | `HALL_WAY5` | 22.62 | -26.8..24.8 / -7.96..-4.37 | 5 hall lights |
| 3 | `HALL_WAY3` | 11.31 | -26.8..24.8 / -7.96..-4.37 | 5 hall lights |
| 1 | `HALL_WAY1` (lobby hall) | 0.00 | -26.7..24.8 / -8.02..-4.37 | 5 hall lights |

Every corridor has a stairwell door at x 24.77 (`Doors.Door1/3/5/6/8/10`) and the elevator's doors at the west end
(x -26.7). The corridors of floors 3, 5, 6 and 10 are "empty floors" in the scene (`DistanceLODS/EmptyFloorN`, 17 renderers
each); tenant doors line them on both sides.

## Areas

| Area | Game location | Box (min .. max) | Built and lit |
|---|---|---|---|
| Apartment (main room) | `MAIN_ROON` | (-9.26, 38.83, -5.12) .. (4.35, 42.16, 3.54) | 197 renderers; 9 lamps behind 4 switches, all on the breaker |
| Bathroom | `BATH_ROOM` | (4.32, 39.76, -0.24) .. (6.54, 42.21, 3.35) | 1 lamp, its own switch, on the breaker |
| Balcony / fire escape | `OUTSIDE` | (-9.14, 30.94, 3.43) .. (3.61, 47.72, 8.01) | fire-escape stairs from floor 6 to 10, 3 lamps (not on the breaker), moonlight |
| Maintenance room | `MAINTENANCE_ROOM` | (25.27, 39.61, -4.93) .. (27.36, 42.26, -1.45) | floor 8 beside the stairwell, 1 lamp, door from the stairwell landing |
| Stairwell | `STAIR_WAY` | (24.73, -0.14, -11.03) .. (35.72, 59.13, -4.55) | one shaft over all floors: floor landings at x 24.8-28 (by the doors), half landings at x 33-35.7, flights in two lanes (z -11..-8 and -8..-4.6) at x 28-33; a roof landing at y 56.5 with a fake door at y 57.7; 21 lamps (LightFadeLOD) |
| Lobby | `LOBBY` (+ `LOBBY_COMPUTER`) | (-6.47, -0.14, -30.08) .. (8.21, 3.07, -8.00) | 70 renderers, 7 lamps; opens onto the floor 1 corridor at its north side; three **decorative security-camera domes** in the ceiling at (2.9, 3.2, -15.8), (-4.4, 3.2, -28.4), (6.1, 3.2, -26.5); the front door at (-1.6, 1.2, -29.3) |
| Street outside the lobby door | (none) | x -12..1, z 180..215 | the lobby's front door is a **teleport** (`SpawnToDeadDropTrigger`, to (9.0, 1.0, 199.8)): the street is not in front of the building but 230 m away, with two street lights at x -4, newspaper stands, a hydrant, a sewer cover; the way back is `SpawnToLobbyTrigger` at (2.9, 0, 199.9) |
| Dead drop alley | `DEAD_DROP` | (0.98, -0.24, 198.07) .. (38.14, 6.23, 201.88) | brick alley from the street to a fence at x 33.7, 3 wall lamps and the door lamp, a dumpster at x 17 |
| Dead drop room | `DEAD_DROP_ROOM` | (22.20, 0.58, 195.06) .. (24.85, 3.54, 198.05) | behind the dead drop door (23.35, 1.67, 198.15), 1 lamp |

Not built: **no elevator car** (only the doors and a frame, 0.2 m deep, `ApartmentStructure/ElevatorParts` at x -26.7 on
each floor; no interior to watch), no street in front of the lobby (nothing south of z -30 but the camera domes), no
roof (the stairwell's top landing has a fake door), floors 2, 4, 7, 9. The city around (`CityExterior/buildingBackdrop`,
balconies of the opposite houses, chimney smoke particles) is backdrop.

## Power

The game has **one** breaker (`PowerBehaviour`, `EnvironmentManager.PowerBehaviour`). Its list of lights (16
`InteractiveLight`s) is the apartment's 10 lamps **and the 6 lights of the floor 8 corridor** (hall lights and the
elevator light). Every other light (corridors 1-10 except 8, stairwell, lobby, maintenance room, balcony, street, alley,
dead drop room) is on no list: a blackout never touches it. So the game's own power model has exactly two areas:
"on the apartment's breaker" (apartment, bathroom, corridor 8) and "always on" (everything else). The cameras follow it
(decisions R39).

## Measured brightness (camera renders, 256x144, mean 0..1)

| Picture | Mean |
|---|---|
| Lit apartment, bathroom, corridors, lobby | 0.15 - 0.40 |
| Main room / desk with every switch off (power on) | 0.035 / 0.052 |
| Bathroom with its switch off (light from the main room) | 0.088 (baseline 0.38) |
| Stairwell (dim lamps), balcony, night alley | 0.05 - 0.07 |
| Street under its street lights | 0.11 |

These numbers set the IR switch (R40): dark below 0.072 or below 40 % of the camera's own lit baseline.

## Cameras placed

24 cameras on three console pages (`Core/Config/CameraTable.cs`; tweak in `BepInEx/config/wttg2mp.cameras.cfg`). Since 0.9.4
every camera is checked against the scene's colliders by the `building` and `camaudit` smokes (decisions R79-R80):

| Page | Camera | Floor | Power | Position | Pitch / yaw / fov |
|---|---|---|---|---|---|
| Main | Main room | 8 | breaker | (-8.6, 41.8, 3.0) | 12 / 125 / 80 |
| Main | Desk | 8 | breaker | (4.0, 41.9, -4.8) | 18 / -55 / 80 |
| Main | Bathroom | 8 | breaker | (6.35, 41.95, 3.2) | 23 / -149 / 95 |
| Main | Main door (outside) | 8 | breaker | (-2.5, 42.0, -7.1) | 20 / 0 / 90 |
| Main | Hallway | 8 | breaker | (-6.0, 42.1, -6.4) | 12 / 80 / 80 |
| Main | Stairwell | 8 | building | (26.0, 43.0, -10.5) | 25 / 37 / 85 |
| Main | Lobby | 1 | building | (-4.2, 2.3, -27.3) | 8 / 40 / 75 |
| Main | Dead drop room | street | building | (22.4, 3.3, 195.3) | 35 / 28 / 95 |
| Main | Dead drop alley | street | building | (16.0, 4.0, 200.5) | 18 / 106 / 75 |
| Floors | Hall 10, 6, 5, 3, 1 | 10, 6, 5, 3, 1 | building | (24.1, floor + 2.45, -5.5), the stairwell end | 12 / -86 / 80 (towards the elevator) |
| Floors | Hall 8 (elevator end) | 8 | breaker | (-25.9, 42.05, -5.5) | 12 / 94 / 80 |
| Floors | Stairs top / middle / bottom | 10 / 6 / 1 | building | (26.0, 54.3 / 31.7 / 3.4, -10.5) | 25 / 37 / 85 |
| Lobby & street | Lobby wide | 1 | building | (6.1, 2.95, -26.5), a ceiling dome | 15 / -45 / 85 |
| Lobby & street | Lobby entrance | 1 | building | (2.9, 2.95, -15.8), a ceiling dome | 10 / -162 / 80 |
| Lobby & street | Balcony | 8 | building | (3.0, 42.7, 6.3), inside the `Outside` LOD box | 25 / -110 / 90 |
| Lobby & street | Maintenance room | 8 | building | (26.0, 41.85, -4.6), just inside the door | 25 / 25 / 90 |
| Lobby & street | Alley (from the street) | street | building | (4.0, 4.0, 200.5) | 15 / 95 / 80 |
| Lobby & street | Alley east end | street | building | (37.1, 5.2, 200.0) | 15 / -90 / 80 |

The "dead drop approach" is the alley seen from the street end and from the fence end. The street itself has no camera
since 0.9.4: it is backdrop (one-sided walls; the alley mouth teleports the hacker back to the lobby, so nobody walks
there). An "elevator inside" camera is not possible (no car is modelled).

Camera fit (0.9.4, `camaudit`): the maintenance room's old spot was inside its ceiling (89 % of the view on back faces),
the street's behind the alley's one-sided walls (11 %); the balcony's old spot (z 7.6) was 0.2 m outside the game's
`DistanceLODS/Outside` box (x -8.1..3.5, z 1.4..7.4, cull distance 0.1 m), so the fire escape was switched off in the
big view. The maintenance room's inside is x 25.35-27.5, z -4.88 to -1.59, floor 39.58, ceiling 42.23.

## Anomaly props (11 Oct 2026, smoke `props`)

`tools/smoke.ps1 -Scenario props` (one instance, a fresh isolated New Game) lists every renderer of the `apartment` scene and
renders each default camera once with every renderer in its own flat colour (Unlit/Color into a linear 256x144 target), so
each renderer's visible pixels per camera are counted exactly. Full dump: `BepInEx/wttg2mp/prop-survey.txt`, ID pictures in
`BepInEx/wttg2mp/props/`, a proposed table in `anomaly-props-proposed.txt`; the curated table is `Core/Config/AnomalyProps.cs`.

| Fact | Value | Consequence |
|---|---|---|
| Renderers in the scene | 890 (735 static-batched: their filter holds the scene's "Combined Mesh", not readable) | hiding works on every renderer; a copy (Moved, Extra, Strange, Door) needs another mesh source |
| Original meshes kept | 210 batched props keep their mesh in their own `MeshCollider` (readable), 247 have a mesh asset of their own name in memory | proxies of batched props draw that mesh with the prop's materials at the prop's transform (decisions R61) |
| Props a default camera shows with >= 100 px | apartment 20, lobby 18, dead drop room 15, bathroom 9, maintenance 6, stairwell 3, alley 2, street 2; corridors none (only their lamp fixtures and doors) | four areas with eight or more props, not six (R61) |
| Doors a camera sees | the stairwell doors of floors 1, 6, 8, 10, the maintenance door, the dead drop door, the bathroom door, three fake maintenance-room doors on the stairwell landings (the corridors' tenant doors are one combined mesh per floor) | 10 door targets; never the main door (R59) |
| Building lamps | 61; 31 change a camera's mean brightness by >= 0.004 when off; 18 by >= 0.02 (the corridor lamp next to each corridor camera 0.18, lobby ceiling lamps 0.10, stairwell lamps 0.05, alley wall lamps 0.03-0.07, dead drop room 0.13, maintenance 0.05) | the 18 clear ones are Light targets |
| Free floor spots seen by a camera (a 0.3 m capsule clear from 0.4 to 1.6 m, the person's feet, middle and head in the picture) | 66 in 13 areas (none in the dead drop room); 47 within 14 m of a listed camera | Figure and Extra spots (the 47) |
| Spike: hide on the main camera with `Camera.onPreCull`/`onPostRender` (deferred + PPv2) | works: 5768 pixels changed, the renderer is enabled again right after the render; two main-camera renders 15-23 ms in the smoke | the render-scoped stage uses these callbacks; no LateUpdate fallback needed |

Curated: 71 props, 10 doors, 18 lamps, 47 spots (146 targets), every type on at least two areas (unit test).
