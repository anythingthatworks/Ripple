// The downed squad mate this player is dragging (null: nobody).
Mate Dragging => Server.Mates.FirstOrDefault(m => m.Dragger == Server.MyId && m.Bleed >= 0);
