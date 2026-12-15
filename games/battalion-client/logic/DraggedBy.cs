// The squad mate dragging this (downed) player, on foot (null: nobody).
Mate DraggedBy => Server.Me.Dragger < 0 ? null : Server.Mates.FirstOrDefault(m => m.Client == Server.Me.Dragger && m.Seat == 0);
