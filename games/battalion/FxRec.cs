// A shot a fire phase decided on, which LaunchRounds turns into rounds: small arms or a tank's guns ("shot"), an infantry squad's rocket ("rocket"), from unit From at unit To,
// or an artillery fire mission ("art", From at hex ToTile). Heavy: a squad firing as fast as it can aim, or a tank firing its main gun; else it
// keeps up a slower fire, or only the tank's machine gun. Unseen: at a target the battery cannot see;
// Hidden: the battery is unseen by the enemy (those it hits learn that artillery they cannot see is on them).
record FxRec(float T, string Kind, int From, int To, int ToTile, int Side, bool Heavy, bool Unseen, bool Hidden);
