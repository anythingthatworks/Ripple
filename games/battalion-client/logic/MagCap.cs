// A magazine's rounds for a kit: the machine gunner's belt boxes hold 100, rifle magazines 30.
int MagCap(string kit) => kit == "mg" ? 100 : kit == "shield" ? 15 : 30;
