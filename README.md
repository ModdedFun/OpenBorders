# Open Borders for RimWorld 1.7

Walk a drafted group across a map edge or through a corner. The camera follows the group, preserving zoom, selection and the group's destination. Each map still owns its pawns, jobs and simulation.

[**Download the compiled mod for RimWorld 1.7**](https://github.com/ModdedFun/OpenBorders/releases/latest/download/OpenBorders-1.7.zip) · [Installation](#play)

### Forest to desert

<a href="Media/forest-to-desert.mp4?raw=true">
  <img src="Media/forest-to-desert.gif" width="100%" alt="A colonist walks past a rocky outcrop from forest into desert">
</a>

[Watch at 60 fps](Media/forest-to-desert.mp4?raw=true)

### Diagonal crossing by a river

<a href="Media/diagonal.mp4?raw=true">
  <img src="Media/diagonal.gif" width="100%" alt="Two colonists cross a corner at their own pace">
</a>

[Watch at 60 fps](Media/diagonal.mp4?raw=true)

### Diagonal crossing with wildlife

<a href="Media/diagonal-wildlife.mp4?raw=true">
  <img src="Media/diagonal-wildlife.gif" width="100%" alt="Three colonists cross a corner with deer and muffalo visible on the far side">
</a>

[Watch at 60 fps](Media/diagonal-wildlife.mp4?raw=true)

## Project status

I made Open Borders for fun and **don’t plan to maintain it**. Feel free to fork it, keep it updated, or reuse any part of it in your own projects. The [0BSD license](LICENSE) lets you do that without asking me or giving credit.

**AI disclosure** — I used OpenAI Codex to write and refactor the mod, run automated and in-game tests, and draft the documentation.

## Play

1. Close RimWorld and extract the [compiled ZIP](https://github.com/ModdedFun/OpenBorders/releases/latest/download/OpenBorders-1.7.zip) into the game's `Mods` directory. Check that `Mods/OpenBorders/Assemblies/OpenBorders.dll` exists. If you cloned this repository, build it first.
2. Enable [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) before Core, then enable Open Borders after Core and the expansions. Restart RimWorld. Walk The World is not required.
3. On a surface home map, select and draft one or more colonists. They need free hands for travel. With the game running, a selected colonist in view within 20 cells of the edge starts loading nearby wilderness.
4. Right-click **beyond the map edge** to travel. You can also do this before the preview appears. For a diagonal move, click beyond both edges. The group crosses one edge, walks through a side map and crosses the second edge. The order waits until the whole route can be checked. Keep the group selected while the map loads. A normal right-click inside the map keeps its usual meaning. Use one unqueued order for the group.
5. The camera starts following when the route is ready. Each colonist crosses as soon as they reach their exit. The camera follows the center of the group, even when the colonists are on different maps. Once the last colonist crosses, the destination becomes active and the travelers are selected together. Zoom while following, or use the camera movement keys or middle mouse button to take control while the group keeps walking. Following ends on arrival.
6. Right-click back across the same edge to return. Once the walk starts, undrafting or redirecting a colonist cancels that colonist’s crossing. The others keep walking.

If a crossing is blocked, try another part of the border. Impassable tiles, unvisited landmarks, settlements belonging to other factions and quest sites use normal world travel. Travel from those sites, pocket maps and orbit is outside the scope of this mod.

## Continuity and limits

- Within 20 cells of two edges, the mod previews up to three neighbors. It loads the two side maps first, then looks for a passable world tile that borders both in the direction of the corner. If there is no suitable fourth tile, you can still use the available edges.
- A diagonal order tries both routes around the corner if necessary. Everyone must be able to use the same route. If an exit becomes blocked, the affected colonist stops on the near side.
- Away from corners, the first approach selects a neighbor by bearing. Within four cells of a road exit or river, a nearby world link of that type takes priority. The visible strip and its reverse use the same cell offset.
- The game builds new 100 × 100 wilderness maps one at a time over several frames each. Each batch targets 4 ms on the game thread. Individual generation steps, room rebuilding and other mods' terrain or plant generators can take longer. Saving, changing maps or removing a map finishes any pending build immediately. At wide zoom, parts of a longer map edge can extend beyond the preview.
- At each edge, colonists transfer directly between maps, keeping their fire-at-will settings. This skips caravan creation and world pathfinding.
- A two-to-six-cell strip continues natural soil, sand, water and rock shapes into newly generated wilderness. Existing maps keep their terrain.
- At a corner, the diagonal map samples the biome of each cell along both neighboring edges. Patches extend up to 30 cells inward. Where the patches overlap, the nearer edge usually wins. RimWorld uses these biomes for ground, wild plants and regrowth. The interior keeps its native biome layout and the map keeps its climate.
- Ordinary stone continues across the join. The local rock generator gradually takes over within 16 cells, so a narrow outcrop can contain stone from the neighboring tile. The wall, its mining yield and the rough floor use the same stone type. Ore placement stays with RimWorld. The rim follows the source's natural roof thickness where possible. Fog blends visually across the edge without revealing cells.
- Each connected world road starts at the matching exit and keeps its paving, including when both roads enter the diagonal map. RimWorld chooses the onward path, wear and bridges. Flagstone keeps the game's square edges. If two kinds of paving meet on the same corner cell, that cell uses one of them. Blocked exits can force the game to route the road elsewhere.
- During automatic follow, the camera moves in whole screen pixels to keep paving edges and textures aligned. At very low speeds you may see single-pixel steps. Manual panning uses RimWorld's usual camera.
- An ordinary two-link river bends between the two openings when both side maps have matching channels. The width and current change through the bend. With only one opening, the river follows it toward the next world link. River islands, deltas and confluences keep their own generators. A feature outside the overlapping strip or on a different edge cannot be joined. These joins apply to newly generated maps. Existing terrain stays as it was. Without a matching channel, the strip can continue water as still water.
- New coastline cells keep their ocean terrain. Preview water uses the neighboring map's dimensions and river flow texture.
- [Waves](https://steamcommunity.com/sharedfiles/filedetails/?id=3831078430) and [Living Waters](https://steamcommunity.com/sharedfiles/filedetails/?id=3834245888) are optional. Load Open Borders after them. The preview draws their animated water layers. Waves reads shoreline cells across the join, and newly generated wilderness shares the original map's wave texture coordinates. Older wilderness keeps its old texture origin. Local currents and wave direction can still differ. Sounds, wakes and wildlife effects run on the active map only.
- Compatible wilderness starts with the source weather. The maps then evolve independently. Lighting and precipitation blend over 2.5 seconds on crossing. The destination's simulation, weather label and temperature take effect immediately.
- Neighboring maps show terrain, static scenery, shadows, colonists, visitors, enemies and wildlife. Fog of war and concealment still apply. Pawns stay visible while the group is split between maps.
- Orders, combat and building operate on the active map. No cross-map combat or continuous pathfinding is provided.
- The current map and up to three previews stay loaded. When a map leaves the preview, unoccupied wilderness can disappear and regenerate later. Colonists, player buildings and incoming transporters can keep a map in memory. Carry loose valuables out with you.
- Save a separate copy before using the mod in an existing colony. Keep the mod enabled for saves containing its wilderness maps.

## Build and check

Use the .NET 10 SDK, the RimWorld 1.7 installation and the Harmony 1.7 assembly. No Unity installation or SDK is needed. The game ships its compatibility API as `UnityStubs.dll`. The output contains only the mod DLL. Run these commands from the OpenBorders folder.

```powershell
dotnet build Source -c Release -p:RimWorldDir="F:\SteamLibrary\steamapps\common\RimWorld"
dotnet run --project Tests -c Release
```

For a nonstandard Harmony location, pass `-p:HarmonyDir="...\1.7\Assemblies"`. The geometry tests run without the game. They check all four edges and corners, map sizes, round trips, shared terrain coordinates, directional wrap, group spacing and river curves in both flow directions, including turns between adjacent edges. The camera, pawn interpolation, road generation and section drawing depend on game internals tested against RimWorld 1.7.5041 rev1065.

## Credits and license

The drafted travel idea comes from [Walk The World by addvans](https://github.com/addvans/WalkTheWorld/tree/5a8aca27317cc1c00b516930c14d11759a796dc2). Open Borders implements movement, wilderness generation and rendering independently for RimWorld 1.7.

The [BSD Zero Clause License (0BSD)](LICENSE) covers Open Borders, including commercial use and redistribution. RimWorld, Harmony and optional Workshop mods retain their own licenses.
