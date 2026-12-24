// Each kit's weapon (GunFeel): the rifle steady; the leader's scoped rifle steadier but harder kicking; the medic's SMG light kick, quick to settle;
// the anti-tank man's carbine; the shield bearer's pistol jumpy; the sniper's rifle steadiest of all, with a kick that takes a while to settle; the machine gun heavy and slow to settle, wild off the bipod (go prone).
GunFeel Feel(string kit) => kit switch
{
    "leader" => new GunFeel(0.005f, 0.013f, 0.004f, 6),
    "medic" => new GunFeel(0.007f, 0.006f, 0.003f, 9),
    "at" => new GunFeel(0.007f, 0.009f, 0.004f, 7),
    "shield" => new GunFeel(0.009f, 0.02f, 0.006f, 8),
    "sniper" => new GunFeel(0.0035f, 0.03f, 0.008f, 3),
    "mg" => new GunFeel(0.012f, 0.008f, 0.005f, 4),
    _ => new GunFeel(0.006f, 0.01f, 0.004f, 7),
};
