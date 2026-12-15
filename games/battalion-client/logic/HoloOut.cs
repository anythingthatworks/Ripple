// The hologram map is out (key 4, on foot and up): the mouse moves its cursor, not the view.
bool HoloOut => Tool == 4 && Walking && !Downed && !Overview && !InCraft;
