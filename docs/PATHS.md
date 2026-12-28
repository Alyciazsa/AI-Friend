# How the game stores its paths, and who can use them

Read from game v0.20.1 (Unity 6000.6.10f1) with `src\Paths.cs` (test build only, changes nothing) on 2026-12-25.
Raw output: `test\paths1.txt` (people), `test\webs.txt` (maps), `test\follow1.txt` and `test\follow2.txt` (watched in the game).

## The net
- Every map has one **net** (`PathfindingWeb`, one `PathfindingWebInstance` in the level): **points** (`PathfindingNode`: position, disabled, noise) and
  **links** between two points (`PathfindingConnection`: from, to, length). A link goes one way. Nearly all come in pairs, there and back.
- Three things decide whether somebody may take a link:
  1. **Link kind** (`m_traversableBy`, `TraversalFlags`) against what the body can do (`CharacterRoot.m_traversalFlags`).
  2. **Obstacles** on it (`ObstacleTypeFlags`) against what the person may pass right now (`IPathfindingEntity.PassableObstacleFlags`). This changes with the mood: see below.
  3. **Territory** (`TerritoryFlags`): some people stay in their own area.
- The way is searched with A* (`PathfindingWeb.FindShortestPath`). If nothing leads there, a "fallback path" goes as near as possible.
- Events can change the net during play: switch a point off, change who may use a link, switch an obstacle on or off, make a point noisier.

## Kinds of links (`TraversalFlags`)
| Link | What it is | Survivors, all other humans | All zombies | Shelter dog |
|---|---|---|---|---|
| StandardTraversal 1 | floor, also through doors, over vaults and small steps | yes | yes | yes |
| StairsAccess 64, Stairs 128 | stepping onto stairs, the stairs | yes | yes | not checked in play, it has no special moves at all |
| LadderClimb 2 | ladder, up and down | yes | **no** | no |
| LedgeClimb 4 | pull up onto a ledge, hang down | yes | **no** | no |
| LedgeFallDown 8 | let itself fall from a ledge | no (they climb down) | **yes, down only** | no |
| WindowClimb 16 | hang outside a window, drop from it | yes | **no** | no |
| Jump 32 | jump over a gap | yes | yes | no |
| None | the way back of a one-way link (up a drop) | nobody | nobody | nobody |

Checked for one of each of the 14 human bodies (Garrett, Joe's Dad, Nora, Mule, hospital, militia, large militia, scavenger, ...) and each of the 12 zombie bodies
(normal, fast, twitchy, large, helmet, armoured, grabber, story zombies, zombified survivor). All humans are the same, all zombies are the same.

## Special places on links (`...SpecialPathfindingTraversalVolume`)
The person stops walking there and a small behaviour of its own takes over (`AiSpecialPathfindingTraversalData`).
- **Humans:** stairs, door, ladder, vault, ledge, hop on/off, window hang, jump.
- **Zombies:** stairs, vault, hop on/off, jump. No door: a closed door is something they attack (`ObstacleTargets_Zombie = Door`).
- **Shelter dog:** nothing.

## Obstacles on links (`ObstacleTypeFlags`), what each set lets through
| Set | Lets through | Seen on |
|---|---|---|
| ZombePassable_FloorOnly | noise only | everybody while calm or asleep |
| ZombePassable_FloorAndVaultables | + vault, swing door | zombies |
| ZombePassable_All | + door, ledge, boundary, **dangerous ledge**, gap | alert zombies |
| HumanPassable_SearchArea | noise, door, vault, swing door, crawl under | humans who search |
| HumanPassable_AllButDangerousAndBoundary | + ledge, fence, gap, ledge jump | patrolling scavenger |
| HumanPassable_AllButDangerous | + boundary | alert militia, hospital people, Nora |
| ShelterSurvivor | door, vault, swing door | survivors at home |
| ShelterDog | nothing | dog |

So: a **calm** person or zombie stays on its own floor and does not even cross a vault. An **alert** one comes after you. Zombies drop down dangerous ledges, humans never do.
Fences and crawling under things are for humans only.

## Which objects are on the net
Doors, swing doors, fences, vaults, windows, ledges, gaps, ladders, stairs, noise makers (glass, cans) and boundaries. They do not move, they only open, close or block links.
Nothing else walks on it: only survivors, humans, zombies and the shelter dog (on the shelter's own small net).

## Following
- The game's follow system (`AiBuddySystem`) exists for militia "Follower" and "LeaderOrFollower" kinds and for zombie "Follower" kinds, never for survivors as leader.
- Start following at 2.25 m, stop at 2 m, run only above 25 m.

## Watched in the game (14 Everton Avenue)
| | over the vault | up the ladder (one floor) |
|---|---|---|
| friend (militia follower's brain) | yes, 1.8 s | yes, 14.4 s |
| zombie | yes, 2.1 s | no, it went for the door on the way to the stairs |
| hostile scavenger | yes, 11.2 s | no result, it was fighting |

## Best base for the friend
`HumanThreat_Static_EquipMelee_Follower_VMC` (militia, melee, follows a leader, stands still without one): all human links, the follow system and a fighting brain.
The friend uses a copy with the friendly side (`HumanFaction_Friendly`), always with the set `HumanPassable_AllButDangerous`.

## All maps (87)
Walked through one by one on 2026-12-26 (`test\tour.py`), table made by `test\pathstable.py`. Every map has a net of its own, so the follower can find its way on each of them.
Where only a ladder, a ledge or a window leads up, zombies can't follow. On a dangerous ledge zombies drop down after you.

| Map | Id | Points | Links | Stairs | Ladder | Ledge | Window | Jump | Fence | Crawl under | Dangerous ledge |
|---|---|---|---|---|---|---|---|---|---|---|---|
| 14 Everton Avenue | BC3E2FF3 | 82 | 172 | x | x | x | x | x | x |  | x |
| 15 Independence Blvd | E76D2BF2 | 55 | 112 | x | x | x |  | x |  |  |  |
| 22 Springwood Drive | 7613D94B | 69 | 136 | x | x |  |  |  |  |  |  |
| 319 Schrader St | C805D5AB | 60 | 122 | x |  | x |  | x |  |  |  |
| 38 Irving Drive | 1689A748 | 60 | 116 |  | x |  |  |  |  |  |  |
| 9th Precinct Station | E6B8CDBE | 139 | 286 | x | x |  | x |  |  |  |  |
| Abandoned Kosyaire Factory | 5F9A569C | 84 | 182 | x | x | x |  | x |  | x | x |
| Ashby Hoarder's House | 8AFA1386 | 74 | 156 | x | x | x |  | x | x |  |  |
| Aunty Mae's Truck Stop Diner | 192A6BEC | 85 | 182 | x | x | x |  | x |  |  |  |
| Auteur Video | B5C3EC91 | 53 | 108 | x |  | x |  | x |  | x |  |
| Best Electronics | 2B5A0573 | 76 | 162 | x | x | x | x | x |  |  | x |
| Bloomingburg Books | EF4D44E3 | 148 | 322 | x | x | x | x | x |  |  | x |
| Bottle Hill Ruin | 275B9B0F | 89 | 196 | x | x | x | x | x |  |  | x |
| Bowen St Construction Site | DA24997A | 126 | 302 | x | x | x | x | x |  |  | x |
| Briarwood Motel | ECED39FA | 96 | 212 | x | x | x | x | x |  |  |  |
| Buckland Auto Salvage | 54B8456A | 93 | 202 |  |  | x |  | x | x | x |  |
| Carpenter St Overpass | 039F7795 | 6 | 10 |  |  |  |  |  |  |  |  |
| Cavalier St Construction Site | 67B072DC | 110 | 240 | x | x | x |  | x | x | x | x |
| CDC Field Station | EC00DA98 | 95 | 212 |  | x | x |  | x |  |  |  |
| Chiefways Administrative Complex | 408EC321 | 117 | 256 | x | x | x | x | x |  |  | x |
| Chiefways Boiler Unit | 710968C2 | 121 | 274 | x | x | x | x | x | x | x | x |
| Chiefways Distillation Towers | F79EC513 | 241 | 558 | x | x | x | x | x |  |  | x |
| Chiefways Operations Center | AE92CEC4 | 108 | 220 | x | x |  | x |  |  |  |  |
| Chiefways Transport Depot | 4306CC2D | 187 | 416 | x | x | x | x | x |  |  | x |
| Container Yard #3 | 3D1E9EA3 | 142 | 330 |  | x | x |  | x |  |  | x |
| Eastern Arch House | 425241B9 | 59 | 120 | x | x | x |  | x |  |  |  |
| Elkins Family Clinic | FAA189D1 | 68 | 146 | x | x | x | x | x | x | x |  |
| Fairwind Airfield | 31A6A3FC | 180 | 394 | x | x | x | x | x |  | x | x |
| Fire Station No.13 | 1C216163 | 180 | 386 | x |  | x | x | x |  |  | x |
| Fire Station No.8 | A9736339 | 251 | 558 | x | x | x | x | x |  |  | x |
| Fitzgerald House | D40CA60D | 75 | 168 | x |  | x | x | x |  |  | x |
| Frontier Springs Trailer Park | B2AFB75B | 137 | 304 |  | x | x |  | x | x |  |  |
| Galaxy Zone Arcade | 7527354A | 90 | 188 | x | x |  | x |  |  |  |  |
| Grady's Barber Shop | 894D264C | 38 | 80 |  |  | x |  | x |  |  |  |
| Greystone Gardens Cemetery | 73DE3701 | 20 | 38 |  |  |  |  |  |  |  |  |
| Griffith & Sons Hardware | B3244AA9 | 87 | 188 | x | x | x | x | x |  |  |  |
| Guangzhou Wok | 6250DA7A | 49 | 102 | x | x |  | x |  |  |  |  |
| Hackett Construction Inc. | 7A641548 | 94 | 208 | x |  | x | x | x |  |  | x |
| Hardwick's Trailer | 7C3BD00F | 63 | 126 |  | x | x |  | x | x |  |  |
| Harlow Bridge | A4114971 | 8 | 14 |  |  |  |  |  |  |  |  |
| Harshaw Presbyterian | ADA67886 | 139 | 296 | x | x | x | x | x |  |  | x |
| High Mesa Cooling | 48E5CA64 | 93 | 212 | x | x | x | x | x |  | x | x |
| Jay's Motel | AE4D5AD7 | 75 | 158 | x | x | x | x | x |  |  |  |
| Jensen Elementary School | FA5CFD18 | 223 | 484 | x | x | x | x | x |  |  |  |
| Kenburry Park | 9C12A82D | 6 | 10 |  |  |  |  |  |  |  |  |
| Keyline Storage | FD087B90 | 28 | 54 |  | x |  |  |  |  | x |  |
| Kinski Foundation Gallery | C1AFF3FA | 48 | 96 | x |  |  |  |  |  |  |  |
| Lester Barr Automotive | 47EB57DF | 122 | 264 | x |  | x | x | x |  |  |  |
| Li'l Broncos Daycare | 56B6E48D | 50 | 102 |  | x | x |  | x | x |  |  |
| Mercer High School | 065CD1B4 | 172 | 352 | x | x | x | x | x | x | x | x |
| Millwood Manor | 462816DA | 92 | 188 | x | x |  | x |  | x |  |  |
| Mitchum Powell Plaza | 96EC6F1D | 258 | 542 | x | x |  | x |  |  | x | x |
| Ol' Rib Shack | E6D1BAF1 | 67 | 156 |  | x | x |  | x |  |  |  |
| Old Ballard | 0B8A3DC1 | 134 | 304 | x | x | x | x | x |  | x | x |
| Pickett Stadium | C5AF804F | 209 | 436 | x | x | x | x | x | x | x | x |
| Pioneer Motor Company | 2F77DEF6 | 53 | 110 | x |  | x | x | x |  |  |  |
| Pogo's Greenhaven | D2CC8A87 | 105 | 220 | x | x | x |  | x | x |  |  |
| Pogo's on 9th | 3045162D | 80 | 162 | x | x | x |  | x | x |  |  |
| Queens o' Country Festival | F8B8A866 | 67 | 148 |  | x | x |  | x | x | x | x |
| Red Mile Gas Station | F977C63D | 108 | 242 | x | x | x | x | x |  |  |  |
| Researcher Camp | 70836B9A | 85 | 188 | x | x | x | x | x |  | x | x |
| RM&K Communications | ED5DB099 | 301 | 636 | x | x | x | x | x |  |  | x |
| Rodessa Substation | B1BB7013 | 72 | 148 |  | x | x |  | x | x |  |  |
| Route 86 | 7046E629 | 257 | 578 | x | x | x | x | x |  | x | x |
| Skip's Scoops | CE9C8E40 | 50 | 104 | x | x | x |  | x |  | x |  |
| Southern Spur Records | F1A7CC13 | 112 | 226 | x |  | x | x | x |  | x |  |
| St Bernadette Hospital | F50FB759 | 160 | 342 | x |  | x | x | x |  |  |  |
| Stanton & Sons Meats | 49F47E70 | 66 | 142 | x | x |  | x |  |  |  |  |
| Starlight Rink | F37037D8 | 15 | 28 |  |  |  |  |  |  | x |  |
| Styx Arcade | F56C7544 | 122 | 254 | x |  | x |  | x |  |  |  |
| Sunset Shine & Style | 5D2FB4CD | 57 | 118 | x |  | x | x | x |  |  |  |
| Texas Sport Supply | F09922C4 | 54 | 112 | x | x | x | x |  | x |  |  |
| Texway Gas Green St | ED2D455D | 90 | 192 | x | x | x | x | x |  |  |  |
| Texway Gas Hart St | DB7836B4 | 85 | 178 |  | x | x | x | x |  |  |  |
| The Hitchpost | 6D442BC2 | 156 | 324 | x | x | x | x |  |  |  | x |
| The Indigo Rose | 5444C81C | 91 | 198 | x | x | x | x | x |  |  | x |
| The Pit | A9FB7FFC | 116 | 250 | x | x | x | x | x |  | x | x |
| Thirty Ought Six Bar | 959252F0 | 92 | 196 | x | x | x |  | x |  |  |  |
| US Route 93 | DF8BB22A | 27 | 54 |  | x | x |  | x |  |  |  |
| Value Records | 59561BED | 67 | 140 | x |  | x | x | x |  |  |  |
| Victory Meat Processing | 2F0DE2C5 | 109 | 236 | x | x | x | x | x | x |  |  |
| Vivaldi's | 733B67EC | 119 | 256 | x | x | x | x | x |  |  | x |
| Walton Central Parking | E33B2391 | 8 | 14 |  |  |  |  |  |  |  |  |
| Walton City Water Treatment | 18D623DC | 98 | 198 | x | x | x | x | x |  |  |  |
| Walton Post Office | 1F685996 | 48 | 102 |  | x | x |  | x | x |  |  |
| Walton Taxi Depot | 8616FB83 | 141 | 302 | x | x | x | x | x |  | x | x |
| Wash and Dry Laundromat | 3A873187 | 69 | 152 |  | x | x | x | x |  |  |  |
