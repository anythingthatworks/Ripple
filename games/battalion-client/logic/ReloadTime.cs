// How long a swap takes (s): a rifle magazine 2.2, a belt box 4.5, the sniper's 3.
float ReloadTime(string kit) => kit == "mg" ? 4.5f : kit == "sniper" ? 3f : 2.2f;
