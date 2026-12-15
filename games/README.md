# Battalion (first pass)

A 3D, programmer-art version of the Battalion AI-vs-AI testbed: two AI sides fight over a generated hex battlefield while
players fight in it as Blue infantry with a Bradley-type IFV and the Heron, a hover dropship.

- **`games/battalion`**: the battle, as a Ripple program (the server). Every rule and every AI decision is Ripple code, so the
  Ripple editor shows it live: the graph, values, history, and a drawn map (`MapView`).
- **`games/battalion-client`**: the Godot 4.4 (.NET) client. Its gameplay logic is a second Ripple program
  (`battalion-client/logic`): looking, moving, driving, seats, weapons, the HUD's content, what it tells the server, and the
  playtesting bot. Godot only draws, runs physics and ray casts, and carries the network messages. Each client serves its
  own editor: http://localhost:5051 for the first, 5052 for the second (`--editor-port`).
- **`src/Ripple.Net`**: runs any Ripple program as a UDP game server (`ripple run <dir> --serve`).

## The playtest mission (branch playtest-1, `Config.Mission`, on by default)

A 2 × 3 km map: the players' staging area at the south edge, and in the north a great gun on a turntable that fires off the map every
`GunEvery` (75) seconds (a flash, smoke, a boom you hear when the sound gets to you, a shake near it). Red holds it with 18 dug-in squads on
three lines (outposts 1 km out, trench lines at 600 and 300 m, two squads at the gun) and three Gepards (single tanks) behind the lines.
Nothing else happens: no second side, no reinforcements.

- **Bolts**: every rifle, machine gun and tank gun fires bolts that fly straight and slowly enough to see (220 m/s; heavy ones 300),
  players' too. Tank guns and rockets glow and whine for 1.2 s before they fire.
- **The gunship** (the dropship): the pilot fires the chin guns (left button; the bolts carry the gunship's speed and scatter) and
  rockets (right button; straight), and pops flares (F). Stores: 900 chin rounds, 16 rockets, 6 flares (`ChinRounds`, `CraftRockets`,
  `Flares`); land within 120 m of where it starts to reload and repair. The pilot's line shows them and the hull.
- **Designator** (key 2): a click pings the spot (a yellow diamond with your name, for everyone, 10 s); holding the right button lases
  it. The pilot sees lased spots, and pointing within 6 degrees of one he can see puts the guns on it: the chin guns aim right onto it
  and rockets steer to it.
- **Air defence**: above 150 m over the ground (`Ceiling`) the off-map missile site tracks the gunship (a slow beep, "RADAR LOCK"); after 4 s
  it fires a missile (a fast beep, "MISSILE"). Get low with the ground between you and it, or pop flares (2 in 3 take it). A hit costs 55.
  Gepards see it within 2.2 km over open ground, spin up for 2 s ("GEPARD FIRING"), then fire bursts that hit more the nearer and slower it is.
- **Respawn**: the dead come back aboard the gunship, on a free door gun (else in the bay). A gunship that is shot down kills everyone
  aboard; a new one comes to the start after 60 s, and nobody respawns until it does.
- **Downed**: a player who loses his health is downed, not dead: he lies there with the rifle (crawling, low, his view's edges pulsing red)
  and bleeds out in 60 s (`BleedSeconds`); a hit meanwhile kills him. A medic holding E over him for 3 s gets him up at 60 health. Anyone
  can drag him (G takes hold and lets go, at half speed); E at the gunship takes him aboard, onto the floor of the bay, where he stops
  bleeding and gets up when it lands at home (medevac). A gunship shot down kills its wounded too.
- **Kits** (K at the start or while dead; `--kit` on the command line): rifleman, machine gunner (faster, scattering fire; tighter
  zoomed), anti-tank (key 3: a launcher with 4 rockets that hurt armour, more at the gunship or the start), medic, squad leader (one; the
  server gives a second one a rifle).
- **Helmet display**, through walls: squad mates (a chevron, name and kit), the squad leader (an amber diamond and his distance, and an
  arrow at the edge of the view when he is off it, so men regroup on him), downed mates (a red cross and the seconds they have left; a
  medic gets edge arrows to them), and every enemy the squad has spotted (red brackets). An enemy is spotted when a player sees him near
  the middle of his view within 500 m, or pings him; it stays spotted for 10 s (`SpotSeconds`).
- **Hologram map** (key 4): a hand emitter projects the battlefield as glowing relief, north away from you: you, your squad, the
  spotted enemies, the gun, the gunship, pings, lases and lines. The mouse moves its cursor (with its distance from you); a click pings
  there (seen in the world too), holding the right button draws a line everyone's map shows, X wipes your lines.
- Bots: `--bot highpilot` flies at 220 m (to be shot at), pops flares and fires now and then. `--kit medic` with `--bot rifle` gets
  downed mates up. `--bot drag` drags a downed mate to the start; `--bot map` holds the map out, pinging and drawing; `--bot hurt`
  downs itself (only with `Config.Cheats`, for testing). `--watch-gun s` points the debug camera at the gun.

## Play

```powershell
.\games\play.ps1              # server + editor (http://localhost:5050) + one client
.\games\play.ps1 -Clients 2   # two players on this PC
```

Another PC joins with `.\games\play.ps1 -Join <server ip>` (UDP port 7777 must be reachable).

Controls:
- WASD move, mouse look, Shift sprint, Space jump, left mouse button fires, right mouse button zooms (sights).
- **E** mounts the IFV when you are within 8 m: the first player in drives and the second takes the turret. E again gets out.
- Driving: W/S throttle, A/D steer, Space brakes.
- Gunner: the mouse aims, and the left button fires the 25 mm cannon, which hurts armour and splashes infantry.
- **1 / 2** pick the rifle or the laser rangefinder: lasing shows the range, and every player sees the beam and a dot where
  it lands.
- **The Heron** (the dropship parked beside the start) has a cockpit in the nose, an open bay with a wide door each side, a
  door gun at each door and four benches at the back. Board with **E** within 12 m, or jump in at a door. Aboard, walk
  around (in flight too: the inside stays steady however it banks), and press **E** at the cockpit, a door gun or a bench
  to take it (E again stands up). Step out of a door to jump; you keep its speed as you fall.
- Flying: the mouse turns, W/S forward and back, A/D strafe, Space climbs, Ctrl or C descends, Shift dashes (216 km/h).
  With nobody at the controls it levels out and settles to the ground where it is.
- Door guns: the mouse aims (out of the door, not across the nose or tail), the left button fires heavy rifle rounds
  (soldiers only, like rifles), the right button zooms.
- Tab toggles the overview: the whole battlefield with every platoon labelled. Esc frees the mouse, and a click captures it again.
- Rifles do nothing to armour (tanks, SPGs, the IFV); use the IFV's cannon. Players inside the IFV can only be hurt through it.
- Every shot is a round that flies (rifle 800 m/s, cannon 1100 m/s) and drops under gravity: aim a little high far off.
- **F2** draws the strategy layer: the points worth holding and the pathways between them.
- **F3** draws every hit box: soldiers are upright capsules, vehicles boxes the size of their models.
- **F1** toggles the debug camera (`RippleSpectator.cs`, which knows nothing about Battalion). WASD fly, E/Q up and down,
  Shift fast, hold the right mouse button to look. Left click selects a soldier, vehicle or player: it is ringed here with its name and ammo
  (a truck: what it carries), and
  the server's editor (http://localhost:5050) inspects that entity, with the code that changes and reads it. Space
  pauses, Left / Right step a frame back / forward while paused, [ ] run slower / faster. Pausing, stepping and seeking
  in the editor show that frame in 3D too (every connected client follows the editor's frame; inputs are ignored while it
  is not live). Your soldier stays where you left it, exposed.
  Selecting an AI soldier or vehicle also explains its platoon's thinking (`DecisionOverlay.cs`, from the server's
  `NetDecisions`): in the world, lines from the lead squad to its other squads, a dashed line to the objective it chose, a
  bright line to where its plan takes it and every objective it could choose with its score; in a panel on the right, the
  ammo of every squad and its truck's load, its goal, trigger, plan and why, what every node of the decision behind its plan said, its latest triggers and what came of
  each, and the terms of every objective's score.
- **F4** puts you (on foot) 80 m behind the blue soldier or vehicle nearest the enemy, where the fighting is; in the debug camera (F1) it takes the camera there instead.
- **F5 / F6** run the battle slower / faster (0.25× to 8×) through the server's editor (`--server-editor-port`, default 5050);
  the HUD shows the speed the battle is actually running at, and rounds and bodies are drawn at that speed.
- Rounds are glowing slugs with fading trails, drawn larger the further off they are; trees and buildings stop them.

Playtesting with bots: add `--bot driver|gunner|rifle|lase|pilot|rider|jumper` after `--` on a client's command line (plus `--log file.txt`,
`--shot-every 30 --shot-prefix path/name`, `--quit-after 420`; `--watch-fight 1` points the camera along the nearest firefight,
`--hitboxes 1` starts with F3 on, `--strategy 1` with the strategy layer shown, `--spectate s` enters the debug camera at s seconds near the fight, `--pick s` clicks the
nearest red body). The driver takes the IFV toward the nearest enemy and holds at
gun range, the gunner shoots, and the rifleman walks to the front. The pilot boards the Heron, walks to the cockpit, waits
for others to board, then flies to the middle of the battlefield and circles it; the rider walks around the bay, then takes
the left door gun; the jumper rides for 20 s and steps out of a door. They use the same controls a person does.

## How the server works

`games/battalion` ports the testbed's whole battle with AI v3 on both sides. That covers:
- the map generator, vision and contacts, threat maps, triggers and response chains, and objective choice;
- movement, direct and artillery fire, sound ranging, logistics and capture.

The battlefield is 160 × 104 hexes of 50 m (8 × 4.5 km); unit speeds, ranges and AI radii are in hexes, doubled each time the hexes
halved (200 m, 100 m, 50 m), and the generator scales its own distances (`MapCfg.Scale`) so towns, lakes and forests keep their size on the ground.
The ground has small bumps (half a metre every 15 to 25 m: they rock a vehicle but hide nobody), none on roads (`RoadFlat`).
Trees and buildings stop rounds (`Obstacles`) and movement: buildings and tree trunks are physics bodies on clients, and AI
bodies keep clear of them (`ClearOf`).

The AI fights in platoons of squads, one squad a hex. An infantry platoon is 4 squads of 9 (two with machine guns, one with a rocket launcher), a tank platoon 4 single tanks, an artillery platoon 2 squads of 2 SPGs. The lead squad decides for
the platoon: what its other squads see or suffer becomes the lead's trigger (`SquadsPhase`), and they take up its plan
in formation around where it is going (`FollowLead`, `FollowDest`, `SquadHex`). When the lead squad is lost the next one
takes over, with the platoon's two trucks. The battle opens (`Deploy`) with an infantry platoon dug in at
each town, factory and oil field a side holds (none at its supply points). Every minute of battle
(`Config.ReinforceSeconds`) each side gets a platoon at a supply point, left and right in turn (`Reinforce`),
while it has fewer than 20 (`MaxBattalions`): two for the barrage points, then two of assaulters, and so on. A barrage platoon
marches to a barrage point in its own territory against an enemy point that no other platoon holds or is heading to, the one
furthest from the side's squads first: infantry nearest, tanks and artillery further.

Assaulters are infantry squads that storm towns, factories and oil fields. They march to the assault point where their side is
most superior (`PickAssault`: every squad that can hit the place from where it is or is going, over the enemies known near it; a place
nobody is known at counts as held by a platoon), gather there, and go in (`AssaultPhase`): each squad makes for the nearest
hex the enemy still holds. Taken, they go on to the next. Infantry takes the hex it stands on, and in a town the ones around
it. Flags and the strategy layer show who holds a place now (`Owner`, `LiveStrategy`).

A platoon goes in only with 1.5 to 1 at the place itself (`AssaultOdds`, `StormOdds`), or at least even odds after a wait. It storms in bounds (`HoldsForBound`): half its squads fire while the
other half rushes. One with under half its bodies left, or under 30% when it was holding, falls back to a supply point and leaves the battle (`FallBackPhase`), and the side thinks twice about the place it
broke on. Batteries move back from enemies that get near.

The other squads of an infantry or tank platoon fight around the lead squad (`SupportPhase`): once it stands, each looks every few
seconds for the best hex within 3 (tanks 4) of it to fight from (`SupportHex`): a known enemy in range and sight, cover,
height, near the lead. The squads of a garrison with no enemy about spread over the sides of their town toward the enemy's territory (`GuardScore`,
`ThreatDir`), each at its edge where it sees out. On the march they keep together: those ahead wait, and the lead waits for those behind.

Supply is unlimited at each side's entry roads; trucks carry it from there to their platoons (`LogiTick`). Every platoon has two trucks, which
move as one unit in one hex, and together hold enough to fill four squads from empty (400; half of it when one is lost). They wait about 600 m behind their
platoon, bring supply to the squad that has least, and go back to load only when nearly empty. Threatened, they back off to a safe place near their platoon (`TruckSpot`).
A platoon that loses both gets new ones with the next reinforcements (`ReplaceTrucks`).

Infantry rides its trucks as long as it cannot see an enemy (`RidePhase`): platoons arrive in the battle on board, and one on foot with more than 400 m to go calls its trucks.
The men sit on the benches, where they can be hit, and neither fire, dig nor capture. They get off when anyone in the platoon or on the trucks sees an enemy, when shot at, or when they are there, and
get on again once nobody is in sight.

A battery posted against an enemy point shells it once there (`Plan.Aim`) at any range; everyone else shoots at what it sees in reach and has a clear shot at (`CanHit`: from where its men step out to fire, past walls, trees and rises).

For now lead squads take no decisions of their own (`Config.SquadsHold`): a platoon marches to its post and holds it until it breaks,
and only trucks answer triggers (they go out of their way to avoid danger, and serve one squad at a time until it is full).
`Config.NoDamage` (off) makes the AI's fire harmless. `AiPaused` stops the AI altogether.

The strategy layer (`Strategy`, built once per map by `BuildStrategy`, sent to clients as `NetStrategy`) is for ordering
platoons where to attack and where to fall back to. Its points:
1. the points worth fighting over: towns, factories and oil fields, bridges, and every crossroads more than 100 m from a town;
2. for each of those but crossroads, up to 4 positions to shoot at it from: hexes 150 m to 4 km away that see it (line of sight over
   ground and forest canopy), scored for height above it, a forest edge to shoot out of, and (a little) nearness, 500 m
   apart, so a mountain a few km off can be the place to shell a town from; of those within 20 degrees of each other,
   seen from the point, only the nearest stays;
   and its assault points: searching 20 hexes out from it, the hex closest to it of each continuous forest and of each
   continuous stretch of higher ground (a terrain level up, `Elev`), with the shortest way in (`Approach`); shortest
   first, an assault whose way in comes within a hex of a kept one's (outside the point) is culled;
3. (off for now) for each of those, up to 2 positions to attack it from.

Each 1st-order point has its cheapest truck route to each side's supply (`SupplyPath`; roads 0.4, off-road 1.6, forest
slower, climbs costly). The map is split into territory (`Territory`): each hex goes to the side whose supply a truck
reaches more easily, and each point and fire position to the side whose ground it stands on (`Owner`). In the client,
F2 draws it all over the battlefield: the territory washed blue and red with the front in white, the points and fire
positions in their side's colour, a thin line from each fire position to its point, (positions aimed at their own side's points faded), each assault point's walk in
(green), and the supply routes in blue and red.
In the overview (Tab), the mouse wheel zooms toward the cursor, dragging pans, and Home shows the whole battlefield again.

The AI has no decision tick: units decide when something happens to them, in the frame it happens (every phase that raises
triggers ends with `DecidePhase`). Each trigger runs its response chain (`Responses`), and the first node that makes a plan wins:
- **sees new enemy**: stop and open fire (`engage`), or close in when nothing is in reach (`attack`);
- **took damage**: retreat under 33% strength (`retreat`), withdraw when badly outnumbered, cover counting (`withdraw`);
- **shelled**: get out from under the artillery (`dodge`; a battery scoots);
- **used ammo**: retreat to resupply under 25% supply (`resupply`; a battery also scoots after a few volleys);
- the end of a plan (**arrived**, **hold over**, **recovered**, **resupplied**, **target lost**, **out of range**,
  **objective taken**, **no path**) chooses the objective again and plans (`retreat`, `resupply`, `attack`, `objective`);
- trucks answer **squad needs supply**, **delivered**, **loaded**, **battalion moved on** and **squad lost**.

Squads field full bodies: infantry 9 soldiers, tanks 1, SPG squads 2. Each body moves on its own toward its place in
the platoon's formation (`BodiesTick`, `BodyStep`): soldiers walk; vehicles run on tracks, only ever moving along their hull, building up and losing speed, bending their way
or pivoting on the spot, and backing into a place close behind. Tank and SPG turrets turn on their own, with the barrel at
the elevation of the shot (`GunLay`), and fire only once they point at the target. Vehicles' formations wheel toward the platoon's heading, so nothing
jumps across the field when a platoon turns; infantry never wheels: a squad's layout (`SquadForm`) does not turn with it, and when it changes each man takes the
nearest place in the new one (`Allot`). Everyone goes around buildings (`NextWay`). A platoon fields ceil(strength × bodies) of them, and the fallen stay where
they fell.

A squad in a fight that stands still spreads into a line, and each soldier finds cover (`FindCover`): behind a tree trunk or a
building's corner, stepping out to fire and back again; in the open he lies down or crouches, as low as he can see from.
Crouching and prone men do not move: to go anywhere a man gets up, and one pinned on the way drops where he is. Hit boxes and muzzles follow the stance. A squad has
two machine gunners, and one man with a rifle and the rocket launcher (yellow), which he carries on his back until he fires it (`Arms`).

Infantry that holds a hex digs (`Dugout`, `BodiesTick`): after half a minute it marks out a line of posts with a view toward the enemy (`DigPlan`), then digs it in three stages
(`TrenchStage`: about 1, 3 and 4½ minutes): a scrape to lie in, waist deep, and chest high, where a man stands up to fire over the edge and is hidden when he crouches. Garrisons start at the second.
Trenches stay, and serve whoever holds the hex next. They are real holes: men stand on their floor, rounds at a man in one strike its edge (`HitsLip`), and clients cut them into the ground (`Trenches.cs`).

All fire is rounds. When a platoon fires, each of its living bodies fires (`LaunchRounds`): a rifleman quick bursts of three, often for the first half minute, then now and then; the squad's two machine gunners bursts of 10; the rocket man at armour, and with high explosive at men and trucks within 500 m, if he has a clear shot himself; a tank a shell every few
seconds or its machine gun; a gun missions of four shells every two minutes. The
bodies start at random within a second or so, so a platoon fires raggedly. When a round goes off (`ArmRound`) it leaves its body's muzzle where the body is then: rifles and tank guns
aim at a body of the target they have a clear shot at (`ClearShot`: no ground and no tree or building in between; three
tries; a rifleman who sees none of them takes the nearest enemy he does see; a round that cannot go off yet waits a few seconds, then is dropped), leading it, with a scatter that grows with range and suppression; artillery shells arc
onto the target hex with a scatter of half a hex (a whole one, unseen), and never near its own side (`DangerClose`). `Clock` moves the rounds every frame
(`FlyRounds`) against the ground (`GroundY`, the same heightfield clients draw), trees and buildings (`Obstacles`: every
tree trunk and crown and every building where clients draw them, by 25 m cell; `SegObstacle`) and the hit
boxes (`Hitboxes`, `SegHit`: every body, player on foot and the IFV, where clients draw them). A round that hits counts against the body it hit (`RoundDamage`, `BlastDamage`): half the rifle hits put a man out of the fight, the second always does; a tank takes one to three shells or
rockets and shrugs off bullets; a shell kills most men standing near it and few who lie down or are dug in. Bodies' health is the truth, and a squad's strength is their sum. A near miss hurts nobody but pins: suppression
keeps men down, spoils their aim and stops their rush. The dead and the wrecks stay where they fell for 10 minutes (`Fallen`). The numbers are measured against today's
squads and equipment in `playtest/benchmarks.md`. Clients fly the same rounds to draw
them (`NetFx`: the rounds that went off in the last half second, each drawn once by `Seq`), and fly the players' own rounds themselves, casting each frame's step as a ray against the same hit boxes.

Each phase of the testbed's tick runs as a Ripple reaction on its own frame (`Rising TimeNow`, `TimeNow => Phase == 0`). At 20 frames a second, a tick is 10 frames
(0.5 s), so every phase sees the previous phase's results, as in the testbed. In order:
1. Time (the opening deployment)
2. Vision
3. Threat
4. Perception
5. Decide
6. Move
7. Fire
8. Upkeep
9. Capture
10. Bodies

The phases work on a `World` view built from the components (`Units`, `Battle`) and write back only what they change. To see:
- **why a unit did something:** type its id (`#12`) in the editor's search, open the frame where its `Plan` or `Mind`
  changed, and click the `DecideTick` row: every decision helper it ran and what each returned (`Mind.Chain` keeps a text
  summary too).
- **the whole battle at a glance:** open `MapView` (Views in the overview), live or at any frame.
- **how the AI is deciding:** open `DecisionView`. On the map, each platoon's squads are tied to its lead, a dashed arrow
  goes to the objective it chose (dotted: defending), and a solid arrow, coloured by plan kind, to where its plan takes it,
  with the node that chose it; each objective shows the best score each side gives it. Under the map, per platoon: its
  trigger, plan and why, what every node of its last response chain said, and its two best objectives with every term of
  their scores (`GoalScores`).

- **how it got there:** click `Plan` in the entity view for every change it went through, with the reaction that made it.
- **what it is doing:** look at its `Plan` (kind, node, why).

The `[Output]` variables are replicated to clients:
- tables `Placed` (every body, which rounds also hit), `NetUnit`, `NetPlayer` and `NetVehicle`;
- globals `NetMap`, `NetOwner`, `NetStatus` and `NetFx`.

Clients arrive in the `[Input] ImmutableArray<NetClient> Clients` (the server's own `NetClient` and `ClientAction` records); the
`Players` reaction turns them into player units, mounting, and hits.

## Deliberately simplified for this pass

- Players and the IFV are client-authoritative: each client reports its own position and its hits. That is fine for co-op,
  but it is not cheat-proof.
- The IFV handles like an arcade vehicle (a kinematic body following the terrain); it does not use physics.
- The Heron flies like an arcade hover craft, kinematic too: its pilot's client moves it and the others follow the server's
  copy. It cannot be hit yet (the AI neither sees nor shoots it), and it flies through trees and buildings; the AI ignores
  players aboard it.
- A unit caught between hexes when its plan changes either finishes the step or turns back (the testbed searched for the
  fastest exact re-route).
- Left out: the testbed's sub-hex close-up mode, the raider, the mech squad, mines, and AI v1 and v2.
