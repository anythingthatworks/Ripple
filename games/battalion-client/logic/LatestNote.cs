string LatestNote => new[] { SeatNote, MountNote, ShotNote, RangeNote, KitNote, CareNote, DragNote }.MaxBy(n => n.At) is { } n && Time - n.At < 2.5f ? n.Text : "";
