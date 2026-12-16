// How long a swap takes (s): a rifle magazine 2.2, a belt box 4.5.
float ReloadTime(string kit) => kit == "mg" ? 4.5f : 2.2f;
