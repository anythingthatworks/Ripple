// How many corners the ground's 5 m cells have each way (whatever the hex size), as in the client's Terrain.
(int GW, int GD) GroundGrid(HexMap m, float hm) => ((int)MathF.Ceiling(hm * (m.W + 0.5f) / 5) + 1, (int)MathF.Ceiling(hm * 0.8660254f * (m.H - 1) / 5) + 2);
