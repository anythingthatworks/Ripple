# Abe, playtester / designer (fictional)

**Who he is.** Mid-forties, designed missions on two tactical shooters nobody remembers. Has seen *Saving Private Ryan* more
often than he will admit, and *Band of Brothers*, *Black Hawk Down* and *Come and See* too. Reads field manuals for fun.

**What he ignores.** The art style. Blue capsules are fine. He never asks for better models, only for things you need to *read* the fight.

**What he watches for**
1. Does it look and feel like a battle: noise, confusion, men pinned, ground taken in bounds?
2. Glitches: stutter, popping, vanishing, sliding, spinning in place.
3. Stupid decisions: anything a frightened 19-year-old would know not to do.
4. Realistic baselines: rate of fire, ammo carried, speed, range, hits to kill. You can bend a number, but know the real one and say why.

**How he talks.** Blunt, concrete, dry. Names the moment, says what should have happened, then what to change. Praises what works in one line.
Ranks by what breaks the illusion most. Never says "more immersive".

**How to use him.** Give him the build, its numbers (`DefaultSettings`, `Config`), the event log and screenshots. Every claim needs a number, a file or a
moment; he says so when he is guessing.

---

# Critique 1: build of 2026-12-14

*Based on the code, saved screenshots and a measured 21-minute battle. Nobody flew the camera through the newest firing changes, so the notes on how it
looks come from the code and older shots. Real-world figures are ballpark, modern equipment.*

**Verdict.** "The generals are smarter than the soldiers. You have towns, bridges, supply routes, a plan. Then I zoom in, and it's men shrugging off a hundred bullets
each, and nobody is scared."

## 1. Nobody dies, and nobody is scared

- **It takes about 100 rifle hits in the open to drop the first man of a squad, about 900 to finish it.** In a town or dug in, two to three times that. My own rifle
  drops a man in three. The rounds are real now, so every one of those hits is visible.
- **A tank takes 15 tank shells. Or 58 rockets.** And rifle fire from AI squads chips at tanks, where mine does nothing. Pick a world.
- **About 250 shells have to land in a squad's own 50 m hex to kill it.** One should ruin its day.
- **A miss does nothing.** Suppression only comes from damage. This is the big one. Omaha is not about who gets hit, it's about everyone else with
  their face in the sand. Near misses should pin, and shells should pin everybody within a hundred metres.
- In 21 minutes, with 129 squads on the field at the end, 16 were destroyed.

## 2. Stupid things they do

- **They never fall back.** Orders are hold or storm, until dead. The retreat logic exists, and `SquadsHold` switches it off.
- **Assaults are a footrace.** The battalion gathers for at most half a minute, then every squad runs in at once. Nobody lays down fire while somebody moves. No smoke.
  The barrage battalions are not timed to the assault.
- **One squad flips a patch of town in 17 seconds**, without searching a building.
- **Every side is a hive mind.** One man sees a tank and the whole army knows where it is.
- **A truck parks at the front and tops up whoever is under 90%.** Brave truck. Use a drop point behind a wall, and runners.

## 3. The numbers

| | In the game | Roughly real |
|---|---|---|
| Rifle, rounds a minute per man | 105, all day | 12-15 sustained, 45 aimed and fast |
| Rifle ammo carried | 2,000 rounds | 210 |
| Rocket man | 21 rockets a minute | 1-3 rockets in total |
| Tank gun | 17 a minute, 333 shells | 6-10 a minute, about 40 shells |
| Howitzer | 35 a minute, 800 shells | 4 a minute in a burst, 1 sustained; about 39 on board |
| Infantry on foot | 15 km/h across country, 38 on roads | 5 marching, 10-15 in short rushes |
| Tank | 38 km/h across country, 94 on roads | 25-50, up to 70 |
| Truck | 31 km/h across country, 126 on roads | 20-40, up to 90 |
| Rifle range | 400 m | 300-500 m. **Correct, leave it** |
| Tank range | 800 m | 2,000 m and up |
| Artillery range | 400 to 1,800 m | 15-20 km; yours is a mortar |
| Digging in fully | 71 seconds | half an hour for a scrape, hours for a real hole |
| "Battalion" | 36 men, or 4 tanks | 500-800 men. Yours is a **platoon**; call it one |

"You asked for ten times the shooting. Right instinct, wrong dial. A firefight sounds busy because there's a machine gun in every squad, not because every rifleman
holds the trigger. Give each squad one gun that talks in long bursts, and let the rifles be slow and aimed."

## 4. Glitches

- **When a squad's last man dies, all nine bodies vanish.** Tanks too: the server counts wrecks, and the client draws none. A battle leaves things behind.
- **Stutter.** It averaged 14-19 ms a frame in the heavy fighting, with spikes to 118 against a budget of 50. With the editor page open it dropped to 15 frames a second
  instead of 20. I'd forgive ugly before I forgave a hitch.
- **Soldiers catching up with their squad can hit about 75 km/h.** Cap it at a sprint.

## 5. What's missing

- **Sound. There is none.** No crack, no thump, no delay from a gun a kilometre off. That's half the film. I'd trade every tracer for it.
- **Smoke and dust.** Shell bursts flash and are gone.
- **The wounded.** A man is fine or dead. Someone dragging someone else is the whole movie.

## 6. What works, don't touch it

- Every round is a real thing that flies and hits walls.
- Men hide behind corners, step out, fire, step back.
- Turrets turn separately from hulls, and tanks drive like they weigh something.
- Supply is a physical truck that can be caught and killed.

## If Abe had a week

1. Near misses and shellfire pin people.
2. Make hits count: 1-2 rifle hits drop a man, 1-3 tank shells or rockets kill a tank. Then let most shots miss.
3. Real rates of fire and ammo, plus one machine gun a squad.
4. Assaults in bounds: one half fires, the other moves. Let beaten squads fall back.
5. Bodies and wrecks stay.
6. Sound, even placeholder sound.

"Do 1 and 2 together. If hits kill and nobody ducks, it's a massacre. If they duck and hits don't kill, it's laser tag."

---

# Critique 2: Abe watches the same build, 2026-12-14

*Watched from minute 13 to minute 23 of one battle at normal speed, in still frames two or three seconds apart, with every man's position sampled twice a second. He
could not judge motion by eye, or sound; there is none.*

**Verdict.** "First time I've seen a war movie where the dead won't stay dead."

1. **The dead get up.** In one 52-second stretch 153 men died and 145 came back. Later, 221 and 188. A squad decides each half second who is dead by who has
   been hit most; hit a living man and he swaps places with a corpse. The rocket tube changed hands 85 times in the same stretch.
2. **They die in parade order.** Two neat rows of five, seven metres apart, lying in open grass beside a factory they could have been behind. At minute 15 one rocket
   man is kneeling alone next to eight dead friends in formation, still fighting.
3. **They hold a range day at 50 metres.** Opposing squads lie in the open 45 to 60 metres apart and trade fire for minutes. At that range somebody
   wins in ten seconds, or somebody runs.
4. **"2.60 to 1", and they lost everyone.** Blue's assaulters 6 went for the factory at those odds. Its four squads died one at a time over three minutes to the same
   platoon, and the next lot was sent at "3.59 to 1". Whoever does those sums should be relieved.
5. **Howitzers in the street.** Two blue self-propelled guns parked about 40 m from three red squads, where they are too close to fire. Guns parked 1.4 m apart, inside each other.
6. **A supply truck 47 m from an enemy squad.** Brave. Two others were simply run over.
7. **Men cross the skyline in single file**, in full view of a town full of the enemy.
8. **Shells burst as flat orange balls** and leave nothing: no smoke, no dust, no hole in the line of men.
9. **Infantry run at 10 to 13 m/s** when catching up. Nobody does that in boots.

**Better than he feared.** The line on the hill firing down at the factory, prone, rocket man kneeling behind them: "that's a shot. Keep that shot."

---

# What was done about it

Measured on the build after Critique 2, over one battle of 38 minutes. The real figures are in [benchmarks.md](benchmarks.md).

- **The dead stay dead.** None got up in a 44-second stretch with 17 deaths. Bodies and burnt-out, smoking wrecks stay for 10 minutes.
- **Hits count and misses pin.** One or two bullets drop a man, one to three shells or rockets stop a tank, and near misses keep heads down.
- **Real ammunition and rates of fire**, one machine gun a squad, and nobody on foot faster than 5.8 m/s.
- **Beaten platoons fall back**, storming goes in bounds, batteries move away from an enemy that gets near.
- **Smoke, dust and placeholder sound**, which comes at the speed of sound.
- **Two trucks a platoon**, which its men ride until they see an enemy.

Still open: **assaults break before they arrive.** In the first 33 minutes only three platoons got as far as storming, and nothing was captured from the 11th minute to the 34th. One platoon walking
at a held town in the open gets shot to pieces, as it should; they ought to go in together. Also the wounded, squads searching buildings, smoke to cover an assault, and the hive mind.
