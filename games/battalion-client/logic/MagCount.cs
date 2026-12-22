// How many spare magazines the chest rig carries for a kit: three belt boxes for the machine gunner, six rifle magazines for the rest.
int MagCount(string kit) => kit == "mg" ? 3 : kit == "shield" ? 5 : 6;
