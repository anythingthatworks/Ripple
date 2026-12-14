# What the numbers are measured against

Abe asked for real baselines. The benchmark is today's US Army: a rifle platoon with trucks, Abrams tanks, Paladin howitzers. "Before" is the build he criticised. The numbers live in
`games/battalion/DefaultSettings.cs`, `Config.cs`, `DirectFire.cs`, `LaunchRounds.cs` and `RoundDamage.cs`.

| | Real | Before | Now |
|---|---|---|---|
| Rifle squad | 9 men: rifles, light machine gun, launcher | 9 rifles, a rocket | 9: 7 rifles, 2 machine guns, 1 launcher (its man has a rifle too) |
| Rifle fire | 12–15 a minute for long, about 45 aimed ¹ | 105 a minute, always | 45 for the first half minute or up close, then 15, in bursts of 3 |
| Machine gun fire | about 100 a minute (M249: [100](https://www.marines.mil/Portals/1/Publications/FM%203-21.8%20%20The%20Infantry%20Rifle%20Platoon%20and%20Squad_7.pdf), or 85 by newer study guides) | none | 150 a minute each, then 75, in bursts of 10 |
| Ammunition | 210 rounds a rifleman ¹, 600–1,000 for the machine gun ¹ | 2,000 a man | 210, and 800 |
| Rifle range | 500 m at a man ¹ | 400 m | 500 m |
| Launcher | [Carl Gustaf](https://www.globalsecurity.org/military/world/europe/carl-gustaf-specs.htm): 6 a minute, 350–500 m at armour | 105 rockets a tank | about 5 a minute, 500 m, 1–2 hits a tank; also at men and trucks |
| A bullet that hits | puts a man out of the fight | about 100 to drop the first man | half the time; the second always |
| Tank | [42 shells](https://www.wikipedia.org/wiki/M1A2), 6–8 a minute ¹, 2,000 m and more ¹ | 333 shells, 17 a minute, 800 m | 42 shells, 7 a minute, 1,800 m |
| Tank speed | [67 km/h](https://thedefensewatch.com/defense-systems/m1a2-abrams-sepv3-battle-tank/) by road, 40–48 across country (sources differ) | 94 and 38 | 66 and 40 |
| Howitzer | M109A7: [39 shells](https://www.defenseindustrydaily.com/?p=4039), [4 a minute for 3 minutes, then 1](https://wikipedia.com/wiki/M109A5); some 20 km ¹ | 800 shells, 35 a minute, 1.8 km | 39 shells, missions of 4 in a minute every two minutes; 5 km (the battlefield is 8) |
| Howitzer speed | [61 km/h](https://armyrecognition.com/military-products/army/artillery-vehicles-and-weapons/self-propelled-howitzers/m109a7-155mm-self-propelled-howitzer-technical-data-sheet-specifications-information-description-int) by road | 47 and 19 | 60 and 25 |
| Shell | kills or wounds most men standing within some 20 m ¹ | 250 to destroy a squad | the same, far fewer lying down or dug in |
| On foot | 4–6 km/h marching, 10–15 in rushes ¹ | 15, and 36–49 to catch up | 8 marching, 15 in rushes, 18 at most |
| Truck | [5-ton truck](https://www.globalsecurity.org/military/systems/ground/m1083.htm): 94 km/h at most, 4.5 t | 126 by road, 31 off it | 72 by road, 31 off it |
| Trucks to a platoon | two carry its 36 men and their supplies ¹ | one, for supplies | two, together |
| Digging in | half an hour for a scrape, hours for a fighting hole ¹ | 71 s | about 5 minutes |
| Taking a place | – | 17 s | 1 minute |

¹ From general knowledge of the field manuals, not checked against a source: the manuals' tables could not be read online.

**Where the game still bends reality on purpose.** Distances are compressed: the battlefield is 8 km long, so tanks and guns reach less far than they would. Digging in and
capturing are sped up, or nobody would see them finish. A tank's machine gun never runs dry. Players can take three bullets.
