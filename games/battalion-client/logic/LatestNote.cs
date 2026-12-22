string LatestNote => new[] { ShotNote, KitNote, CareNote, DragNote, FallNote }.MaxBy(n => n.At) is { } n && Time - n.At < 2.5f ? n.Text : "";
